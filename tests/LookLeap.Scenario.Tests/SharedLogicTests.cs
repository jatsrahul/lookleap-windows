using System.Text;
using LookLeap.App;
using LookLeap.Core;

namespace LookLeap.ScenarioTests;

// The parts of the app that have no Windows call in them: the frame path
// with its rate limit and still-frame reuse, the rule that keeps analysis
// within its share of the processor, the logic that tells mouse movement
// from typing, the camera privacy rules, the developer switches, the panel's
// wording and the update script. They run here exactly as they do in the app.

public sealed class FramePathTests
{
    /// <summary>A frame of footage in which the person faces a screen: the middle of the first screen's calibration stretch.</summary>
    private static Picture FaceFrame()
    {
        Scenario.Stretch stretch = Footage.Script().Calibration[1];
        return Footage.Frame(stretch.Clip, (stretch.From + stretch.To) / 2);
    }

    /// <summary>
    /// Frames go down the app's frame path: analysed the first time, answered
    /// from the still-frame check when the same picture comes again while
    /// reuse is allowed, dropped unread when they come too soon.
    /// </summary>
    [Fact]
    public void TheSameSceneIsNotAnalysedTwiceAndEarlyFramesAreDropped()
    {
        Picture picture = FaceFrame();
        double clock = 10;
        using var pipeline = new FramePipeline(() => clock);
        pipeline.Restart();
        pipeline.SetAnalysisInterval(0.1);

        Assert.True(pipeline.IsDue(clock));
        Assert.Equal(FrameOutcome.Handled,
            pipeline.Process(picture.Bgra, picture.Width, picture.Height, picture.Stride, out FaceSample? first, out double at));
        Assert.NotNull(first);
        Assert.Equal(10, at);
        Assert.Equal((1, 0), pipeline.FrameCounts);

        // 20 ms later: too soon for a rate of ten a second.
        clock += 0.02;
        Assert.False(pipeline.IsDue(clock));
        Assert.Equal(FrameOutcome.NotDue,
            pipeline.Process(picture.Bgra, picture.Width, picture.Height, picture.Stride, out _, out _));
        Assert.Equal((1, 0), pipeline.FrameCounts);

        // The same picture again, in time, with reuse allowed: answered without analysis.
        pipeline.SetStillFrameReuse(true);
        clock += 0.1;
        Assert.Equal(FrameOutcome.Handled,
            pipeline.Process(picture.Bgra, picture.Width, picture.Height, picture.Stride, out FaceSample? second, out _));
        Assert.NotNull(second);
        Assert.Equal(first!.Features, second!.Features);
        Assert.Equal(clock, second.Time);
        Assert.Equal((1, 1), pipeline.FrameCounts);

        // With reuse switched off (a look is being confirmed) every frame is measured afresh.
        pipeline.SetStillFrameReuse(false);
        clock += 0.1;
        Assert.Equal(FrameOutcome.Handled,
            pipeline.Process(picture.Bgra, picture.Width, picture.Height, picture.Stride, out _, out _));
        Assert.Equal((2, 1), pipeline.FrameCounts);

        // A restart (another camera) starts counting again.
        pipeline.Restart();
        Assert.Equal((0, 0), pipeline.FrameCounts);
    }

