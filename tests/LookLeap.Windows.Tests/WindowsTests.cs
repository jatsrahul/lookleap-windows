using System.Text;
using LookLeap.App;
using LookLeap.Core;

namespace LookLeap.WindowsTests;

// These tests need Windows itself: its displays, its cursor, its input
// counters. They run on the Windows build machine (one virtual display,
// nobody at the keyboard) and on any developer's PC. Everything they change
// (the cursor's place, files in a temporary folder) is put back.

public sealed class DisplayTests
{
    [Fact]
    public void TheDisplayArrangementIsReadable()
    {
        ScreenLayout layout = DisplayProvider.CurrentLayout();
        Assert.NotEmpty(layout.Screens);
        Assert.Single(layout.Screens, screen => screen.IsMain);
        Assert.Equal(layout.Screens.Count, layout.Screens.Select(screen => screen.Id).Distinct().Count());
        foreach (ScreenInfo screen in layout.Screens)
        {
            Console.WriteLine($"WINDOWS display {screen.Name}: {screen.Frame.Width}x{screen.Frame.Height} at {screen.Frame.X},{screen.Frame.Y} id={screen.Id}");
            Assert.True(screen.Frame.Width > 0 && screen.Frame.Height > 0);
            Assert.False(string.IsNullOrWhiteSpace(screen.Name));
            // The identifier carries the place and the size, so a display that is moved gets its own calibration.
            Assert.Contains("@", screen.Id);
        }
        // The primary display has its top-left corner at the origin of the cursor's coordinates.
        ScreenInfo main = layout.Screens.Single(screen => screen.IsMain);
        Assert.Equal((0, 0), (main.Frame.X, main.Frame.Y));
        Assert.False(string.IsNullOrEmpty(layout.Signature));
        // Reading it twice gives the same arrangement.
        Assert.Equal(layout, DisplayProvider.CurrentLayout());
    }

    [Fact]
    public void TheSplitTestLayoutIsTheTwoHalvesOfThePrimaryDisplay()
    {
        ScreenInfo main = DisplayProvider.CurrentLayout().Screens.Single(screen => screen.IsMain);
        ScreenLayout halves = TestLayout.Halves(main.Frame);
        Assert.Equal(2, halves.Screens.Count);
        Assert.Equal(main.Frame.Width, halves.Screens[0].Frame.Width + halves.Screens[1].Frame.Width);
        Assert.Equal(main.Frame.X, halves.Screens[0].Frame.X);
        Assert.Equal(halves.Screens[0].Frame.MaxX, halves.Screens[1].Frame.X);
        Assert.Equal(main.Frame.Height, halves.Screens[1].Frame.Height);
    }

    [Fact]
    public void ScalingOfADisplayIsReadable()
    {
        float scale = DisplayProvider.ScaleAt(new Point(10, 10));
        Console.WriteLine($"WINDOWS scaling of the primary display: {scale:0.00}");
        Assert.InRange(scale, 0.5f, 5f);
    }
}

public sealed class CursorTests
{
    [Fact]
    public void MovesTheCursorAndReadsItBackAtTwoPoints()
    {
        ScreenInfo main = DisplayProvider.CurrentLayout().Screens.Single(screen => screen.IsMain);
        ScreenPoint? original = CursorController.Location();
        Assert.NotNull(original);
        try
        {
            ScreenPoint[] targets =
            [
                new(Math.Round(main.Frame.Center.X + 37), Math.Round(main.Frame.Center.Y + 23)),
                new(Math.Round(main.Frame.X + main.Frame.Width * 0.25), Math.Round(main.Frame.Y + main.Frame.Height * 0.3)),
            ];
            foreach (ScreenPoint target in targets)
            {
                CursorMove move = CursorController.Warp(target);
                Thread.Sleep(60);
                ScreenPoint? landed = CursorController.Location();
                Console.WriteLine($"WINDOWS cursor sent to {target.X},{target.Y} landed at {landed?.X},{landed?.Y} second attempt={move.SecondAttempt}");
                Assert.True(move.Accepted, "Windows refused to move the cursor");
                Assert.NotNull(landed);
                Assert.InRange(Math.Abs(landed!.Value.X - target.X), 0, CursorController.Tolerance);
                Assert.InRange(Math.Abs(landed.Value.Y - target.Y), 0, CursorController.Tolerance);
            }
        }
        finally
        {
            if (original is { } back) CursorController.Warp(back);
        }
    }
}

