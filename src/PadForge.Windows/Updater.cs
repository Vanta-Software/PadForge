using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Cryptography;
using PadForge.Core.Updates;

namespace PadForge.Windows;

/// <summary>
/// Checks the project's GitHub releases, downloads the installer and verifies its SHA-256 before running it.
/// Only the public GitHub API is contacted, without an account: the request carries no personal data.
/// </summary>
public sealed class Updater : IDisposable
{
    private readonly HttpClient _http;

    public Updater(string repository, Version currentVersion, string downloadDirectory)
    {
        Repository = repository;
        CurrentVersion = currentVersion;
        DownloadDirectory = downloadDirectory;
        _http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = true, AutomaticDecompression = DecompressionMethods.All })
        {
            Timeout = Timeout.InfiniteTimeSpan, // per-request timeouts below
        };
        _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("PadForge-Updater", currentVersion.ToString(3)));
    }

    /// <summary>"owner/repo", from the build property PadForgeUpdateRepository (empty → updates disabled).</summary>
    public static string? ConfiguredRepository =>
        typeof(Updater).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "UpdateRepository")?.Value is { Length: > 0 } repo && repo.Contains('/') ? repo : null;

    /// <summary>Version of the running application.</summary>
    public static Version RunningVersion =>
        (Assembly.GetEntryAssembly() ?? typeof(Updater).Assembly).GetName().Version ?? new Version(0, 0, 0);

    public static string DefaultDownloadDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PadForge", "updates");

    /// <summary>True when PadForge runs from an installation (Inno Setup uninstaller present), false for the portable zip.</summary>
    public static bool IsInstalledCopy => File.Exists(Path.Combine(AppContext.BaseDirectory, "unins000.exe"));

    public string Repository { get; }
    public Version CurrentVersion { get; }
    public string DownloadDirectory { get; }

    public string ReleasesPage => $"https://github.com/{Repository}/releases/latest";

    /// <summary>Latest published release, or null when the repository has none yet.</summary>
    public async Task<ReleaseInfo?> GetLatestAsync(CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        using var request = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{Repository}/releases/latest");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
        using var response = await _http.SendAsync(request, timeout.Token).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        if (response.StatusCode == HttpStatusCode.Forbidden || (int)response.StatusCode == 429)
            throw new UpdateException("GitHub limite temporairement les vérifications. Réessayez plus tard.");
        if (!response.IsSuccessStatusCode)
            throw new UpdateException($"GitHub a répondu {(int)response.StatusCode}.");
        var json = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
        return ReleaseInfo.Parse(json);
    }

    /// <summary>
    /// Downloads the release's installer into <see cref="DownloadDirectory"/> and checks its size and SHA-256.
    /// Returns the verified file path; a file that fails verification is deleted.
    /// </summary>
    public async Task<string> DownloadSetupAsync(ReleaseInfo release, IProgress<double>? progress, CancellationToken ct)
    {
        var asset = release.Setup ?? throw new UpdateException("Cette version ne contient pas d'installateur Windows.");
        var prefix = $"https://github.com/{Repository}/releases/download/";
        if (!asset.Url.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            throw new UpdateException("Adresse de téléchargement inattendue : mise à jour refusée.");
        var expected = asset.Sha256 ?? await FindChecksumAsync(release, asset.Name, ct).ConfigureAwait(false)
            ?? throw new UpdateException("Aucune empreinte SHA-256 publiée pour l'installateur : mise à jour refusée.");

        Directory.CreateDirectory(DownloadDirectory);
        foreach (var old in Directory.EnumerateFiles(DownloadDirectory))
        {
            try { File.Delete(old); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        var path = Path.Combine(DownloadDirectory, asset.Name);
        var partial = path + ".part";
        try
        {
            using (var response = await _http.GetAsync(asset.Url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
            {
                if (!response.IsSuccessStatusCode)
                    throw new UpdateException($"Téléchargement impossible (code {(int)response.StatusCode}).");
                var total = response.Content.Headers.ContentLength ?? asset.Size;
                await using var source = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                await using var target = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true);
                using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                var buffer = new byte[1 << 16];
                long done = 0;
                int read;
                while ((read = await source.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                {
                    sha.AppendData(buffer, 0, read);
                    await target.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                    done += read;
                    if (total > 0) progress?.Report(Math.Min(1.0, (double)done / total));
                }
                if (asset.Size > 0 && done != asset.Size)
                    throw new UpdateException("Téléchargement incomplet.");
                var actual = Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
                if (actual != expected)
                    throw new UpdateException("L'empreinte SHA-256 du fichier téléchargé ne correspond pas : mise à jour refusée.");
            }
            File.Move(partial, path, overwrite: true);
            return path;
        }
        catch
        {
            try { File.Delete(partial); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            throw;
        }
    }

    /// <summary>Fallback when GitHub did not compute a digest: a "SHA256SUMS.txt" asset in the release.</summary>
    private async Task<string?> FindChecksumAsync(ReleaseInfo release, string fileName, CancellationToken ct)
    {
        var sums = release.Assets.FirstOrDefault(a => a.Name.Equals("SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase));
        if (sums is null) return null;
        var text = await _http.GetStringAsync(sums.Url, ct).ConfigureAwait(false);
        return ReleaseInfo.FindHashInChecksumFile(text, fileName);
    }

    /// <summary>
    /// Starts the verified installer in silent mode; it closes PadForge, updates it in place
    /// (profiles are kept) and starts it again. Returns false if the user refused the administrator prompt.
    /// </summary>
    public static bool LaunchInstaller(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo(path, "/SILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS")
            {
                UseShellExecute = true,
                WorkingDirectory = Path.GetDirectoryName(path)!,
            });
            return true;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) // ERROR_CANCELLED: UAC refused
        {
            return false;
        }
    }

    public void Dispose() => _http.Dispose();
}

public sealed class UpdateException(string message) : Exception(message);
