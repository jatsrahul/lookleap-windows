using System.Globalization;
using LookLeap.App;
using LookLeap.Core;
using LookLeap.Vision;
using Xunit.Abstractions;

namespace LookLeap.ScenarioTests;

// The recorded footage in tests/Fixtures/clips and its script, scenario.json,
// are what the app's own end-to-end run (--autotest) plays. These tests run
// the same script without any window or the real cursor: the real face
// analysis on every frame, the engine, and a made-up cursor that goes where
// the engine sends it. A change in the vision code or the engine that breaks
// the journey shows up here within seconds, on Linux as well as on Windows.

public sealed class ScenarioTests(ITestOutputHelper output)
{
    /// <summary>Two displays side by side, like the two halves the app is given.</summary>
    private static readonly ScreenLayout Layout = TestLayout.Halves(new ScreenRect(0, 0, 1920, 1080));

    private void Say(string line)
    {
        // Both: the test log, and the console of a plain `dotnet test`.
        output.WriteLine(line);
        Console.WriteLine(line);
    }

    /// <summary>What the camera would have measured in one frame of footage; null when no face is found in it.</summary>
    private static FaceSample? Measure(FaceAnalyzer analyzer, string clip, int number, double time)
    {
        Picture picture = Footage.Frame(clip, number);
        FaceMeasurement? found = analyzer.Analyze(picture.Bgra, picture.Width, picture.Height, picture.Stride);
        return found is { } m ? new FaceSample(time, m.Features, m.Quality, m.FaceCount) : null;
    }

    /// <summary>
    /// Calibrates from the footage: each screen's stretch is handed out evenly
    /// among that screen's nine dots. <paramref name="measure"/> turns a frame
    /// into a reading; the position is the frame's place in its stretch.
    /// </summary>
    private CalibrationProfile Calibrate(Scenario scenario, Func<string, int, int, FaceSample?> measure)
    {
        IReadOnlyList<CalibrationPoint> points = CalibrationPlan.Points(Layout, CalibrationDetail.Precise);
        var recorder = new CalibrationRecorder(points);
        IReadOnlyList<string> screens = Scenario.ScreenIDs(Layout);
        for (int offset = 0; offset < screens.Count; offset++)
        {
            Assert.True(scenario.Calibration.TryGetValue(offset + 1, out Scenario.Stretch stretch),
                $"scenario.json has no calibration footage for screen {offset + 1}");
            var dots = new List<int>();
            for (int index = 0; index < points.Count; index++)
            {
                if (points[index].ScreenID == screens[offset]) dots.Add(index);
            }
            Assert.Equal(9, dots.Count);

            var measured = new List<FaceSample?>();
            int position = 0;
            foreach (int number in Scenario.FrameNumbers(stretch))
            {
                measured.Add(measure(stretch.Clip, number, position));
                position++;
            }
            Say($"SCENARIO calibration screen {offset + 1}: clip {stretch.Clip} {stretch.From}-{stretch.To}, "
                + $"{measured.Count} frames, a face in {measured.Count(sample => sample is not null)}");

            // First each dot gets its own share of the stretch. A short stretch
            // leaves a dot with fewer readings than calibration asks for (20
            // frames are 4 per dot; it wants 6), so the dots then also take the
            // fifth of the dot before them, and so on, until every dot has
            // enough or has seen the whole stretch.
            IReadOnlyList<IReadOnlyList<int>> shares = Scenario.Shares(measured.Count, dots.Count);
            for (int round = 0; round < dots.Count; round++)
            {
                for (int slot = 0; slot < shares.Count; slot++)
                {
                    int dot = dots[(slot + round) % dots.Count];
                    foreach (int index in shares[slot])
                    {
                        if (measured[index] is { } sample) recorder.Add(sample, dot);
                    }
                }
                if (dots.All(recorder.HasEnoughForPoint)) break;
            }
        }

        TrainingResult result = GazeModel.Train(recorder);
        Assert.True(result.IsSuccess, "calibration from the footage failed: " + result.Error?.Description);
        Say(string.Create(CultureInfo.InvariantCulture,
            $"SCENARIO calibration: grade={result.Quality!.Grade} accuracy={result.Quality.Accuracy:0.000} features={result.Quality.FeatureSet}"));
        return new CalibrationProfile(Layout.Signature, "footage", DateTimeOffset.UnixEpoch, result.Model!, result.Quality);
    }