public sealed class HandActivityTests
{
    [Fact]
    public void TheInputCountersAreReadable()
    {
        double sinceInput = HandMonitor.SecondsSinceAnyInput();
        Console.WriteLine($"WINDOWS seconds since any input: {sinceInput:0.0}");
        Assert.False(double.IsNaN(sinceInput));
        Assert.True(sinceInput >= 0);
        // Nobody is pressing a mouse button on a build machine; on a desk the answer is just as readable.
        _ = HandMonitor.MouseButtonDown();

        var hands = new HandMonitor();
        ScreenPoint cursor = CursorController.Location() ?? new ScreenPoint(0, 0);
        HandActivity first = hands.Sample(Clock.Now, cursor);
        HandActivity second = hands.Sample(Clock.Now, cursor);
        Assert.True(second.SecondsSinceMouseMove >= 0);
        Assert.True(second.SecondsSinceKey >= 0);
        Assert.Equal(first.MouseButtonDown, second.MouseButtonDown);
    }

    [Fact]
    public void AJumpMadeByTheAppIsNotTakenForTheHand()
    {
        ScreenInfo main = DisplayProvider.CurrentLayout().Screens.Single(screen => screen.IsMain);
        ScreenPoint? original = CursorController.Location();
        Assert.NotNull(original);
        try
        {
            var hands = new HandMonitor();
            hands.Sample(Clock.Now, original!.Value);
            var target = new ScreenPoint(Math.Round(main.Frame.Center.X - 51), Math.Round(main.Frame.Center.Y + 17));
            CursorMove move = CursorController.Warp(target);
            Assert.True(move.Accepted);
            hands.NoteOwnMove(move.Landed ?? target);
            Thread.Sleep(120);
            HandActivity after = hands.Sample(Clock.Now, CursorController.Location() ?? target);
            // The move itself must not have reset "seconds since the mouse moved" to (nearly) zero.
            Assert.True(after.SecondsSinceMouseMove > 0.1, $"the jump was counted as a movement by hand ({after.SecondsSinceMouseMove:0.000} s)");
        }
        finally
        {
            if (original is { } back) CursorController.Warp(back);
        }
    }

    [Fact]
    public void SessionAndPowerStateCanBeRead()
    {
        using var session = new SessionMonitor(() => { });
        SessionPause pause = session.Pause;
        Console.WriteLine($"WINDOWS session pause: {pause}; on battery: {PowerMonitor.OnBattery}; battery saver: {PowerMonitor.BatterySaver}; "
            + $"remote session: {SystemInformation.TerminalServerSession}; camera switches: {CameraPrivacy.Current}");
        Assert.True(Enum.IsDefined(pause));
        Assert.True(Enum.IsDefined(CameraPrivacy.Current));
        Assert.Equal("ms-settings:privacy-webcam", CameraPrivacy.SettingsAddress);
    }
}