    [Fact]
    public void ALargeFrameIsScaledDownAndStillShowsTheFace()
    {
        Picture small = FaceFrame();
        // The same picture blown up to four times the width and height, as a 1536-pixel-wide camera would deliver it.
        int factor = 4;
        int width = small.Width * factor, height = small.Height * factor;
        byte[] large = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                Buffer.BlockCopy(small.Bgra, (y / factor * small.Width + x / factor) * 4, large, (y * width + x) * 4, 4);
            }
        }
        Assert.Equal((640, 477), FrameScaler.TargetSize(width, height));
        Assert.Equal((640, 480), FrameScaler.TargetSize(640, 480));
        Assert.Equal((640, 360), FrameScaler.TargetSize(1920, 1080));

        double clock = 5;
        using var pipeline = new FramePipeline(() => clock);
        int seenWidth = 0, seenHeight = 0;
        pipeline.SetTap((_, w, h, _) =>
        {
            seenWidth = w;
            seenHeight = h;
        });
        Assert.Equal(FrameOutcome.Handled, pipeline.Process(large, width, height, width * 4, out FaceSample? sample, out _));
        Assert.NotNull(sample);
        Assert.Equal((640, 477), (seenWidth, seenHeight));

        // The face in the scaled frame measures like the face in the original.
        using var direct = new FramePipeline(() => clock);
        direct.Process(small.Bgra, small.Width, small.Height, small.Stride, out FaceSample? original, out _);
        Assert.NotNull(original);
        Assert.Equal(original![GazeFeature.Yaw], sample![GazeFeature.Yaw], 1);
    }

    [Fact]
    public void ScalingAveragesAndKeepsAFlatColourFlat()
    {
        int width = 1280, height = 720;
        byte[] source = new byte[width * height * 4];
        for (int i = 0; i < source.Length; i += 4)
        {
            source[i] = 10;
            source[i + 1] = 120;
            source[i + 2] = 230;
            source[i + 3] = 255;
        }
        (int w, int h) = FrameScaler.TargetSize(width, height);
        byte[] target = new byte[w * h * 4];
        FrameScaler.Scale(source, width, height, width * 4, target, w, h);
        Assert.Equal((640, 360), (w, h));
        for (int i = 0; i < target.Length; i += 4)
        {
            Assert.Equal((10, 120, 230, 255), (target[i], target[i + 1], target[i + 2], target[i + 3]));
        }

        // A checkerboard of single pixels becomes its average, not one of its two colours.
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                byte level = (byte)(((x + y) & 1) == 0 ? 0 : 200);
                int at = (y * width + x) * 4;
                source[at] = source[at + 1] = source[at + 2] = level;
            }
        }
        FrameScaler.Scale(source, width, height, width * 4, target, w, h);
        Assert.Equal(100, target[(100 * w + 100) * 4]);
    }

    [Fact]
    public void SlowAnalysisMeansFewerFramesNotMoreProcessor()
    {
        // A fast PC: the wanted rate, a hair early.
        Assert.Equal(0.09, AnalysisPacing.Spacing(0.1, 0.005, urgent: false), 6);
        // 40 ms per analysis at rest: a fifth of a core allows one every 200 ms.
        Assert.Equal(0.2, AnalysisPacing.Spacing(0.1, 0.040, urgent: false), 6);
        // While a look is being confirmed analysis may take half a core.
        Assert.Equal(0.08, AnalysisPacing.Spacing(0.05, 0.040, urgent: true), 6);
        Assert.Equal(0.045, AnalysisPacing.Spacing(0.05, 0.010, urgent: true), 6);
        // Whatever the cost, the share of one core stays within the limit.
        foreach (double cost in new[] { 0.01, 0.03, 0.08, 0.2 })
        {
            Assert.True(cost / AnalysisPacing.Spacing(0.1, cost, urgent: false) <= AnalysisPacing.RestingDuty + 1e-9);
            Assert.True(cost / AnalysisPacing.Spacing(0.05, cost, urgent: true) <= AnalysisPacing.UrgentDuty + 1e-9);
        }
    }

    [Fact]
    public void ReuseOfTheLastAnswerOnlyWhileResting()
    {
        var onOwnScreen = new EngineOutput { Hold = HoldReason.AlreadyThere, Status = TrackingStatus.Tracking };
        var away = new EngineOutput { Hold = HoldReason.LookingAway, Status = TrackingStatus.LookingAway };
        var noFace = new EngineOutput { Hold = HoldReason.NoFace, Status = TrackingStatus.NoFace };
        var dwelling = new EngineOutput { Hold = HoldReason.Dwelling, PendingScreen = "b" };
        var jumped = new EngineOutput { Jump = ("b", new ScreenPoint(1, 1)) };
        var uncertain = new EngineOutput { Hold = HoldReason.Uncertain };

        Assert.True(RestingRule.IsResting(onOwnScreen, 0));
        Assert.True(RestingRule.IsResting(away, 0));
        Assert.False(RestingRule.IsResting(dwelling, 0));
        Assert.False(RestingRule.IsResting(jumped, 0));
        Assert.False(RestingRule.IsResting(uncertain, 0));
        // A face that has only just been lost may be back any moment: keep analysing.
        Assert.False(RestingRule.IsResting(noFace, 1.0));
        Assert.True(RestingRule.IsResting(noFace, 5.0));
    }
}

