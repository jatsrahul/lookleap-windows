using System.Globalization;
using LookLeap.App;
using LookLeap.Core;
using LookLeap.Vision;
using Xunit.Abstractions;

namespace LookLeap.ScenarioTests;

/// <summary>
/// The eye part of the end-to-end run without any window: the same footage
/// and stand-ins, the real face analysis and the real assistant, with a
/// made-up cursor and hands that do nothing.
/// </summary>
public sealed class EyeJourneyTests(ITestOutputHelper output)
{
    private static readonly ScreenLayout Layout = TestLayout.Halves(new ScreenRect(0, 0, 1920, 1080));

    private void Say(string line)
    {
        output.WriteLine(line);
        Console.WriteLine(line);
    }

    [Fact]
    public void TheEyeFeaturesWorkOnTheFootage()
    {
        Scenario scenario = Footage.Script();
        BlinkFootage blink = BlinkFootage.Load(Path.Combine(AppContext.BaseDirectory, "Fixtures", "blink"))!;
        Assert.NotNull(blink);
        using var analyzer = new FaceAnalyzer();
        // Frame after frame through one analyzer, as the app does it.
        FaceSample? Measure(string path, double time)
        {
            Picture picture = Picture.Read(path);
            var found = analyzer.Analyze(picture.Bgra, picture.Width, picture.Height, picture.Stride);
            return found is { } m ? new FaceSample(time, m.Features, m.Quality, m.FaceCount, m.EyeOpenness) : null;
        }

        // Nine dots per screen, each shown a dozen frames, as in the app.
        var points = CalibrationPlan.Points(Layout, CalibrationDetail.Precise);
        var recorder = new CalibrationRecorder(points);
        var screens = Scenario.ScreenIDs(Layout);
        var positions = new int[screens.Count + 1];
        for (var index = 0; index < points.Count; index++)
        {
            var number = Scenario.ScreenNumber(points[index].ScreenID, Layout)!.Value;
            var own = Scenario.FramePaths(scenario.Calibration[number], Footage.Folder);
            var standIn = EyeFootage.StandIn(points[index], number, Footage.Folder, blink);
            var frames = standIn ?? own;
            for (var i = 0; i < 13; i++)
            {
                var frame = frames[standIn is null ? positions[number]++ % frames.Count : i % frames.Count];
                if (Measure(frame, i * 0.1) is { } sample) recorder.Add(sample, index);
            }
        }
        var trained = GazeModel.Train(recorder);
        Assert.True(trained.IsSuccess, trained.Error?.Description);
        var profile = new CalibrationProfile(
            Layout.Signature, "footage", DateTimeOffset.UnixEpoch, trained.Model!, trained.Quality!);
        Assert.True(profile.IsPrecise);

        var settings = new LookLeapSettings
        {
            JumpTarget = JumpTarget.Gaze, WarpOnTouch = true, FollowInside = true, BlinkScroll = true,
            SendWindowHotkey = true, FocusWindowAfterJump = true,
        };
        var assistant = new LookLeapAssistant(settings, profile);
        var cursor = Layout.ScreenWithID(screens[1])!.Frame.Center;
        var clock = 0.0;
        var accumulator = new ScrollAccumulator();
        var lines = 0;
        AssistOutput Step(string path, double seconds)
        {
            clock += seconds;
            var result = assistant.Step(Measure(path, clock), clock, new EngineContext(Layout, cursor));
            if (result.Engine.Jump is { } jump) cursor = jump.Point;
            else if (result.Warp is { } warp) cursor = warp;
            if (result.Scrolling) lines += accumulator.Add(result.ScrollLines);
            return result;
        }

        // The first two steps of the scenario, landing where the look falls.
        foreach (var step in scenario.Steps.Take(2))
        {
            var jumps = new List<int>();
            foreach (var path in Scenario.FramePaths(step.Stretch, Footage.Folder))
            {
                if (Step(path, 0.1).Engine.Jump is { } jump) jumps.Add(Scenario.ScreenNumber(jump.ScreenID, Layout)!.Value);
            }
            var end = Scenario.ScreenNumber(Layout.ScreenContaining(cursor)?.Id, Layout);
            Say($"EYES {step.Name}: jumps=[{string.Join(", ", jumps)}] end={end}");
            Assert.True(Scenario.Passes(step.Expect, jumps, end));
        }
        Assert.True(assistant.AssistStats.GazeLandings > 0, "no jump landed by the look");

        // The blink clip, each picture three times over: a deliberate double blink.
        var started = 0;
        var clip = blink.Clips["plain"];
        for (var number = clip.From; number <= clip.To; number++)
        {
            for (var hold = 0; hold < BlinkFootage.DeliberateHold; hold++)
            {
                if (Step(blink.FramePath(clip.Name, number), 1 / blink.FramesPerSecond).Scrolling && started == 0) started = number;
            }
        }
        Say($"EYES double blink: scroll mode started at frame {started}, {assistant.AssistStats.ScrollSessions} sessions");
        Assert.True(started > 0, "the double blink did not start scroll mode");

        // Scroll mode by the shortcut: look ahead, then down.
        var ahead = Scenario.FramePaths(EyeFootage.LookAhead with { RepeatLast = 10 }, Footage.Folder);
        var down = Scenario.FramePaths(EyeFootage.LookDown with { RepeatLast = 18 }, Footage.Folder);
        var scrolling = false;
        foreach (var path in ahead) scrolling = Step(path, 0.1).Scrolling;
        if (scrolling)
        {
            assistant.ToggleScroll();
            Assert.False(Step(ahead[^1], 0.1).Scrolling);
        }
        assistant.ToggleScroll();
        foreach (var path in ahead) scrolling = Step(path, 0.1).Scrolling;
        Assert.True(scrolling, "the shortcut did not start scroll mode");
        lines = 0;
        accumulator.Reset();
        foreach (var path in down) scrolling = Step(path, 0.1).Scrolling;
        Say(string.Create(CultureInfo.InvariantCulture, $"EYES looking down: {lines} lines, still scrolling={scrolling}"));
        Assert.True(lines > 0, "looking down did not scroll down");
    }
}