    /// <summary>
    /// The scenario of autotest.md's last section: the real face analysis on
    /// each frame, timestamps 0.1 s apart, a two-screen layout, the engine,
    /// and a simulated cursor that goes where the engine sends it.
    /// </summary>
    [Fact]
    public void TheFootageDrivesTheEngineThroughTheScenario()
    {
        Scenario scenario = Footage.Script();
        using var analyzer = new FaceAnalyzer();
        CalibrationProfile profile = Calibrate(
            scenario, (clip, number, position) => Measure(analyzer, clip, number, position * 0.1));
        var engine = new LookLeapEngine(new LookLeapSettings(), profile);
        IReadOnlyList<string> screens = Scenario.ScreenIDs(Layout);
        // The app's own run starts with the cursor in the middle of the right half.
        ScreenPoint cursor = Layout.ScreenWithID(screens[1])!.Frame.Center;

        var failed = new List<string>();
        int frame = 0;
        foreach (Scenario.Step step in scenario.Steps)
        {
            var jumps = new List<Scenario.Jump>();
            double began = frame * 0.1;
            foreach (int number in Scenario.FrameNumbers(step.Stretch))
            {
                // One frame every tenth of a second, as the footage was recorded.
                double now = frame * 0.1;
                frame++;
                FaceSample? sample = Measure(analyzer, step.Stretch.Clip, number, now);
                EngineOutput result = engine.Step(sample, now, new EngineContext(Layout, cursor));
                if (result.Jump is { } jump)
                {
                    cursor = jump.Point;
                    jumps.Add(new Scenario.Jump(now - began, Scenario.ScreenNumber(jump.ScreenID, Layout) ?? 0));
                }
            }
            int? end = Scenario.ScreenNumber(Layout.ScreenContaining(cursor)?.Id, Layout);
            bool passed = Scenario.Passes(step.Expect, jumps.Select(jump => jump.Screen).ToArray(), end);
            Say(Scenario.Line(step.Name, step.Expect, jumps, end, passed));
            if (!passed) failed.Add(step.Name);
        }
        Assert.True(failed.Count == 0, "steps that did not go as scenario.json says: " + string.Join("; ", failed));
    }