public sealed class HandTrackerTests
{
    [Fact]
    public void ACursorThatMovedWithInputIsTheHand()
    {
        var hands = new HandTracker();
        // First look: nothing is known yet.
        HandActivity start = hands.Sample(100.0, 500, 400, secondsSinceAnyInput: 30, mouseButtonDown: false);
        Assert.True(start.SecondsSinceMouseMove > 1e6);

        // The cursor is somewhere else and the system saw input a moment ago: the mouse was moved.
        HandActivity moved = hands.Sample(100.1, 520, 410, secondsSinceAnyInput: 0.03, mouseButtonDown: false);
        Assert.InRange(moved.SecondsSinceMouseMove, 0, 0.11);
        Assert.False(moved.MouseButtonDown);

        // It then rests; the time since the movement grows.
        HandActivity later = hands.Sample(100.9, 520, 410, secondsSinceAnyInput: 0.83, mouseButtonDown: false);
        Assert.InRange(later.SecondsSinceMouseMove, 0.8, 0.9);
    }

    [Fact]
    public void TheAppsOwnJumpIsNotTheHand()
    {
        var hands = new HandTracker();
        hands.Sample(50.0, 100, 100, secondsSinceAnyInput: 20, mouseButtonDown: false);
        // LookLeap sends the cursor to the other display and says so.
        hands.NoteOwnMove(2500, 600);
        HandActivity after = hands.Sample(50.1, 2500, 600, secondsSinceAnyInput: 20.1, mouseButtonDown: false);
        Assert.True(after.SecondsSinceMouseMove > 1e6, "a jump is not a manual movement");
        // Even if Windows counted the jump itself as input, the cursor is where the app put it.
        HandActivity counted = hands.Sample(50.2, 2500, 600, secondsSinceAnyInput: 0.1, mouseButtonDown: false);
        Assert.True(counted.SecondsSinceMouseMove > 1e6);
    }

    [Fact]
    public void ACursorMovedByAProgramIsNotTheHand()
    {
        var hands = new HandTracker();
        hands.Sample(10.0, 100, 100, secondsSinceAnyInput: 60, mouseButtonDown: false);
        // The cursor is elsewhere, but nobody has touched keyboard or mouse for a minute.
        HandActivity moved = hands.Sample(10.1, 900, 300, secondsSinceAnyInput: 60.1, mouseButtonDown: false);
        Assert.True(moved.SecondsSinceMouseMove > 1e6);
    }

    [Fact]
    public void InputWithoutCursorMovementIsTyping()
    {
        var hands = new HandTracker();
        hands.Sample(10.0, 100, 100, secondsSinceAnyInput: 60, mouseButtonDown: false);
        HandActivity typing = hands.Sample(10.1, 100, 100, secondsSinceAnyInput: 0.02, mouseButtonDown: false);
        Assert.InRange(typing.SecondsSinceKey, 0, 0.11);
        Assert.True(typing.SecondsSinceMouseMove > 1e6, "typing is not mouse movement");

        // A button held down is reported as it is: a drag may be in progress.
        HandActivity dragging = hands.Sample(10.2, 130, 100, secondsSinceAnyInput: 0.01, mouseButtonDown: true);
        Assert.True(dragging.MouseButtonDown);
        Assert.InRange(dragging.SecondsSinceMouseMove, 0, 0.11);
    }

    [Fact]
    public void AMovementWhileTheCameraWasOffIsDatedByTheLastInput()
    {
        var hands = new HandTracker();
        hands.Sample(10.0, 100, 100, secondsSinceAnyInput: 5, mouseButtonDown: false);
        // No frames for a minute. The mouse was moved 40 seconds ago and not since.
        HandActivity back = hands.Sample(70.0, 800, 500, secondsSinceAnyInput: 40, mouseButtonDown: false);
        Assert.InRange(back.SecondsSinceMouseMove, 39.9, 40.1);
    }

    [Fact]
    public void TheHandKeepsTheCursorFromJumping()
    {
        // The pieces together: a look at the other screen is held back while the mouse is moving.
        var decider = new SwitchDecider(new SwitchConfig());
        var hands = new HandTracker();
        var look = new Classification("b", 0.2, "a", 9, 8.8, OnScreen: true, Away: false);
        hands.Sample(0, 10, 10, 30, false);
        Decision decision = default;
        for (int i = 1; i <= 6; i++)
        {
            // The mouse moves a little with every frame.
            HandActivity activity = hands.Sample(i * 0.1, 10 + i * 3, 10, 0.01, false);
            decision = decider.Step(i * 0.1, look, "a", activity);
            Assert.False(decision.IsJump);
        }
        Assert.Equal(HoldReason.MouseInUse, decision.HoldReason);
        // The hand lets go; a second later the cursor follows the eyes.
        for (int i = 7; i <= 20 && !decision.IsJump; i++)
        {
            HandActivity activity = hands.Sample(i * 0.1, 28, 10, (i - 6) * 0.1, false);
            decision = decider.Step(i * 0.1, look, "a", activity);
        }
        Assert.True(decision.IsJump);
        Assert.Equal("b", decision.JumpTo);
    }
}