public sealed class SettingsTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "lookleap-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    /// <summary>A small calibration made from invented measurements: two screens that are easy to tell apart.</summary>
    private static CalibrationProfile SampleProfile(ScreenLayout layout)
    {
        IReadOnlyList<CalibrationPoint> points = CalibrationPlan.PointsFor(layout);
        var recorder = new CalibrationRecorder(points);
        var random = new Random(7);
        for (int index = 0; index < points.Count; index++)
        {
            double side = points[index].ScreenID == layout.Screens[0].Id ? -0.4 : 0.4;
            for (int frame = 0; frame < 12; frame++)
            {
                double Wobble() => (random.NextDouble() - 0.5) * 0.03;
                double yaw = side + (points[index].U - 0.5) * 0.3 + Wobble();
                double pitch = (points[index].V - 0.5) * -0.2 + Wobble();
                recorder.Add(new FaceSample(frame * 0.05, [yaw, pitch, yaw * 0.7 + Wobble(), -0.8 + pitch * 0.5 + Wobble(), Wobble(), Wobble()]), index);
            }
        }
        TrainingResult trained = GazeModel.Train(recorder);
        Assert.True(trained.IsSuccess, trained.Error?.Description);
        return new CalibrationProfile(layout.Signature, "test-camera", DateTimeOffset.UnixEpoch, trained.Model!, trained.Quality!);
    }

    [Fact]
    public void SettingsAndCalibrationSurviveARoundTripInATemporaryFolder()
    {
        string path = Path.Combine(_folder, "nested", "state.json");
        var file = new StateFile(path);
        // Nothing there yet: the defaults.
        Assert.Equal(new StoredState(), file.Load());

        ScreenLayout layout = TestLayout.Halves(new ScreenRect(0, 0, 1920, 1080));
        CalibrationProfile profile = SampleProfile(layout);
        var state = new StoredState(new LookLeapSettings
        {
            Enabled = false,
            CameraID = @"\\?\USB#VID_046D&PID_0825&MI_00#6&1a2b3c4d&0&0000#{e5323777-f976-4f5b-9b55-b94699c46e44}\GLOBAL",
            Responsiveness = Responsiveness.Relaxed,
            Sensitivity = Sensitivity.Careful,
            JumpTarget = JumpTarget.Center,
            ShowJumpHighlight = false,
            PauseOnBattery = true,
            LearnFromMouse = false,
        });
        state.Save(profile);
        file.Save(state);

        Assert.True(File.Exists(path));
        Assert.False(File.Exists(path + ".tmp"), "the temporary copy is moved into place");
        StoredState loaded = new StateFile(path).Load();
        Assert.Equal(state.Settings, loaded.Settings);
        Assert.Equal(profile, loaded.Profile(layout.Signature, "test-camera"));
        Assert.Null(loaded.Profile(layout.Signature, "another-camera"));

        // A file cut short (a power failure) means the defaults, not a crash.
        File.WriteAllText(path, "{ \"settings\": { \"enabled\": fal", Encoding.UTF8);
        Assert.Equal(new StoredState(), new StateFile(path).Load());
    }

    [Fact]
    public void TheUsualPlaceIsTheUsersOwnSettingsFolder()
    {
        string expected = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LookLeap", "state.json");
        Assert.Equal(expected, StateFile.DefaultPath);
    }
}

public sealed class SelfTestTests
{
    [Fact]
    public void TheSelfTestPasses()
    {
        var failures = new List<string>();
        Dictionary<string, object?> report = SelfTest.BuildReport(failures);
        report["failures"] = failures;
        Console.WriteLine("WINDOWS self-test report:\n" + JsonOut.Write(report));
        Assert.Empty(failures);
        Assert.Equal(AppInfo.VersionText, report["version"]);
        Assert.NotEmpty((List<string>)report["screens"]!);
        Assert.True(report.ContainsKey("visionMillisecondsPerFrame"), "the sample face was analysed and timed");
    }

    [Fact]
    public void TheBuiltInSamplePictureAndTheIconCanBeRead()
    {
        PixelFrame? face = Pictures.SampleFace();
        Assert.NotNull(face);
        Assert.Equal((320, 240), (face!.Width, face.Height));
        Assert.Equal(face.Width * face.Height * 4, face.Bgra.Length);
        // Not one flat colour.
        Assert.True(face.Bgra.Distinct().Count() > 50);
        Assert.NotNull(ScaledForm.AppIcon);
    }

