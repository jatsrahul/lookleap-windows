using System.Text;

namespace LookLeap.Core.Tests;

public class PowerPolicyTests
{
    private static PowerInputs Inputs() => new(Enabled: true, ScreenCount: 2, Calibrated: true);

    [Fact]
    public void CameraRunsOnlyWhenAJumpIsPossible()
    {
        Assert.Equal(CameraDemand.On, PowerPolicy.Decide(Inputs()));
        Assert.Equal(
            CameraDemand.Off(CameraOffReason.SwitchedOff), PowerPolicy.Decide(Inputs() with { Enabled = false }));
        Assert.Equal(
            CameraDemand.Off(CameraOffReason.SingleScreen), PowerPolicy.Decide(Inputs() with { ScreenCount = 1 }));
        Assert.Equal(
            CameraDemand.Off(CameraOffReason.NeedsCalibration), PowerPolicy.Decide(Inputs() with { Calibrated = false }));
        Assert.Equal(
            CameraDemand.Off(CameraOffReason.Locked), PowerPolicy.Decide(Inputs() with { SessionActive = false }));
    }

    [Fact]
    public void BatteryPauseIsOptIn()
    {
        var i = Inputs() with { OnBattery = true };
        Assert.Equal(CameraDemand.On, PowerPolicy.Decide(i));
        i = i with { PauseOnBattery = true };
        Assert.Equal(CameraDemand.Off(CameraOffReason.OnBattery), PowerPolicy.Decide(i));
    }

    [Fact]
    public void CameraGoesOffWhenTheUserLeavesAndBackOnAtTheFirstKeystroke()
    {
        var i = Inputs() with { SecondsSinceFace = 90, SecondsSinceInput = 80 };
        Assert.Equal(CameraDemand.Off(CameraOffReason.NobodyThere), PowerPolicy.Decide(i));
        i = i with { SecondsSinceInput = 0.2 };
        Assert.Equal(CameraDemand.On, PowerPolicy.Decide(i));
        // Reading without touching anything, face in view: stays on.
        i = i with { SecondsSinceFace = 1, SecondsSinceInput = 600 };
        Assert.Equal(CameraDemand.On, PowerPolicy.Decide(i));
    }

    [Fact]
    public void CalibrationAndPreviewNeedTheCameraEvenWhenSwitchedOff()
    {
        var i = Inputs() with { Enabled = false, Calibrated = false, ScreenCount = 1, NeedsLiveVideo = true };
        Assert.Equal(CameraDemand.On, PowerPolicy.Decide(i));
        i = i with { SessionActive = false };
        // Never while the screen is locked.
        Assert.Equal(CameraDemand.Off(CameraOffReason.Locked), PowerPolicy.Decide(i));
    }
}

public class UpdateTests
{
    private static readonly UpdateSource Source = new("jatsrahul", "lookleap", "LookLeap");
    private const string Downloads = "https://github.com/jatsrahul/lookleap/releases/download";

    private static ReleaseInfo? Parse(string json, Func<SemanticVersion, string>? assetFileName = null) =>
        ReleaseInfo.Parse(Encoding.UTF8.GetBytes(json), Source, assetFileName);

    [Fact]
    public void VersionsParseAndCompare()
    {
        Assert.Equal(new SemanticVersion(1, 2, 3), SemanticVersion.Parse("v1.2.3"));
        Assert.Equal(new SemanticVersion(2, 0, 0), SemanticVersion.Parse("2.0"));
        Assert.Null(SemanticVersion.Parse("latest"));
        Assert.Null(SemanticVersion.Parse("1..2"));
        Assert.Null(SemanticVersion.Parse("1.2.3.4"));
        Assert.Null(SemanticVersion.Parse("-1.0.0"));
        Assert.True(SemanticVersion.Parse("1.9.9")!.Value < SemanticVersion.Parse("1.10.0")!.Value);
        Assert.True(SemanticVersion.Parse("1.2.0-beta.1")!.Value < SemanticVersion.Parse("1.2.0")!.Value);
        Assert.False(SemanticVersion.Parse("1.2.0")!.Value < SemanticVersion.Parse("1.2.0")!.Value);
        Assert.Equal("1.2.3", SemanticVersion.Parse("1.2.3")!.Value.Description);
    }