public sealed class CameraConsentTests
{
    /// <summary>A recorded state of the privacy switches: (whole PC?, key, name) -> value.</summary>
    private static CameraConsent.Lookup State(params (bool Machine, string Key, string Name, string Value)[] values) =>
        (machine, key, name) => values
            .Where(v => v.Machine == machine && v.Key == key && v.Name == name)
            .Select(v => v.Value)
            .FirstOrDefault();

    [Fact]
    public void TheSwitchesAreReadAsWindowsStoresThem()
    {
        // A fresh Windows: nothing is recorded, everything is allowed.
        Assert.Equal(PermissionState.Granted, CameraConsent.Evaluate(State()));
        // Everything explicitly allowed.
        Assert.Equal(PermissionState.Granted, CameraConsent.Evaluate(State(
            (true, CameraConsent.ConsentKey, "Value", "Allow"),
            (false, CameraConsent.ConsentKey, "Value", "Allow"),
            (false, CameraConsent.DesktopAppsKey, "Value", "Allow"))));
        // "Camera access" off for the whole device.
        Assert.Equal(PermissionState.Denied, CameraConsent.Evaluate(State(
            (true, CameraConsent.ConsentKey, "Value", "Deny"))));
        // "Let apps access your camera" off for this user.
        Assert.Equal(PermissionState.Denied, CameraConsent.Evaluate(State(
            (false, CameraConsent.ConsentKey, "Value", "Deny"))));
        // "Let desktop apps access your camera" off.
        Assert.Equal(PermissionState.Denied, CameraConsent.Evaluate(State(
            (false, CameraConsent.ConsentKey, "Value", "Allow"),
            (false, CameraConsent.DesktopAppsKey, "Value", "Deny"))));
    }

    [Fact]
    public void AnOrganisationsPolicyIsToldApartFromTheUsersOwnSwitch()
    {
        Assert.Equal(PermissionState.Restricted, CameraConsent.Evaluate(State(
            (true, CameraConsent.PolicyKey, CameraConsent.PolicyValue, "2"),
            (false, CameraConsent.DesktopAppsKey, "Value", "Allow"))));
        // "User in control" and "force allow" block nothing.
        Assert.Equal(PermissionState.Granted, CameraConsent.Evaluate(State(
            (true, CameraConsent.PolicyKey, CameraConsent.PolicyValue, "0"))));
        Assert.Equal(PermissionState.Granted, CameraConsent.Evaluate(State(
            (true, CameraConsent.PolicyKey, CameraConsent.PolicyValue, "1"))));
    }

    [Fact]
    public void AnAnswerForThisVeryProgramCounts()
    {
        const string program = @"C:\Users\rahul\AppData\Local\Programs\LookLeap\LookLeap.exe";
        string key = CameraConsent.DesktopAppsKey + @"\C:#Users#rahul#AppData#Local#Programs#LookLeap#LookLeap.exe";
        Assert.Equal(PermissionState.Denied, CameraConsent.Evaluate(State((false, key, "Value", "Deny")), program));
        Assert.Equal(PermissionState.Granted, CameraConsent.Evaluate(State((false, key, "Value", "Allow")), program));
        // Another program's answer says nothing about this one.
        Assert.Equal(PermissionState.Granted, CameraConsent.Evaluate(
            State((false, key, "Value", "Deny")), @"C:\Other\LookLeap.exe"));
    }
}

public sealed class DeveloperSwitchTests
{
    [Fact]
    public void SwitchesAreReadFromTheCommandLine()
    {
        LaunchOptions none = LaunchOptions.Parse([]);
        Assert.False(none.IsActive);
        Assert.Empty(none.Problems);

        LaunchOptions panel = LaunchOptions.Parse(["--show-panel"]);
        Assert.True(panel.ShowPanel);
        Assert.True(panel.IsActive);
        Assert.Empty(panel.Problems);

        LaunchOptions all = LaunchOptions.Parse(
            ["--test-layout", "split", "--replay", "clips", "--autotest", "out", "--something-else", "YES"]);
        Assert.True(all.SplitLayout);
        Assert.Equal("clips", all.ReplayFolder);
        Assert.Equal("out", all.AutotestFolder);
        Assert.False(all.ShowPanel);
        Assert.Empty(all.Problems);
    }