    [Fact]
    public void TheEyeIsDrawnInItsThreeStates()
    {
        using Bitmap open = EyeGlyph.Render(32, Mood.Following, Color.White, Color.Orange);
        using Bitmap crossed = EyeGlyph.Render(32, Mood.Resting, Color.White, Color.Orange);
        using Bitmap warning = EyeGlyph.Render(32, Mood.Attention, Color.White, Color.Orange);
        static int Inked(Bitmap picture)
        {
            int count = 0;
            for (int y = 0; y < picture.Height; y++)
            {
                for (int x = 0; x < picture.Width; x++)
                {
                    if (picture.GetPixel(x, y).A > 128) count++;
                }
            }
            return count;
        }
        static bool Same(Bitmap a, Bitmap b)
        {
            for (int y = 0; y < a.Height; y++)
            {
                for (int x = 0; x < a.Width; x++)
                {
                    if (a.GetPixel(x, y) != b.GetPixel(x, y)) return false;
                }
            }
            return true;
        }
        Assert.InRange(Inked(open), 60, 700);
        Assert.False(Same(open, crossed));
        Assert.False(Same(open, warning));
        Assert.False(Same(crossed, warning));
        // The corner of the picture stays clear: the eye sits on whatever is behind it.
        Assert.Equal(0, open.GetPixel(0, 0).A);

        foreach (Mood mood in Enum.GetValues<Mood>())
        {
            using Icon dark = EyeGlyph.TrayIcon(mood, 16, lightTaskbar: false);
            using Icon light = EyeGlyph.TrayIcon(mood, 32, lightTaskbar: true);
            Assert.Equal(16, dark.Width);
            Assert.Equal(32, light.Width);
        }
    }
}

public sealed class UpdateRuleTests
{
    private static readonly UpdateSource Source = AppInfo.Updates;

    [Fact]
    public void TheUpdateCheckLooksInOnePlaceOnly()
    {
        Assert.Equal("https://api.github.com/repos/jatsrahul/lookleap-windows/releases/latest", Source.LatestReleaseURL);
        Assert.Equal("LookLeap-1.4.0-win-x64.zip", Source.WindowsAssetFileName(new SemanticVersion(1, 4, 0)));
    }

    [Fact]
    public void ADownloadIsAcceptedOnlyFromThisProjectsReleases()
    {
        const string good = "https://github.com/jatsrahul/lookleap-windows/releases/download/v0.2.0/LookLeap-0.2.0-win-x64.zip";
        Assert.True(Source.IsTrustedDownload(good));
        Assert.False(Source.IsTrustedDownload(good.Replace("https://", "http://")));
        Assert.False(Source.IsTrustedDownload(good.Replace("jatsrahul", "someone-else")));
        Assert.False(Source.IsTrustedDownload(good.Replace("lookleap-windows", "lookleap")));
        Assert.False(Source.IsTrustedDownload(good.Replace("github.com", "github.com.example.org")));
        Assert.False(Source.IsTrustedDownload(good.Replace("github.com", "user@github.com")));
        Assert.False(Source.IsTrustedDownload("https://github.com/jatsrahul/lookleap-windows/releases/download/../../../evil/x.zip"));
        Assert.False(Source.IsTrustedDownload("https://example.org/LookLeap-0.2.0-win-x64.zip"));

        // After the download, the address it was finally served from is checked too.
        Assert.True(Updater.IsAllowedDownloadHost(new Uri("https://objects.githubusercontent.com/github-production-release-asset/x")));
        Assert.True(Updater.IsAllowedDownloadHost(new Uri("https://github.com/jatsrahul/lookleap-windows/releases/download/v1/x.zip")));
        Assert.False(Updater.IsAllowedDownloadHost(new Uri("http://objects.githubusercontent.com/x")));
        Assert.False(Updater.IsAllowedDownloadHost(new Uri("https://githubusercontent.com.example.org/x")));
        Assert.False(Updater.IsAllowedDownloadHost(new Uri("https://example.org/x")));
        Assert.False(Updater.IsAllowedDownloadHost(null));
    }

