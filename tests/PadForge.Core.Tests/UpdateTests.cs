using PadForge.Core.Model;
using PadForge.Core.Storage;
using PadForge.Core.Updates;

namespace PadForge.Core.Tests;

public class UpdateTests
{
    private const string Hash = "274a51d063f1e66dc4a529af80e52e5f9de382be3f045b84f0560d76b277f417";

    private static string Json(string tag, bool prerelease = false, bool draft = false, string digest = "sha256:" + Hash) => $$"""
    {
      "tag_name": "{{tag}}", "name": "PadForge {{tag}}", "body": "Nouveautés", "draft": {{(draft ? "true" : "false")}},
      "prerelease": {{(prerelease ? "true" : "false")}}, "html_url": "https://github.com/o/r/releases/tag/{{tag}}",
      "assets": [
        { "name": "PadForge-setup-x64.exe", "size": 10, "browser_download_url": "https://github.com/o/r/releases/download/{{tag}}/PadForge-setup-x64.exe", "digest": "{{digest}}" },
        { "name": "PadForge-1.2.0-portable-x64.zip", "size": 20, "browser_download_url": "https://github.com/o/r/releases/download/{{tag}}/PadForge-1.2.0-portable-x64.zip" },
        { "name": "PadForge-1.2.0-setup-x64.exe", "size": 10, "browser_download_url": "https://github.com/o/r/releases/download/{{tag}}/PadForge-1.2.0-setup-x64.exe", "digest": "{{digest}}" }
      ]
    }
    """;

    [Fact]
    public void ParsesLatestReleaseAndPrefersVersionedInstaller()
    {
        var r = ReleaseInfo.Parse(Json("v1.2.0"))!;
        Assert.Equal(new Version(1, 2, 0), r.Version);
        Assert.Equal("PadForge v1.2.0", r.Title);
        Assert.Equal("PadForge-1.2.0-setup-x64.exe", r.Setup!.Name);
        Assert.Equal(Hash, r.Setup.Sha256);
        Assert.True(r.IsNewerThan(new Version(1, 0, 0)));
        Assert.False(r.IsNewerThan(new Version(1, 2, 0, 0)));
        Assert.False(r.IsNewerThan(new Version(1, 3, 0)));
    }

    [Theory]
    [InlineData("v1.2.0-beta")]
    [InlineData("latest")]
    [InlineData("")]
    public void RejectsTagsThatAreNotPlainVersions(string tag) => Assert.Null(ReleaseInfo.Parse(Json(tag)));

    [Fact]
    public void IgnoresPreReleasesAndDrafts()
    {
        Assert.Null(ReleaseInfo.Parse(Json("v2.0.0", prerelease: true)));
        Assert.Null(ReleaseInfo.Parse(Json("v2.0.0", draft: true)));
    }

    [Fact]
    public void DigestMustBeAValidSha256()
    {
        Assert.Null(ReleaseInfo.Parse(Json("v1.2.0", digest: "md5:abcd"))!.Setup!.Sha256);
        Assert.Null(ReleaseInfo.ParseDigest("sha256:1234"));
        Assert.Equal(Hash, ReleaseInfo.ParseDigest("SHA256:" + Hash.ToUpperInvariant()));
    }

    [Fact]
    public void ReadsHashFromChecksumFile()
    {
        var text = $"{Hash}  PadForge-1.2.0-setup-x64.exe\r\n{new string('0', 64)} *other.zip\n";
        Assert.Equal(Hash, ReleaseInfo.FindHashInChecksumFile(text, "PadForge-1.2.0-setup-x64.exe"));
        Assert.Equal(new string('0', 64), ReleaseInfo.FindHashInChecksumFile(text, "other.zip"));
        Assert.Null(ReleaseInfo.FindHashInChecksumFile(text, "missing.exe"));
    }

    [Fact]
    public void OldSettingsGetUpdateDefaults()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pf-upd-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new ProfileStore(dir);
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "settings.json"), """{ "startSuspended": false }""");
            var s = store.LoadSettings();
            Assert.True(s.Updates.CheckAutomatically);
            Assert.Null(s.Updates.SkippedVersion);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }
}