    [Fact]
    public void AWrongCommandLineIsNamed()
    {
        Assert.NotEmpty(LaunchOptions.Parse(["--test-layout", "triple"]).Problems);
        Assert.NotEmpty(LaunchOptions.Parse(["--replay"]).Problems);
        Assert.NotEmpty(LaunchOptions.Parse(["--replay", "--show-panel"]).Problems);
        // The scripted run needs both stand-ins: two displays and footage.
        Assert.NotEmpty(LaunchOptions.Parse(["--autotest", "out"]).Problems);
        Assert.NotEmpty(LaunchOptions.Parse(["--autotest", "out", "--replay", "clips"]).Problems);
    }
}

public sealed class PanelTextTests
{
    [Fact]
    public void TheWordsOfTheControlPanel()
    {
        var quality = new CalibrationQuality(0.991, new Dictionary<string, double>(), "head");
        Assert.Equal("Calibration: Excellent, 99%", PanelText.Calibration(quality));
        Assert.Equal(PanelLevel.Good, PanelText.LevelOf(CalibrationGrade.Excellent));
        Assert.Equal(PanelLevel.Good, PanelText.LevelOf(CalibrationGrade.Good));
        Assert.Equal(PanelLevel.Fair, PanelText.LevelOf(CalibrationGrade.Fair));
        Assert.Equal(PanelLevel.Bad, PanelText.LevelOf(CalibrationGrade.Poor));
        // Halves round up, as on the Mac.
        Assert.Equal("99", PanelText.Percent(0.985));
        Assert.Equal("100", PanelText.Percent(1));

        Assert.Equal("A look must last 0.1 s before the cursor follows.", PanelText.SpeedCaption(Responsiveness.Instant));
        Assert.Equal("A look must last 0.2 s before the cursor follows.", PanelText.SpeedCaption(Responsiveness.Fast));
        Assert.Equal("A look must last 0.35 s before the cursor follows.", PanelText.SpeedCaption(Responsiveness.Balanced));
        Assert.Equal("A look must last 0.6 s before the cursor follows.", PanelText.SpeedCaption(Responsiveness.Relaxed));
        Assert.Equal(
            ["Instant", "Fast", "Balanced", "Relaxed"], Enum.GetValues<Responsiveness>().Select(PanelText.TitleOf));

        Assert.Equal("No jumps yet", PanelText.Stats(0, 0));
        Assert.Equal("1 jump · 0 undone", PanelText.Stats(1, 0));
        Assert.Equal("12 jumps · 1 undone", PanelText.Stats(12, 1));
    }

    [Fact]
    public void AReportIsWrittenAsSortedJson()
    {
        var report = new Dictionary<string, object?>
        {
            ["zebra"] = 1,
            ["alpha"] = "a · b",
            ["list"] = new List<object?> { 1.5, null, true, double.PositiveInfinity },
            ["inner"] = new Dictionary<string, object?> { ["y"] = false, ["x"] = JsonOut.Rounded(0.12345) },
        };
        string json = JsonOut.Write(report);
        Assert.True(json.IndexOf("\"alpha\"", StringComparison.Ordinal) < json.IndexOf("\"zebra\"", StringComparison.Ordinal));
        Assert.Contains("a · b", json);
        using var parsed = System.Text.Json.JsonDocument.Parse(json);
        Assert.Equal(1, parsed.RootElement.GetProperty("zebra").GetInt32());
        Assert.Equal(0.123, parsed.RootElement.GetProperty("inner").GetProperty("x").GetDouble());
        // JSON cannot hold infinity; it becomes null.
        Assert.Equal(System.Text.Json.JsonValueKind.Null, parsed.RootElement.GetProperty("list")[3].ValueKind);
    }
}

public sealed class SwapScriptTests
{
    private static readonly string Script = Encoding.ASCII.GetString(SwapScript.FileContent);