    [Fact]
    public void OnlyThisRepositorysReleaseDownloadsAreTrusted()
    {
        Assert.True(Source.IsTrustedDownload(
            "https://github.com/jatsrahul/lookleap/releases/download/v1.1.0/LookLeap-1.1.0.zip"));
        Assert.False(Source.IsTrustedDownload(
            "http://github.com/jatsrahul/lookleap/releases/download/v1.1.0/LookLeap-1.1.0.zip"));
        Assert.False(Source.IsTrustedDownload(
            "https://github.com/someone-else/lookleap/releases/download/v1.1.0/LookLeap-1.1.0.zip"));
        Assert.False(Source.IsTrustedDownload(
            "https://github.com.evil.example/jatsrahul/lookleap/releases/download/v1/LookLeap-1.1.0.zip"));
        Assert.False(Source.IsTrustedDownload(
            "https://evil.example@github.com/jatsrahul/lookleap/releases/download/v1/x.zip"));
        Assert.False(Source.IsTrustedDownload(
            "https://github.com/jatsrahul/lookleap/releases/download/../../../other/repo/x.zip"));
        Assert.False(Source.IsTrustedDownload("not a url"));
    }

    /// <summary>
    /// Cases the Mac test does not spell out, where a general-purpose address
    /// reader on Windows would have answered differently from the Mac's.
    /// </summary>
    [Fact]
    public void TheAddressIsNotTidiedUpBeforeItIsJudged()
    {
        Assert.False(Source.IsTrustedDownload($"{Downloads}/v1/../x.zip"));  // would tidy up to a good address
        Assert.False(Source.IsTrustedDownload($"{Downloads}/v1/%2e%2e/x.zip"));  // the same, in disguise
        Assert.False(Source.IsTrustedDownload("HTTPS://github.com/jatsrahul/lookleap/releases/download/v1/x.zip"));
        Assert.False(Source.IsTrustedDownload("https://GitHub.com/jatsrahul/lookleap/releases/download/v1/x.zip"));
        Assert.False(Source.IsTrustedDownload("https://github.com:443/jatsrahul/lookleap/releases/download/v1/x.zip"));
        Assert.False(Source.IsTrustedDownload("https://github.com/jatsrahul/lookleap/releases/download"));
        Assert.False(Source.IsTrustedDownload($"{Downloads}/v1/x%zz.zip"));
        Assert.True(Source.IsTrustedDownload($"{Downloads}/v1/x.zip?download=1#top"));
        Assert.True(Source.IsTrustedDownload("https://github.com/%6Aatsrahul/lookleap/releases/download/v1/x.zip"));
    }

    [Fact]
    public void ReadsALatestReleaseAnswer()
    {
        var json = $$"""
        {"tag_name":"v1.1.0","draft":false,"prerelease":false,"body":"Faster.",
         "html_url":"https://github.com/jatsrahul/lookleap/releases/tag/v1.1.0",
         "assets":[
           {"name":"LookLeap-1.1.0-win-x64.zip","browser_download_url":"{{Downloads}}/v1.1.0/LookLeap-1.1.0-win-x64.zip"},
           {"name":"LookLeap-1.1.0-win-x64.zip.sha256","browser_download_url":"{{Downloads}}/v1.1.0/LookLeap-1.1.0-win-x64.zip.sha256"},
           {"name":"LookLeap-1.1.0.zip","browser_download_url":"{{Downloads}}/v1.1.0/LookLeap-1.1.0.zip"},
           {"name":"LookLeap-9.9.9-win-x64.zip","browser_download_url":"https://evil.example/LookLeap-9.9.9-win-x64.zip"}
         ]}
        """;
        var release = Parse(json)!;
        Assert.Equal(SemanticVersion.Parse("1.1.0"), release.Version);
        Assert.Equal($"{Downloads}/v1.1.0/LookLeap-1.1.0-win-x64.zip", release.ArchiveURL);
        Assert.Equal($"{Downloads}/v1.1.0/LookLeap-1.1.0-win-x64.zip.sha256", release.ChecksumURL);
        Assert.Equal("Faster.", release.Notes);
        Assert.True(release.Version > SemanticVersion.Parse("1.0.0")!.Value);
    }