    /// <summary>
    /// The same journey down the app's own frame path: every frame goes
    /// through the rate limit, the still-frame check and the analyzer exactly
    /// as a camera frame does in the app, and the frame path is steered by the
    /// engine's answers the way the app steers it (faster while a look is
    /// being confirmed, reuse of the last answer only while resting).
    /// </summary>
    [Fact]
    public void TheFootageDrivesTheEngineThroughTheAppsFramePath()
    {
        Scenario scenario = Footage.Script();
        double clock = 100;
        using var pipeline = new FramePipeline(() => clock);
        pipeline.Restart();

        FaceSample? Read(string clip, int number)
        {
            Picture picture = Footage.Frame(clip, number);
            FrameOutcome outcome = pipeline.Process(
                picture.Bgra, picture.Width, picture.Height, picture.Stride, out FaceSample? sample, out _);
            Assert.Equal(FrameOutcome.Handled, outcome);
            return sample;
        }

        // Calibration measures every frame afresh, at the urgent rate.
        pipeline.SetStillFrameReuse(false);
        pipeline.SetAnalysisInterval(LookLeapEngine.ActiveInterval, urgent: true);
        CalibrationProfile profile = Calibrate(scenario, (clip, number, _) =>
        {
            clock += 0.1;
            return Read(clip, number);
        });

        var engine = new LookLeapEngine(new LookLeapSettings(), profile);
        pipeline.SetAnalysisInterval(engine.IdleInterval);
        IReadOnlyList<string> screens = Scenario.ScreenIDs(Layout);
        ScreenPoint cursor = Layout.ScreenWithID(screens[1])!.Frame.Center;

        var failed = new List<string>();
        double lastFace = clock;
        foreach (Scenario.Step step in scenario.Steps)
        {
            var jumps = new List<Scenario.Jump>();
            double began = clock + 0.1;
            foreach (int number in Scenario.FrameNumbers(step.Stretch))
            {
                clock += 0.1;
                FaceSample? sample = Read(step.Stretch.Clip, number);
                if (sample is not null) lastFace = clock;
                EngineOutput result = engine.Step(sample, clock, new EngineContext(Layout, cursor));
                if (result.Jump is { } jump)
                {
                    cursor = jump.Point;
                    jumps.Add(new Scenario.Jump(clock - began, Scenario.ScreenNumber(jump.ScreenID, Layout) ?? 0));
                }
                // What the app does with the engine's answer.
                pipeline.SetAnalysisInterval(result.NextInterval, urgent: result.PendingScreen is not null);
                pipeline.SetStillFrameReuse(RestingRule.IsResting(result, clock - lastFace));
            }
            int? end = Scenario.ScreenNumber(Layout.ScreenContaining(cursor)?.Id, Layout);
            bool passed = Scenario.Passes(step.Expect, jumps.Select(jump => jump.Screen).ToArray(), end);
            Say(Scenario.Line(step.Name, step.Expect, jumps, end, passed).Replace("SCENARIO ", "SCENARIO (frame path) "));
            if (!passed) failed.Add(step.Name);
        }
        (int analysed, int reused) = pipeline.FrameCounts;
        Say($"SCENARIO (frame path) frames analysed={analysed} answered without analysis={reused}");
        Assert.True(failed.Count == 0, "steps that did not go as scenario.json says: " + string.Join("; ", failed));
    }

    [Fact]
    public void TheScriptIsReadAsWritten()
    {
        Scenario scenario = Footage.Script();
        Assert.Equal(10, scenario.FramesPerSecond);
        Assert.Equal(new Scenario.Stretch("A", 11, 47), scenario.Calibration[1]);
        Assert.Equal(new Scenario.Stretch("B", 61, 73), scenario.Calibration[2]);
        Assert.Equal(12, scenario.Steps.Count);
        Assert.Equal(Scenario.Expectation.OnScreen(1), scenario.Steps[0].Expect);
        Assert.Equal(Scenario.Expectation.Stay, scenario.Steps[3].Expect);
        Assert.Equal(Scenario.Expectation.Any, scenario.Steps[8].Expect);
        Assert.Equal(new Scenario.Stretch("B", 59, 73, 10), scenario.Steps[1].Stretch);
        // Every frame the script names travels with the tests.
        var stretches = scenario.Steps.Select(step => step.Stretch).Concat(scenario.Calibration.Values);
        foreach (Scenario.Stretch stretch in stretches)
        {
            foreach (string path in Scenario.FramePaths(stretch, Footage.Folder))
            {
                Assert.True(File.Exists(path), path);
            }
        }
    }

    [Fact]
    public void RepeatLastGoesRoundTheLastSixFrames()
    {
        Assert.Equal([3, 4, 5, 6], Scenario.FrameNumbers(new Scenario.Stretch("A", 3, 6)));
        Assert.Equal(
            Enumerable.Range(17, 17).Concat([28, 29, 30, 31, 32, 33, 28, 29, 30, 31]),
            Scenario.FrameNumbers(new Scenario.Stretch("B", 17, 33, 10)));
        // A range shorter than six frames is gone round as a whole.
        Assert.Equal([66, 67, 66, 67, 66], Scenario.FrameNumbers(new Scenario.Stretch("C", 66, 67, 3)));
        Assert.Equal(Path.Combine("clips", "A", "f007.jpg"), Scenario.FramePath("clips", "A", 7));
    }

    [Fact]
    public void SharesCoverEverythingOnce()
    {
        Assert.Equal(
            new[] { new[] { 0, 1, 2, 3 }, [4, 5, 6, 7], [8, 9, 10, 11], [12, 13, 14, 15], [16, 17, 18, 19] },
            Scenario.Shares(20, 5).Select(share => share.ToArray()).ToArray());
        var uneven = Scenario.Shares(41, 5);
        Assert.Equal([8, 8, 8, 8, 9], uneven.Select(share => share.Count));
        Assert.Equal(Enumerable.Range(0, 41), uneven.SelectMany(share => share));
        Assert.Equal([0, 1, 2], Scenario.Shares(3, 5).SelectMany(share => share));
    }