    [Fact]
    public void TheChecksumIsSha256AsPublished()
    {
        Assert.Equal(
            "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad",
            Updater.Sha256Hex(Encoding.ASCII.GetBytes("abc")));
        Assert.Equal(
            "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad",
            UpdatePolicy.ChecksumFromFile("BA7816BF8F01CFEA414140DE5DAE2223B00361A396177A9CB410FF61F20015AD  LookLeap-0.2.0-win-x64.zip\r\n"));
        Assert.Null(UpdatePolicy.ChecksumFromFile("not a checksum"));
        Assert.Null(UpdatePolicy.ChecksumFromFile(""));
    }

    [Fact]
    public void AReleaseIsReadAndOnlyItsOwnFilesAreOffered()
    {
        const string json = """
            {
              "tag_name": "v0.2.0", "draft": false, "prerelease": false, "body": "Notes",
              "html_url": "https://github.com/jatsrahul/lookleap-windows/releases/tag/v0.2.0",
              "assets": [
                { "name": "LookLeap-0.2.0-win-x64.zip",
                  "browser_download_url": "https://github.com/jatsrahul/lookleap-windows/releases/download/v0.2.0/LookLeap-0.2.0-win-x64.zip" },
                { "name": "LookLeap-0.2.0-win-x64.zip.sha256",
                  "browser_download_url": "https://github.com/jatsrahul/lookleap-windows/releases/download/v0.2.0/LookLeap-0.2.0-win-x64.zip.sha256" },
                { "name": "LookLeap-0.2.0-setup.exe",
                  "browser_download_url": "https://github.com/jatsrahul/lookleap-windows/releases/download/v0.2.0/LookLeap-0.2.0-setup.exe" }
              ]
            }
            """;
        ReleaseInfo? release = ReleaseInfo.Parse(Encoding.UTF8.GetBytes(json), Source);
        Assert.NotNull(release);
        Assert.Equal(new SemanticVersion(0, 2, 0), release!.Version);
        Assert.EndsWith("/LookLeap-0.2.0-win-x64.zip", release.ArchiveURL);
        Assert.EndsWith("/LookLeap-0.2.0-win-x64.zip.sha256", release.ChecksumURL);
        Assert.True(release.Version > AppInfo.Version || AppInfo.Version >= new SemanticVersion(0, 2, 0));

        // The same release with its files somewhere else offers nothing to install.
        ReleaseInfo? moved = ReleaseInfo.Parse(Encoding.UTF8.GetBytes(json.Replace("github.com/jatsrahul", "example.org/jatsrahul")), Source);
        Assert.Null(moved?.ArchiveURL);
    }

    [Fact]
    public void AnUpdateMustBeThisAppAtTheClaimedVersion()
    {
        // The app's own program file, as built for these tests, stands in for a download.
        string?[] places = [typeof(AppInfo).Assembly.Location, Path.Combine(AppContext.BaseDirectory, "LookLeap.dll")];
        string? program = places.FirstOrDefault(place => !string.IsNullOrEmpty(place) && File.Exists(place));
        Assert.True(program is not null, "the app's program file was not found beside the tests");
        Assert.Null(Updater.ValidateProgram(program!, AppInfo.Version));
        Assert.NotNull(Updater.ValidateProgram(program!, new SemanticVersion(99, 0, 0)));
        // Some other program is not LookLeap, whatever its version.
        Assert.NotNull(Updater.ValidateProgram(Environment.ProcessPath!, AppInfo.Version));
        Assert.NotNull(Updater.ValidateProgram(Path.Combine(Path.GetTempPath(), "no-such-file.exe"), AppInfo.Version));
    }

    [Fact]
    public void ACheckIsDueOnceADay()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        Assert.True(UpdatePolicy.IsDue(null, now));
        Assert.False(UpdatePolicy.IsDue(now.AddHours(-2), now));
        Assert.True(UpdatePolicy.IsDue(now.AddHours(-25), now));
        // A clock that jumped backwards must not silence the check for ever.
        Assert.True(UpdatePolicy.IsDue(now.AddHours(3), now));
    }
}