    [Fact]
    public void TheScriptIsPlainTextWithWindowsLineEndings()
    {
        Assert.StartsWith("@echo off\r\n", Script);
        Assert.All(SwapScript.FileContent, b => Assert.InRange(b, (byte)9, (byte)126));
        // No lone line feeds: the command interpreter loses its place at labels otherwise.
        Assert.DoesNotContain("\n", Script.Replace("\r\n", ""));
        // No line is indented by the way the script is written down in the source.
        Assert.All(Script.Split("\r\n"), line => Assert.False(line.StartsWith("        ", StringComparison.Ordinal), line));
    }

    [Fact]
    public void TheScriptDoesItsFourJobsInOrder()
    {
        int wait = Script.IndexOf(":wait", StringComparison.Ordinal);
        int moveAside = Script.IndexOf("move /Y \"%APP%\\%%N\" \"%OLD%\\%%N\"", StringComparison.Ordinal);
        int moveIn = Script.IndexOf("move /Y \"%STAGE%\\%%N\" \"%APP%\\%%N\"", StringComparison.Ordinal);
        int restart = Script.IndexOf("start \"\" \"%APP%\\LookLeap.exe\"", StringComparison.Ordinal);
        int deleteSelf = Script.IndexOf("del \"%~f0\"", StringComparison.Ordinal);
        Assert.True(wait > 0 && wait < moveAside, "waits for the app to exit first");
        Assert.True(moveAside < moveIn, "moves the old files aside, then the new ones in");
        Assert.True(moveIn < restart, "then restarts the app");
        Assert.True(restart < deleteSelf, "and deletes itself last");
        // Every label that is jumped to exists.
        foreach (string label in new[] { "wait", "gone", "rollback", "restart", "finish" })
        {
            Assert.Contains("\r\n:" + label + "\r\n", Script);
            Assert.Contains("goto " + label, Script);
        }
        // The folders arrive as arguments; none is written into the script.
        Assert.Contains("set \"APP=%~1\"", Script);
        Assert.Contains("set \"LOCK=%~4\"", Script);
        Assert.DoesNotContain("C:\\", Script);
    }

    [Fact]
    public void FoldersAreHandedOverQuotedAndOddNamesAreRefused()
    {
        string command = SwapScript.CommandLine(
            @"C:\Temp\u.cmd", @"C:\Users\A B\LookLeap\", @"C:\Users\A B\LookLeap\update-staging",
            @"C:\Users\A B\LookLeap\update-old", @"C:\Users\A B\LookLeap\update.lock");
        Assert.Equal(
            "/d /s /c \"\"C:\\Temp\\u.cmd\" \"C:\\Users\\A B\\LookLeap\" \"C:\\Users\\A B\\LookLeap\\update-staging\" "
            + "\"C:\\Users\\A B\\LookLeap\\update-old\" \"C:\\Users\\A B\\LookLeap\\update.lock\"\"",
            command);

        Assert.True(SwapScript.IsSafePath(@"C:\Users\Zoë & Co (x86)\LookLeap"));
        Assert.False(SwapScript.IsSafePath(@"C:\100%\LookLeap"));
        Assert.False(SwapScript.IsSafePath("C:\\a\"b"));
        Assert.False(SwapScript.IsSafePath("C:\\a\nb"));
        Assert.False(SwapScript.IsSafePath(""));
    }
}

public sealed class SamplePictureTests
{
    /// <summary>The picture the app's self-test analyses: a face must be found in it, looking roughly straight ahead.</summary>
    [Fact]
    public void TheBuiltInSamplePictureShowsAFaceLookingAhead()
    {
        Picture picture = Picture.Read(Path.Combine(AppContext.BaseDirectory, "Fixtures", "sample-face.jpg"));
        Assert.Equal((320, 240), (picture.Width, picture.Height));
        using var analyzer = new LookLeap.Vision.FaceAnalyzer();
        LookLeap.Vision.FaceMeasurement? found = analyzer.Analyze(picture.Bgra, picture.Width, picture.Height, picture.Stride);
        Assert.NotNull(found);
        Console.WriteLine($"SAMPLE yaw={found!.Value.Features[0]:0.000} pitch={found.Value.Features[1]:0.000} presence={found.Value.Quality:0.00}");
        Assert.InRange(Math.Abs(found.Value.Features[0]), 0, 0.35);

        // And nothing is found in an empty frame of the size a camera delivers.
        byte[] blank = new byte[640 * 480 * 4];
        Array.Fill(blank, (byte)120);
        analyzer.Reset();
        Assert.Null(analyzer.Analyze(blank, 640, 480, 640 * 4));
    }
}