    /// <summary>The same release answer serves the Mac app, which looks for its own archive name.</summary>
    [Fact]
    public void TheArchiveNameCanBeChosen()
    {
        var json = $$"""
        {"tag_name":"v1.1.0",
         "assets":[
           {"name":"LookLeap-1.1.0-win-x64.zip","browser_download_url":"{{Downloads}}/v1.1.0/LookLeap-1.1.0-win-x64.zip"},
           {"name":"LookLeap-1.1.0.zip","browser_download_url":"{{Downloads}}/v1.1.0/LookLeap-1.1.0.zip"},
           {"name":"LookLeap-1.1.0.zip.sha256","browser_download_url":"{{Downloads}}/v1.1.0/LookLeap-1.1.0.zip.sha256"}
         ]}
        """;
        var mac = Parse(json, version => $"LookLeap-{version.Major}.{version.Minor}.{version.Patch}.zip")!;
        Assert.Equal($"{Downloads}/v1.1.0/LookLeap-1.1.0.zip", mac.ArchiveURL);
        Assert.Equal($"{Downloads}/v1.1.0/LookLeap-1.1.0.zip.sha256", mac.ChecksumURL);
        var windows = Parse(json)!;
        Assert.Equal($"{Downloads}/v1.1.0/LookLeap-1.1.0-win-x64.zip", windows.ArchiveURL);
        Assert.Null(windows.ChecksumURL);
        Assert.Equal("LookLeap-1.1.0-win-x64.zip", Source.WindowsAssetFileName(new SemanticVersion(1, 1, 0)));
    }

    [Fact]
    public void IgnoresDraftsPrereleasesAndForeignDownloads()
    {
        Assert.Null(Parse("""{"tag_name":"v2.0.0","draft":true,"assets":[]}"""));
        Assert.Null(Parse("""{"tag_name":"v2.0.0","prerelease":true,"assets":[]}"""));
        Assert.Null(Parse("""{"tag_name":"v2.0.0-rc.1","assets":[]}"""));
        Assert.Null(Parse("""{"message":"Not Found"}"""));
        Assert.Null(Parse("<html>"));
        var foreign = Parse("""
        {"tag_name":"v2.0.0","html_url":"https://evil.example/x",
         "assets":[{"name":"LookLeap-2.0.0-win-x64.zip","browser_download_url":"https://evil.example/LookLeap-2.0.0-win-x64.zip"}]}
        """)!;
        Assert.Null(foreign.ArchiveURL);  // a download from anywhere else is not offered
        Assert.Equal("https://github.com/jatsrahul/lookleap/releases", foreign.PageURL);
    }

    [Fact]
    public void ChecksAtMostOnceADay()
    {
        var now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);
        Assert.True(UpdatePolicy.IsDue(null, now));
        Assert.False(UpdatePolicy.IsDue(now.AddSeconds(-3600), now));
        Assert.True(UpdatePolicy.IsDue(now.AddSeconds(-90_000), now));
        Assert.True(UpdatePolicy.IsDue(now.AddSeconds(5000), now));
    }

    [Fact]
    public void ChecksumFile()
    {
        var hash = string.Concat(Enumerable.Repeat("ab", 32));
        Assert.Equal(hash, UpdatePolicy.ChecksumFromFile($"{hash.ToUpperInvariant()}  LookLeap-1.1.0-win-x64.zip\n"));
        Assert.Equal(hash, UpdatePolicy.ChecksumFromFile($"{hash}\r\n"));  // as Windows tools write it
        Assert.Null(UpdatePolicy.ChecksumFromFile("abc  file.zip"));
        Assert.Null(UpdatePolicy.ChecksumFromFile(""));
        Assert.Null(UpdatePolicy.ChecksumFromFile(string.Concat(Enumerable.Repeat("zz", 32))));
    }
}