    [Fact]
    public void Judging()
    {
        // A numbered screen: the cursor ends there and never jumped anywhere else.
        Assert.True(Scenario.Passes(Scenario.Expectation.OnScreen(1), [1], 1));
        Assert.True(Scenario.Passes(Scenario.Expectation.OnScreen(1), [], 1), "already there counts");
        Assert.False(Scenario.Passes(Scenario.Expectation.OnScreen(1), [2, 1], 1), "a detour does not");
        Assert.False(Scenario.Passes(Scenario.Expectation.OnScreen(2), [], 1));
        Assert.False(Scenario.Passes(Scenario.Expectation.OnScreen(2), [2], null));
        // Stay: no jump at all.
        Assert.True(Scenario.Passes(Scenario.Expectation.Stay, [], 2));
        Assert.False(Scenario.Passes(Scenario.Expectation.Stay, [2], 2));
        // Any: reported, never judged.
        Assert.True(Scenario.Passes(Scenario.Expectation.Any, [1, 2, 1], null));
        Assert.False(Scenario.Expectation.Any.IsJudged);
        Assert.Equal(
            "SCENARIO turn: expect=2 jumps=[2@0.5s] end=2 PASS",
            Scenario.Line("turn", Scenario.Expectation.OnScreen(2), [new Scenario.Jump(0.52, 2)], 2, true));
    }

    [Fact]
    public void AScriptWithMistakesIsRefused()
    {
        Assert.Throws<Scenario.LoadException>(() => Scenario.Parse("[]"));
        Assert.Throws<Scenario.LoadException>(() => Scenario.Parse("{\"steps\": []}"));
        Assert.Throws<Scenario.LoadException>(() => Scenario.Parse(
            "{\"steps\": [{\"name\": \"x\", \"clip\": \"A\", \"from\": 9, \"to\": 3, \"expect\": 1}]}"));
        Assert.Throws<Scenario.LoadException>(() => Scenario.Parse(
            "{\"steps\": [{\"name\": \"x\", \"clip\": \"A\", \"from\": 1, \"to\": 3, \"expect\": \"jump\"}]}"));
        Assert.Throws<Scenario.LoadException>(() => Scenario.Load(Path.Combine(Footage.Folder, "no-such-file.json")));
    }

    [Fact]
    public void ASplitLayoutIsTwoHalvesSideBySide()
    {
        ScreenLayout layout = TestLayout.Halves(new ScreenRect(0, 0, 1025, 768));
        Assert.Equal(2, layout.Screens.Count);
        ScreenInfo left = layout.Screens[0];
        ScreenInfo right = layout.Screens[1];
        Assert.Equal("test-left", left.Id);
        Assert.Equal("Left half", left.Name);
        Assert.Equal("test-right", right.Id);
        Assert.Equal("Right half", right.Name);
        Assert.Equal(new ScreenRect(0, 0, 512, 768), left.Frame);
        Assert.Equal(new ScreenRect(512, 0, 513, 768), right.Frame);
        // Every point of the display is on exactly one half.
        Assert.Equal("test-left", layout.ScreenContaining(new ScreenPoint(511, 10))?.Id);
        Assert.Equal("test-right", layout.ScreenContaining(new ScreenPoint(512, 10))?.Id);
        // The scenario's screen 1 is the left half, screen 2 the right half.
        Assert.Equal(["test-left", "test-right"], Scenario.ScreenIDs(layout));
        Assert.Equal(2, Scenario.ScreenNumber("test-right", layout));
        Assert.Null(Scenario.ScreenNumber("elsewhere", layout));
        Assert.True(TestLayout.IsTestScreen(left.Id));
        Assert.False(TestLayout.IsTestScreen(@"\\.\DISPLAY1@0,0,1920x1080"));
    }
}
