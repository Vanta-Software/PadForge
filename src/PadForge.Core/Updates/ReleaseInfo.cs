using System.Text.Json;
using System.Text.RegularExpressions;

namespace PadForge.Core.Updates;

/// <summary>A downloadable file of a release. <see cref="Sha256"/> is lower-case hex, when GitHub published one.</summary>
public sealed record ReleaseAsset(string Name, string Url, long Size, string? Sha256);

/// <summary>A published PadForge release (from the GitHub "latest release" API).</summary>
public sealed record ReleaseInfo(Version Version, string Tag, string Title, string Notes, string PageUrl, IReadOnlyList<ReleaseAsset> Assets)
{
    private static readonly Regex VersionedSetup = new(@"^PadForge-[0-9][0-9.]*-setup-x64\.exe$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Same installer under a fixed name, for permanent "latest/download" links (e.g. a website).</summary>
    public const string StableSetupName = "PadForge-setup-x64.exe";

    /// <summary>The Windows installer of the release (versioned name preferred), if present.</summary>
    public ReleaseAsset? Setup =>
        Assets.FirstOrDefault(a => VersionedSetup.IsMatch(a.Name))
        ?? Assets.FirstOrDefault(a => a.Name.Equals(StableSetupName, StringComparison.OrdinalIgnoreCase));

    public bool IsNewerThan(Version current) => Normalize(Version) > Normalize(current);

    /// <summary>"1.2" and "1.2.0.0" compare equal.</summary>
    public static Version Normalize(Version v) =>
        new(v.Major, Math.Max(v.Minor, 0), Math.Max(v.Build, 0), Math.Max(v.Revision, 0));

    /// <summary>Accepts "v1.2.3", "1.2.3", "1.2"; rejects pre-release suffixes such as "1.2.0-beta".</summary>
    public static bool TryParseVersion(string? tag, out Version version)
    {
        version = new Version(0, 0);
        if (string.IsNullOrWhiteSpace(tag)) return false;
        var text = tag.Trim();
        if (text.StartsWith('v') || text.StartsWith('V')) text = text[1..];
        if (!Regex.IsMatch(text, @"^\d+(\.\d+){1,3}$")) return false;
        return Version.TryParse(text, out version!);
    }

    /// <summary>
    /// Parses the JSON of <c>GET /repos/{owner}/{repo}/releases/latest</c>. Returns null for drafts,
    /// pre-releases or tags that are not a plain version number.
    /// </summary>
    public static ReleaseInfo? Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (Bool(root, "draft") || Bool(root, "prerelease")) return null;
        var tag = Str(root, "tag_name");
        if (!TryParseVersion(tag, out var version)) return null;

        var assets = new List<ReleaseAsset>();
        if (root.TryGetProperty("assets", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (var a in list.EnumerateArray())
            {
                var name = Str(a, "name");
                var url = Str(a, "browser_download_url");
                if (name.Length == 0 || url.Length == 0) continue;
                var size = a.TryGetProperty("size", out var s) && s.TryGetInt64(out var n) ? n : 0;
                assets.Add(new ReleaseAsset(name, url, size, ParseDigest(Str(a, "digest"))));
            }
        }

        var title = Str(root, "name");
        return new ReleaseInfo(version, tag, title.Length > 0 ? title : tag, Str(root, "body"), Str(root, "html_url"), assets);
    }

    /// <summary>"sha256:ABCD…" → "abcd…"; anything else → null.</summary>
    public static string? ParseDigest(string? digest)
    {
        if (digest is null || !digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) return null;
        var hex = digest[7..].Trim().ToLowerInvariant();
        return Regex.IsMatch(hex, "^[0-9a-f]{64}$") ? hex : null;
    }

    /// <summary>Reads the hash for <paramref name="fileName"/> from a "sha256sum"-style text ("hash  name" per line).</summary>
    public static string? FindHashInChecksumFile(string text, string fileName)
    {
        foreach (var line in text.Split('\n'))
        {
            var m = Regex.Match(line.Trim(), @"^([0-9a-fA-F]{64})\s+\*?(.+)$");
            if (m.Success && string.Equals(m.Groups[2].Value.Trim(), fileName, StringComparison.OrdinalIgnoreCase))
                return m.Groups[1].Value.ToLowerInvariant();
        }
        return null;
    }

    private static string Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    private static bool Bool(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
}
