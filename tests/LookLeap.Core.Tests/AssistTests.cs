using System.Text.Json.Nodes;
using static LookLeap.Core.Tests.AssistDesk;
using Lid = LookLeap.Core.Tests.AssistSimulator.LidBlink;

namespace LookLeap.Core.Tests;

// Tests of the "Assist" features: the small additions to existing types, and
// every rule of LookLeapAssistant. They use two displays side by side that are
// easy to reason about. A port of the Mac app's AssistTests.swift.

internal static class AssistDesk
{
    /// <summary>Two displays side by side, 1000 x 800 points each.</summary>
    public static ScreenLayout AssistScreens() => new(
    [
        new ScreenInfo("A", "Left", new ScreenRect(0, 0, 1000, 800), IsMain: true),
        new ScreenInfo("B", "Right", new ScreenRect(1000, 0, 1000, 800)),
    ]);

    /// <summary>
    /// What the camera measures while the user looks at position (u, v) of a
    /// display of AssistScreens: yaw runs from -1.0 to -0.2 across A and from
    /// 0.2 to 1.0 across B (the gap is the bezel), pitch from 0.3 at the top to
    /// -0.3 at the bottom. One unit of noise is 0.02, so a display is 40 units
    /// wide and 30 units high: large and clear for the camera.
    /// </summary>
    public static double[] AssistSeen(string id, double u, double v) =>
        [(id == "A" ? -1.0 : 0.2) + 0.8 * u, 0.3 - 0.6 * v, 0, 0, 0, 0];

    public static TargetStats Dot(string id, double u, double v, double[] mean) =>
        new(id, u, v, mean, [0.0004, 0.0004, 0, 0, 0, 0], 20);

    /// <summary>A model for AssistScreens from the given dots on each display.</summary>
    public static GazeModel AssistModel(
        IReadOnlyList<(double U, double V)> offsets, Func<string, double, double, double[]>? seen = null)
    {
        seen ??= AssistSeen;
        var targets = new List<TargetStats>();
        foreach (var id in new[] { "A", "B" })
        {
            foreach (var (u, v) in offsets) targets.Add(Dot(id, u, v, seen(id, u, v)));
        }
        return GazeModel.Fit(targets, FeatureSet.Candidates[0])!;
    }

    public static CalibrationProfile AssistProfile(GazeModel model) => new(
        AssistScreens().Signature, "cam", DateTimeOffset.UnixEpoch, model,
        new CalibrationQuality(1, new Dictionary<string, double>(), "head"));

    /// <summary>A calibration with nine dots per display.</summary>
    public static CalibrationProfile PreciseProfile() => AssistProfile(AssistModel(CalibrationPlan.PreciseOffsets));
    /// <summary>A calibration with five dots per display.</summary>
    public static CalibrationProfile StandardProfile() => AssistProfile(AssistModel(CalibrationPlan.StandardOffsets));

    /// <summary>
    /// Checks that a point is where it is expected, give or take a few points:
    /// an estimate that has only just settled may be a point or two off.
    /// </summary>
    public static void AssertNear(ScreenPoint? point, double x, double y, double within = 6)
    {
        Assert.True(point is not null, "no point");
        Assert.True(point!.Value.DistanceTo(new ScreenPoint(x, y)) <= within, $"{point} is not near ({x}, {y})");
    }
}

/// <summary>
/// A person in front of AssistScreens with an assistant watching: where they
/// look, what their eyelids and hands do, and where the cursor is.
/// </summary>
internal sealed class AssistBench
{
    public readonly LookLeapAssistant Assistant;
    public ScreenLayout Layout = AssistScreens();
    public ScreenPoint Cursor = new(500, 400);
    public double T;
    /// <summary>Measurements per second.</summary>
    public double Rate = 20;
    /// <summary>Where the person looks; null while the camera sees no face.</summary>
    public (string Id, double U, double V)? Look = ("A", 0.5, 0.5);
    /// <summary>Added to every measurement: the person sits differently than during calibration.</summary>
    public double[] Posture = new double[GazeFeatures.Count];
    /// <summary>If set, these measurements are used instead of Look.</summary>
    public double[]? Features;
    /// <summary>What the analyzer reports for the eyes; null when it cannot tell.</summary>
    public double? Openness = 0.3;
    public double MouseMovedAt = double.NegativeInfinity;
    public double KeyPressedAt = double.NegativeInfinity;
    public bool ButtonDown;
    public Func<string, double, double, double[]> Seen = AssistSeen;

    public AssistBench(LookLeapSettings? settings = null)
        : this(settings, PreciseProfile())
    {
    }

    public AssistBench(LookLeapSettings? settings, CalibrationProfile? profile)
    {
        Assistant = new LookLeapAssistant(settings ?? new LookLeapSettings(), profile);
    }

    /// <summary>
    /// One measurement. With moving, the hand has moved the mouse since the
    /// previous one; with typing, a key was pressed.
    /// </summary>
    public AssistOutput Step(bool moving = false, bool typing = false)
    {
        T += 1 / Rate;
        if (moving) MouseMovedAt = T - 0.01;
        if (typing) KeyPressedAt = T - 0.01;
        FaceSample? sample = null;
        if (Features is not null)
        {
            sample = new FaceSample(T, Features, eyeOpenness: Openness);
        }
        else if (Look is { } at)
        {
            var values = Seen(at.Id, at.U, at.V);
            for (var i = 0; i < values.Length; i++) values[i] += Posture[i];
            sample = new FaceSample(T, values, eyeOpenness: Openness);
        }
        var activity = new HandActivity(T - MouseMovedAt, T - KeyPressedAt, ButtonDown);
        var output = Assistant.Step(sample, T, new EngineContext(Layout, Cursor, activity));
        if (output.Engine.Jump is { } jump) Cursor = jump.Point;
        if (output.Warp is { } warp) Cursor = warp;
        return output;
    }

    /// <summary>Measurements for some seconds. Returns what the assistant said to each.</summary>
    public List<AssistOutput> Run(double seconds, bool moving = false)
    {
        var outputs = new List<AssistOutput>();
        var end = T + seconds - 1e-9;
        while (T < end) outputs.Add(Step(moving));
        return outputs;
    }

    /// <summary>
    /// One blink: the lids come down in 90 ms, stay down for shut seconds and
    /// come up in 190 ms. Shut eyes read a quarter of open ones.
    /// </summary>
    public List<AssistOutput> Blink(double shut)
    {
        var lid = new Lid(T, 0.09, shut, 0.19, 1);
        var outputs = new List<AssistOutput>();
        while (T < lid.End)
        {
            Openness = 0.3 * (0.25 + 0.75 * (1 - lid.Closure(T + 1 / Rate)));
            outputs.Add(Step());
        }
        Openness = 0.3;
        return outputs;
    }

    /// <summary>Two deliberate blinks, then a moment with open eyes.</summary>
    public List<AssistOutput> DoubleBlink(double shut = 0.3, double pause = 0.2)
    {
        var outputs = Blink(shut);
        outputs.AddRange(Run(pause));
        outputs.AddRange(Blink(shut));
        outputs.AddRange(Run(0.4));
        return outputs;
    }
}

// Additions to existing types

public class AssistAdditionsTests
{
    private static Desk[] Desks => [Desk.TwoSideBySide, Desk.ThreeScreens, Desk.LaptopBelowMonitor, Desk.CameraOffCentre];

    [Fact]
    public void LandingByLookFallsBackToTheLastPosition()
    {
        var layout = AssistScreens();
        var memory = new CursorMemory();
        Assert.Equal(new ScreenPoint(1500, 400), memory.LandingPointOn(layout.Screens[1], JumpTarget.Gaze));
        memory.Note(new ScreenPoint(1700, 100), layout);
        Assert.Equal(
            memory.LandingPointOn(layout.Screens[1], JumpTarget.LastPosition),
            memory.LandingPointOn(layout.Screens[1], JumpTarget.Gaze));
        Assert.Equal(new ScreenPoint(1700, 100), memory.LandingPointOn(layout.Screens[1], JumpTarget.Gaze));
        Assert.Equal([JumpTarget.LastPosition, JumpTarget.Center, JumpTarget.Gaze], Enum.GetValues<JumpTarget>());
    }

    [Fact]
    public void EyeOpennessIsOptionalAndNotAFeature()
    {
        var plain = new FaceSample(1, [0, 0, 0, 0, 0, 0]);
        Assert.Null(plain.EyeOpenness);
        var withEyes = new FaceSample(1, [0, 0, 0, 0, 0, 0], eyeOpenness: 0.31);
        Assert.Equal(0.31, withEyes.EyeOpenness);
        Assert.NotEqual(plain, withEyes);
        Assert.Equal(GazeFeatures.Count, withEyes.Features.Count);
        Assert.Equal(6, GazeFeatures.Count);
        // A reading that is not a number does not spoil the six features.
        Assert.True(new FaceSample(1, [0, 0, 0, 0, 0, 0], eyeOpenness: double.NaN).IsFinite);
    }

    [Fact]
    public void NewSwitchesAreOffByDefault()
    {
        var s = new LookLeapSettings();
        Assert.False(s.WarpOnTouch);
        Assert.False(s.BlinkScroll);
        Assert.False(s.SendWindowHotkey);
        Assert.Equal(JumpTarget.LastPosition, s.JumpTarget);
        Assert.False(s.NeedsPreciseCalibration);
    }

    [Fact]
    public void SettingsSavedBeforeTheSwitchesExistedStillLoad()
    {
        // Exactly what the previous version wrote.
        var old = """
            {"checkForUpdates":true,"enabled":true,"focusWindowAfterJump":false,"hotkeyEnabled":true,
            "ignoreLookingAway":true,"jumpTarget":"center","learnFromMouse":true,"mouseGrace":1,
            "pauseOnBattery":false,"responsiveness":"balanced","sensitivity":"careful","showJumpHighlight":true}
            """;
        var s = LookLeapJson.DecodeSettings(old);
        Assert.Equal(JumpTarget.Center, s.JumpTarget);
        Assert.Equal(Responsiveness.Balanced, s.Responsiveness);
        Assert.Equal(Sensitivity.Careful, s.Sensitivity);
        Assert.False(s.WarpOnTouch);
        Assert.False(s.BlinkScroll);
        Assert.False(s.SendWindowHotkey);
        Assert.Equal(
            new LookLeapSettings
            {
                JumpTarget = JumpTarget.Center, Responsiveness = Responsiveness.Balanced,
                Sensitivity = Sensitivity.Careful,
            },
            s);
    }

    [Fact]
    public void NewSettingsSurviveJSON()
    {
        var s = new LookLeapSettings
        {
            JumpTarget = JumpTarget.Gaze, WarpOnTouch = true, FollowInside = true, BlinkScroll = true,
            SendWindowHotkey = true,
        };
        var text = LookLeapJson.Encode(s);
        Assert.Contains("\"jumpTarget\": \"gaze\"", text);
        Assert.Contains("\"warpOnTouch\": true", text);
        Assert.Contains("\"followInside\": true", text);
        Assert.Contains("\"blinkScroll\": true", text);
        Assert.Contains("\"sendWindowHotkey\": true", text);
        Assert.Equal(s, LookLeapJson.DecodeSettings(text));
        // A value of the wrong kind falls back to "off", like every other setting.
        var read = LookLeapJson.DecodeSettings("""{"warpOnTouch": "yes", "blinkScroll": "on", "jumpTarget": "gaze"}""");
        Assert.False(read.WarpOnTouch);
        Assert.False(read.BlinkScroll);
        Assert.Equal(JumpTarget.Gaze, read.JumpTarget);
    }

    [Fact]
    public void WhichSwitchesNeedTheFinerCalibration()
    {
        Assert.True(new LookLeapSettings { JumpTarget = JumpTarget.Gaze }.NeedsPreciseCalibration);
        Assert.True(new LookLeapSettings { WarpOnTouch = true }.NeedsPreciseCalibration);
        Assert.True(new LookLeapSettings { BlinkScroll = true }.NeedsPreciseCalibration);
        Assert.True(new LookLeapSettings { FollowInside = true }.NeedsPreciseCalibration);
        // Sending a window only needs to know which display is faced.
        var s = new LookLeapSettings { SendWindowHotkey = true };
        Assert.False(s.NeedsPreciseCalibration);
        Assert.False((s with { JumpTarget = JumpTarget.Center }).NeedsPreciseCalibration);
    }

    [Fact]
    public void ThePrecisePlanIsAThreeByThreeGridWithTheCentreFirst()
    {
        var offsets = CalibrationPlan.PreciseOffsets;
        Assert.Equal(9, offsets.Count);
        Assert.Equal((0.5, 0.5), offsets[0]);
        var wanted = new HashSet<(double, double)>();
        foreach (var u in new[] { 0.15, 0.5, 0.85 })
        {
            foreach (var v in new[] { 0.2, 0.5, 0.8 }) wanted.Add((u, v));
        }
        Assert.True(wanted.SetEquals(offsets));
        // The five standard dots come first, in their usual order.
        Assert.Equal(CalibrationPlan.StandardOffsets, offsets.Take(5));
    }

    [Fact]
    public void PointsForEachLevelOfDetail()
    {
        var layout = AssistScreens();
        Assert.Equal(CalibrationPlan.PointsFor(layout), CalibrationPlan.Points(layout, CalibrationDetail.Standard));
        Assert.Equal(
            CalibrationPlan.PointsFor(layout, quick: true), CalibrationPlan.Points(layout, CalibrationDetail.Quick));
        var precise = CalibrationPlan.Points(layout, CalibrationDetail.Precise);
        Assert.Equal(18, precise.Count);
        Assert.Equal(Enumerable.Repeat("A", 9), precise.Take(9).Select(p => p.ScreenID));
        Assert.Equal(Enumerable.Repeat("B", 9), precise.Skip(9).Select(p => p.ScreenID));
        Assert.Equal(18, precise.Distinct().Count());  // no dot is asked for twice
        // Left to right, whatever order the system lists the displays in.
        var reversed = new ScreenLayout(layout.Screens.Reverse());
        Assert.Equal(precise, CalibrationPlan.Points(reversed, CalibrationDetail.Precise));
    }

    [Fact]
    public void AProfileIsPreciseWithNineCalibrationDotsOnEveryDisplay()
    {
        Assert.True(PreciseProfile().IsPrecise);
        Assert.False(StandardProfile().IsPrecise);

        // Learned dots do not count: five shown plus four learned is not nine shown.
        var model = AssistModel(CalibrationPlan.StandardOffsets);
        foreach (var (u, v) in new[] { (0.5, 0.2), (0.85, 0.5), (0.5, 0.8), (0.15, 0.5) })
        {
            foreach (var id in new[] { "A", "B" }) model = model.AddingLearnedDot(AssistSeen(id, u, v), id, u, v)!;
        }
        Assert.Equal(18, model.Targets.Count);
        Assert.False(AssistProfile(model).IsPrecise);

        // Nine on one display and five on the other is not precise either.
        var mixed = CalibrationPlan.PreciseOffsets.Select(o => Dot("A", o.U, o.V, AssistSeen("A", o.U, o.V)))
            .Concat(CalibrationPlan.StandardOffsets.Select(o => Dot("B", o.U, o.V, AssistSeen("B", o.U, o.V))))
            .ToArray();
        Assert.False(AssistProfile(GazeModel.Fit(mixed, FeatureSet.Candidates[0])!).IsPrecise);

        // Learned dots on top of nine shown ones change nothing.
        var more = PreciseProfile().Model.AddingLearnedDot(AssistSeen("A", 0.3, 0.3), "A", 0.3, 0.3)!;
        Assert.True(AssistProfile(more).IsPrecise);
    }

    [Fact]
    public void AStateFileFromBeforeStillLoads()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"lookleap-assist-{Guid.NewGuid()}");
        var path = Path.Combine(folder, "state.json");
        try
        {
            var state = new StoredState();
            state.Save(StandardProfile());
            new StateFile(path).Save(state);
            // Take the new keys out again: this is the file the previous version wrote.
            var json = JsonNode.Parse(File.ReadAllText(path))!;
            foreach (var key in new[] { "warpOnTouch", "followInside", "blinkScroll", "sendWindowHotkey" })
            {
                Assert.True(json["settings"]!.AsObject().Remove(key), $"{key} is written to the file");
            }
            File.WriteAllText(path, json.ToJsonString());
            var loaded = new StateFile(path).Load();
            Assert.Equal(state, loaded);
            Assert.Single(loaded.Profiles);
            Assert.False(loaded.Profiles.Values.First().IsPrecise);
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void AFiveDotCalibrationIsExactlyWhatItWas()
    {
        // The same frames, asked for through the old door and the new one,
        // give the same recording and so the same model.
        foreach (var desk in Desks)
        {
            var old = DeskSimulator.Record(desk, new SeededRNG(2026));
            var made = AssistSimulator.Record(desk, new SeededRNG(2026), CalibrationDetail.Standard);
            Assert.Equal(old.Points, made.Points);
            Assert.Equal(old.Samples.SelectMany(s => s).SelectMany(s => s), made.Samples.SelectMany(s => s).SelectMany(s => s));
            Assert.Equal(old.Samples.Select(s => s.Count), made.Samples.Select(s => s.Count));
            var first = GazeModel.Train(old);
            var second = GazeModel.Train(made);
            Assert.True(first.IsSuccess && second.IsSuccess, $"calibration failed for {desk.Name}");
            Assert.Equal(first.Model, second.Model);
            Assert.Equal(first.Quality, second.Quality);
            Assert.Equal(5 * desk.Screens.Count, first.Model!.Targets.Count);
        }
    }

    [Fact]
    public void ANineDotCalibrationTrainsWithTheExistingTrainer()
    {
        foreach (var desk in Desks)
        {
            var recorder = AssistSimulator.Record(desk, new SeededRNG(2026), CalibrationDetail.Precise);
            Assert.True(recorder.IsComplete);
            var fit = GazeModel.Train(recorder);
            Assert.True(fit.IsSuccess, $"nine dots did not train for {desk.Name}");
            Assert.Equal(9 * desk.Screens.Count, fit.Model!.Targets.Count);
            Assert.All(fit.Model.Regions, region => Assert.True(region.IsPatch));
            Assert.True(fit.Quality!.Accuracy >= 0.97, desk.Name);
            var profile = new CalibrationProfile(
                desk.Layout.Signature, "sim", DateTimeOffset.UnixEpoch, fit.Model, fit.Quality);
            Assert.True(profile.IsPrecise);

            // The patch through nine dots puts each dot where it was shown.
            foreach (var target in fit.Model.Targets)
            {
                var region = fit.Model.Regions.First(r => r.ScreenID == target.ScreenID);
                var place = fit.Model.Distance(target.Mean, region);
                Assert.Equal(target.U, place.U, 0.08);
                Assert.Equal(target.V, place.V, 0.12);
            }

            // And the same feature set is chosen as with five dots.
            var five = DeskSimulator.Calibrate(desk, new SeededRNG(2026));
            Assert.True(five.IsSuccess, $"five dots did not train for {desk.Name}");
            Assert.Equal(five.Quality!.FeatureSet, fit.Quality.FeatureSet);
        }
    }

    [Fact]
    public void AssistStatsStartAtZeroAndSurviveJSON()
    {
        var stats = new AssistStats();
        Assert.Equal(0, stats.GazeLandings);
        Assert.Equal(0, stats.Warps);
        Assert.Equal(0, stats.ScrollSessions);
        stats = new AssistStats(GazeLandings: 3, Warps: 2, ScrollSessions: 1);
        Assert.Equal(stats, LookLeapJson.DecodeAssistStats(LookLeapJson.Encode(stats)));
    }
}

// The look

public class AssistGazeTests
{
    [Fact]
    public void TheEstimateIsWhereTheUserLooks()
    {
        var bench = new AssistBench { Look = ("A", 0.7, 0.3) };
        var outputs = bench.Run(1.0);
        var gaze = outputs[^1].Gaze!;
        Assert.Equal("A", gaze.ScreenID);
        Assert.Equal(0.7, gaze.U, 1e-6);
        Assert.Equal(0.3, gaze.V, 1e-6);
        Assert.Equal(new ScreenPoint(700, 240), gaze.Point);
        Assert.True(gaze.Steady);
        Assert.Equal("A", outputs[^1].FacingScreenID);
        // The first measurements of a look are not yet steady.
        Assert.Equal(false, outputs[0].Gaze?.Steady);
        Assert.Equal(false, outputs[5].Gaze?.Steady);  // 0.3 s is too short
        Assert.Equal(true, outputs[9].Gaze?.Steady);  // half a second is enough
    }

    [Fact]
    public void TheEstimateStaysAFewPointsInsideTheDisplay()
    {
        var bench = new AssistBench { Look = ("B", 1.0, 1.0) };
        var gaze = bench.Run(1.0)[^1].Gaze!;
        Assert.Equal(new ScreenPoint(1993, 793), gaze.Point);
        Assert.Equal(1, gaze.U, 1e-9);
        Assert.Equal(1, gaze.V, 1e-9);
        // A little past the corner still counts as on the display, and is
        // placed at the corner.
        bench.Features = [1.04, -0.33, 0, 0, 0, 0];
        Assert.Equal(new ScreenPoint(1993, 793), bench.Run(1.0)[^1].Gaze?.Point);
        bench.Features = null;
        bench.Look = ("A", 0, 0);
        bench.Run(0.3);  // the cursor follows to A
        gaze = bench.Run(1.0)[^1].Gaze!;
        Assert.Equal(new ScreenPoint(6, 6), gaze.Point);
        Assert.Equal("A", gaze.ScreenID);
    }

    [Fact]
    public void NoEstimateWithoutAFinerCalibration()
    {
        var bench = new AssistBench(null, StandardProfile()) { Look = ("A", 0.7, 0.3) };
        var output = bench.Run(1.0)[^1];
        Assert.Null(output.Gaze);  // five dots are not trusted for a place on the display
        Assert.Equal("A", output.FacingScreenID);  // but they do say which display is faced
        Assert.Equal(TrackingStatus.Tracking, output.Engine.Status);

        var none = new AssistBench(null, null);
        var asked = none.Run(0.5)[^1];
        Assert.Null(asked.Gaze);
        Assert.Null(asked.FacingScreenID);
        Assert.Equal(TrackingStatus.NeedsCalibration, asked.Engine.Status);
    }

    [Fact]
    public void NoEstimateForAnotherArrangementOfDisplays()
    {
        var bench = new AssistBench();
        bench.Layout = bench.Layout.With(1, s => s with { Frame = s.Frame with { Y = 300 } });
        var output = bench.Run(0.5)[^1];
        Assert.Equal(TrackingStatus.NeedsCalibration, output.Engine.Status);
        Assert.Null(output.Gaze);
    }

    [Fact]
    public void NoEstimateAtTheBorderBetweenTwoDisplays()
    {
        var bench = new AssistBench();
        bench.Run(1.0);
        // The bezel: as near to A as to B.
        bench.Features = [0, 0, 0, 0, 0, 0];
        var outputs = bench.Run(1.0);
        Assert.NotNull(outputs[0].Gaze);  // the last estimate is kept for a moment, as for a blink
        Assert.Null(outputs[^1].Gaze);
        Assert.Null(outputs[^1].FacingScreenID);
    }

    [Fact]
    public void NoEstimateWhileLookingAway()
    {
        var bench = new AssistBench();
        bench.Run(1.0);
        // A phone on the desk.
        bench.Features = [-0.6, -1.2, 0, 0, 0, 0];
        var first = bench.Step();
        Assert.Equal(TrackingStatus.LookingAway, first.Engine.Status);
        Assert.Null(first.Gaze);  // nothing is kept once the user has turned away
        Assert.Null(first.FacingScreenID);
    }

    [Fact]
    public void ABlinkOrALostFrameKeepsTheEstimateForAMoment()
    {
        var bench = new AssistBench { Look = ("A", 0.7, 0.3) };
        bench.Run(1.0);
        bench.Look = null;
        var gap = bench.Run(0.2);
        Assert.Equal(new ScreenPoint(700, 240), gap[^1].Gaze?.Point);
        Assert.Equal("A", gap[^1].FacingScreenID);
        var longer = bench.Run(0.3);
        Assert.Null(longer[^1].Gaze);
        Assert.Null(longer[^1].FacingScreenID);
    }

    [Fact]
    public void OneStrayFrameDoesNotMoveASteadyLook()
    {
        var bench = new AssistBench { Look = ("A", 0.3, 0.3) };
        bench.Run(1.0);
        bench.Look = ("A", 0.8, 0.8);
        Assert.Equal(false, bench.Step().Gaze?.Steady);  // an unexplained frame is not acted on
        bench.Look = ("A", 0.3, 0.3);
        var back = bench.Run(0.3)[^1].Gaze!;
        Assert.True(back.Steady);  // the stretch was not broken
        Assert.Equal(0.3, back.U, 0.05);
    }

    [Fact]
    public void ALookThatMovesStartsANewStretch()
    {
        var bench = new AssistBench { Look = ("A", 0.3, 0.3) };
        bench.Run(1.0);
        bench.Look = ("A", 0.8, 0.8);
        var outputs = bench.Run(1.0);
        Assert.Equal(false, outputs[1].Gaze?.Steady);
        var last = outputs[^1].Gaze!;
        Assert.True(last.Steady);
        Assert.Equal(0.8, last.U, 0.01);
        Assert.Equal(0.8, last.V, 0.01);
    }

    [Fact]
    public void TheLearnedShiftIsTakenOffBeforeTheLookIsPlaced()
    {
        // The user sits 0.08 of yaw further round than during calibration and
        // the engine has learned it.
        var profile = PreciseProfile() with { LearnedShift = [0.08, 0, 0, 0, 0, 0] };
        var bench = new AssistBench(null, profile)
        {
            Posture = [0.08, 0, 0, 0, 0, 0], Look = ("A", 0.4, 0.6),
        };
        var gaze = bench.Run(1.0)[^1].Gaze!;
        Assert.Equal(0.4, gaze.U, 1e-6);
        Assert.Equal(new ScreenPoint(400, 480), gaze.Point);

        // With learning switched off the engine ignores the shift, and so
        // does the estimate: the place is then off by a tenth of the width.
        bench = new AssistBench(new LookLeapSettings { LearnFromMouse = false }, profile)
        {
            Posture = [0.08, 0, 0, 0, 0, 0], Look = ("A", 0.4, 0.6),
        };
        Assert.Equal(0.5, bench.Run(1.0)[^1].Gaze!.U, 1e-6);
    }

    [Fact]
    public void FreeHeightGoesBeyondTheEdges()
    {
        var model = PreciseProfile().Model;
        var region = model.Regions[0];
        Assert.Equal(0.25, model.FreeHeight(AssistSeen("A", 0.5, 0.25), region)!.Value, 1e-9);
        Assert.Equal(1.2, model.FreeHeight(AssistSeen("A", 0.5, 1.2), region)!.Value, 1e-9);
        Assert.Equal(-0.1, model.FreeHeight(AssistSeen("A", 0.5, -0.1), region)!.Value, 1e-9);
        Assert.Equal(1, model.Distance(AssistSeen("A", 0.5, 1.2), region).V);  // the model itself stops at the edge
        // Half of a display that is 40 noise units wide.
        Assert.Equal(20, model.NoiseUnits((0.2, 0.5), (0.7, 0.5), region)!.Value, 1e-9);
    }
}

// Switches off

public class AssistOffTests
{
    private static Desk[] Desks => [Desk.TwoSideBySide, Desk.ThreeScreens, Desk.LaptopBelowMonitor, Desk.CameraOffCentre];

    /// <summary>
    /// Runs a simulated session through the engine and writes down every step,
    /// then feeds the very same steps to an engine and to an assistant made
    /// with the same profile and compares what the two say, step for step.
    /// </summary>
    private static void Compare(
        Desk desk, double minutes = 6, double? handAfter = null, LookLeapSettings? settings = null,
        bool precise = false, int minimumJumps = 10)
    {
        settings ??= new LookLeapSettings();
        CalibrationRecorder? recorder = null;
        var steps = new List<(FaceSample? Sample, double Now, EngineContext Context, EngineOutput Output)>();
        var observer = new SimObserver
        {
            Calibrated = r => recorder = r,
            Stepped = (sample, now, context, output, _) => steps.Add((sample, now, context, output)),
        };
        DeskSimulator.Run(desk, minutes, 2026, settings, handAfter, observer);
        Assert.True(steps.Count > 1000);

        CalibrationProfile? made = null;
        if (precise)
        {
            made = AssistSimulator.Profile(desk, new SeededRNG(77), CalibrationDetail.Precise);
        }
        else if (recorder is not null && GazeModel.Train(recorder) is { IsSuccess: true } fit)
        {
            made = new CalibrationProfile(
                desk.Layout.Signature, "sim", DateTimeOffset.UnixEpoch, fit.Model, fit.Quality);
        }
        Assert.NotNull(made);
        Assert.Equal(precise, made!.IsPrecise);

        var engine = new LookLeapEngine(settings, made);
        var assistant = new LookLeapAssistant(settings, made);
        var jumps = 0;
        var withGaze = 0;
        for (var index = 0; index < steps.Count; index++)
        {
            var step = steps[index];
            var plain = engine.Step(step.Sample, step.Now, step.Context);
            var assisted = assistant.Step(step.Sample, step.Now, step.Context);
            var where = $"{desk.Name}: step {index} at {step.Now} s";
            if (!precise) Assert.True(plain == step.Output, $"{where}: the engine does not repeat its own session");
            Assert.True(
                assisted.Engine == plain && assisted.Warp is null && assisted.ScrollLines == 0 && !assisted.Scrolling
                && assisted.NextInterval == plain.NextInterval && assisted.AllowStillFrameReuse
                && assistant.Stats == engine.Stats && assistant.Engine.Profile == engine.Profile,
                $"{where}: differs from the engine's");
            if (plain.Jump is not null) jumps += 1;
            if (assisted.Gaze is not null) withGaze += 1;
        }
        Assert.True(jumps >= minimumJumps, "the session should contain jumps");
        Assert.Equal(new AssistStats(), assistant.AssistStats);
        // The estimate is there for the preview with a finer calibration, and only then.
        if (precise) Assert.True(withGaze > steps.Count / 3);
        else Assert.Equal(0, withGaze);
    }

    [Fact]
    public void SwitchesOffTheEngineAnswersStepForStep()
    {
        foreach (var desk in Desks) Compare(desk);
    }

    [Fact]
    public void SwitchesOffAlsoWithAFinerCalibration()
    {
        foreach (var desk in Desks) Compare(desk, precise: true);
    }

    [Fact]
    public void SwitchesOffWhileTheEngineLearnsFromTheMouse()
    {
        // Frames without a face, a posture that changes, a hand that carries
        // the cursor across when it has not come: everything the engine does.
        var changed = Desk.TwoSideBySide with { Name = "changed_posture", Dropout = 0.1, PostureShift = (20, 9) };
        Compare(changed, minutes: 15, handAfter: 1.5, minimumJumps: 3);
        Compare(changed, minutes: 15, handAfter: 1.5, precise: true, minimumJumps: 3);
    }

    [Fact]
    public void SwitchesOffWithOtherSettings()
    {
        var settings = new LookLeapSettings
        {
            Responsiveness = Responsiveness.Relaxed, Sensitivity = Sensitivity.Careful,
            JumpTarget = JumpTarget.Center, LearnFromMouse = false,
            // The one new switch that the assistant does not act on itself.
            SendWindowHotkey = true,
        };
        Compare(Desk.ThreeScreens, settings: settings);
        Compare(Desk.ThreeScreens, settings: settings, precise: true);
    }

    [Fact]
    public void ResetAndLowPowerPassThrough()
    {
        var bench = new AssistBench();
        Assert.False(bench.Assistant.LowPower);
        bench.Assistant.LowPower = true;
        Assert.True(bench.Assistant.Engine.LowPower);
        Assert.Equal(bench.Assistant.Engine.IdleInterval, bench.Step().NextInterval);
        bench.Assistant.LowPower = false;

        bench.Look = ("B", 0.5, 0.5);
        bench.Run(1.0);
        Assert.Equal(1, bench.Assistant.Stats.Jumps);
        bench.Assistant.ResetStats();
        Assert.Equal(new JumpStats(), bench.Assistant.Stats);
        Assert.Equal(new AssistStats(), bench.Assistant.AssistStats);

        var settings = new LookLeapSettings { Responsiveness = Responsiveness.Relaxed };
        bench.Assistant.Update(settings);
        Assert.Equal(settings, bench.Assistant.Engine.Settings);
        bench.Assistant.Update((CalibrationProfile?)null);
        Assert.Null(bench.Assistant.Engine.Profile);
        Assert.Equal(TrackingStatus.NeedsCalibration, bench.Step().Engine.Status);
        bench.Assistant.Reset();
        Assert.Equal(TrackingStatus.NeedsCalibration, bench.Step().Engine.Status);
    }
}

// Land where I look

public class AssistLandingTests
{
    private static LookLeapSettings Settings => new() { JumpTarget = JumpTarget.Gaze };

    private static List<(string ScreenID, ScreenPoint Point)> Jumps(IEnumerable<AssistOutput> outputs) =>
        outputs.Where(o => o.Engine.Jump is not null).Select(o => o.Engine.Jump!.Value).ToList();

    [Fact]
    public void TheJumpLandsWhereTheUserLooks()
    {
        var bench = new AssistBench(Settings);
        bench.Run(1.0);
        bench.Look = ("B", 0.8, 0.25);
        var outputs = bench.Run(1.0);
        var jump = Assert.Single(Jumps(outputs));
        Assert.Equal("B", jump.ScreenID);
        Assert.True(jump.Point.DistanceTo(new ScreenPoint(1800, 200)) < 30);
        var step = outputs.First(o => o.Engine.Jump is not null);
        Assert.Equal(jump.Point, step.Gaze?.Point);  // the landing point is the estimate of that step
        Assert.Null(step.Warp);
        Assert.Equal(1, bench.Assistant.AssistStats.GazeLandings);
        Assert.Equal(1, bench.Assistant.Stats.Jumps);

        // Back to A, to another place than the cursor was left at.
        bench.Look = ("A", 0.2, 0.7);
        var back = Assert.Single(Jumps(bench.Run(1.0)));
        Assert.True(back.Point.DistanceTo(new ScreenPoint(200, 560)) < 30);
        Assert.Equal(2, bench.Assistant.AssistStats.GazeLandings);
    }

    [Fact]
    public void OtherLandingChoicesAreTheEngines()
    {
        foreach (var mode in new[] { JumpTarget.LastPosition, JumpTarget.Center })
        {
            var bench = new AssistBench(new LookLeapSettings { JumpTarget = mode });
            bench.Run(1.0);
            bench.Look = ("B", 0.8, 0.25);
            var jump = Assert.Single(Jumps(bench.Run(1.0)));
            Assert.Equal(new ScreenPoint(1500, 400), jump.Point);  // first visit: the centre
            Assert.Equal(0, bench.Assistant.AssistStats.GazeLandings);
        }
    }

    [Fact]
    public void WithoutATrustedEstimateTheEnginesOwnPointStands()
    {
        // Five dots: the cursor lands as for "last spot".
        var bench = new AssistBench(Settings, StandardProfile()) { Cursor = new ScreenPoint(123, 456) };
        bench.Run(1.0);
        bench.Look = ("B", 0.8, 0.25);
        Assert.Equal([new ScreenPoint(1500, 400)], Jumps(bench.Run(1.0)).Select(j => j.Point));  // first visit
        bench.Look = ("A", 0.9, 0.9);
        Assert.Equal([new ScreenPoint(123, 456)], Jumps(bench.Run(1.0)).Select(j => j.Point));  // where it was left
        Assert.Equal(0, bench.Assistant.AssistStats.GazeLandings);
        Assert.Equal(2, bench.Assistant.Stats.Jumps);
    }

    [Fact]
    public void TheEngineRemembersWhereTheCursorReallyLanded()
    {
        var bench = new AssistBench(Settings);
        bench.Run(1.0);
        bench.Look = ("B", 0.8, 0.25);
        var landed = Jumps(bench.Run(1.0))[0].Point;
        Assert.Equal(landed, bench.Cursor);
        // Switch to "last spot": a look away and back returns to that place.
        bench.Assistant.Update(new LookLeapSettings { JumpTarget = JumpTarget.LastPosition });
        bench.Look = ("A", 0.5, 0.5);
        bench.Run(1.5);
        bench.Look = ("B", 0.2, 0.9);
        Assert.Equal([landed], Jumps(bench.Run(1.5)).Select(j => j.Point));
    }
}

// Touch to appear

public class AssistTouchTests
{
    private static LookLeapSettings Settings => new() { WarpOnTouch = true };

    /// <summary>The cursor at (100, 100) on A, the user looking steadily at (0.8, 0.7) of A, hands off the mouse.</summary>
    private static AssistBench Ready(LookLeapSettings? settings = null, CalibrationProfile? profile = null)
    {
        var bench = new AssistBench(settings ?? Settings, profile ?? PreciseProfile())
        {
            Cursor = new ScreenPoint(100, 100), Look = ("A", 0.8, 0.7),
        };
        bench.Run(1.0);
        return bench;
    }

    [Fact]
    public void TheCursorAppearsWhereTheUserLooksWhenTheHandReaches()
    {
        var bench = Ready();
        Assert.All(bench.Run(1.0), o => Assert.Null(o.Warp));  // looking alone moves nothing
        var output = bench.Step(moving: true);
        Assert.Equal(new ScreenPoint(800, 560), output.Warp);
        Assert.Null(output.Engine.Jump);
        Assert.Equal(new ScreenPoint(800, 560), bench.Cursor);
        Assert.Equal(1, bench.Assistant.AssistStats.Warps);
        // The hand carries on from there: nothing more happens.
        Assert.All(bench.Run(1.0, moving: true), o => Assert.Null(o.Warp));
        Assert.Equal(1, bench.Assistant.AssistStats.Warps);
    }

    [Fact]
    public void NothingAppearsWithTheSwitchOff()
    {
        var bench = Ready(new LookLeapSettings());
        Assert.Null(bench.Step(moving: true).Warp);
        Assert.Equal(0, bench.Assistant.AssistStats.Warps);
    }

    [Fact]
    public void NothingAppearsWithoutAFinerCalibration()
    {
        var bench = Ready(profile: StandardProfile());
        Assert.Null(bench.Step(moving: true).Warp);
    }

    [Fact]
    public void NoWarpDuringADrag()
    {
        var bench = Ready();
        bench.ButtonDown = true;
        Assert.Null(bench.Step(moving: true).Warp);
        Assert.All(bench.Run(0.5, moving: true), o => Assert.Null(o.Warp));
        // Nor when the button is pressed in the very step the hand reaches.
        var other = Ready();
        other.Run(0.5);
        other.ButtonDown = true;
        Assert.Null(other.Step(moving: true).Warp);
        Assert.Equal(0, other.Assistant.AssistStats.Warps);
    }

    [Fact]
    public void NoWarpWhenTheMouseDidNotRestFirst()
    {
        // The mouse is in use, pauses for 0.4 s and moves again.
        var bench = new AssistBench(Settings) { Cursor = new ScreenPoint(100, 100), Look = ("A", 0.8, 0.7) };
        var outputs = bench.Run(1.0, moving: true);
        outputs.AddRange(bench.Run(0.4));
        outputs.Add(bench.Step(moving: true));
        outputs.AddRange(bench.Run(0.5, moving: true));
        Assert.All(outputs, o => Assert.Null(o.Warp));

        // After a rest of 0.7 s the same movement brings the cursor over,
        // once the look has moved away from where the hand last worked.
        bench.Look = ("A", 0.2, 0.2);
        bench.Cursor = new ScreenPoint(900, 700);
        bench.Run(0.7);
        AssertNear(bench.Step(moving: true).Warp, 200, 160);
    }

    [Fact]
    public void NoWarpAcrossDisplays()
    {
        // The hand has just used the mouse on A, so the engine holds its jump
        // (the hand always wins). The user looks at B, rests the hand for
        // 0.7 s and moves the mouse again.
        var bench = new AssistBench(Settings);
        bench.Run(1.0);
        bench.Run(0.3, moving: true);
        bench.Look = ("B", 0.8, 0.7);
        var waiting = bench.Run(0.7);
        Assert.Equal(HoldReason.MouseInUse, waiting[^1].Engine.Hold);
        Assert.Equal("B", waiting[^1].Gaze?.ScreenID);
        Assert.Equal(true, waiting[^1].Gaze?.Steady);
        var output = bench.Step(moving: true);
        Assert.Null(output.Warp);  // taking the cursor to another display is the engine's job
        Assert.Null(output.Engine.Jump);
        Assert.All(bench.Run(0.5, moving: true), o => Assert.True(o.Warp is null && o.Engine.Jump is null));
        Assert.Equal("A", bench.Layout.ScreenContaining(bench.Cursor)?.Id);
        // Once the hand lets go, the engine takes the cursor across.
        var later = bench.Run(1.5);
        Assert.Equal(["B"], later.Where(o => o.Engine.Jump is not null).Select(o => o.Engine.Jump!.Value.ScreenID));
        Assert.All(later, o => Assert.Null(o.Warp));
    }

    [Fact]
    public void AJumpAndAWarpNeverComeInTheSameStep()
    {
        // With no grace period for the mouse, the engine jumps even in the
        // step in which the hand reaches for it.
        // The same start every time: a bench that is about to be jumped.
        static AssistBench Make()
        {
            var bench = new AssistBench(Settings with { MouseGrace = 0 })
            {
                Cursor = new ScreenPoint(100, 100), Look = ("A", 0.8, 0.7),
            };
            bench.Run(1.0);
            bench.Look = ("B", 0.8, 0.7);
            return bench;
        }
        // How many steps until the engine jumps?
        var trial = Make();
        var steps = 0;
        while (trial.Step().Engine.Jump is null && steps < 40) steps += 1;
        Assert.True(steps < 40);

        (AssistBench Bench, AssistOutput Jump) Jumped()
        {
            var bench = Make();
            for (var i = 0; i < steps; i++) Assert.Null(bench.Step().Engine.Jump);
            return (bench, bench.Step(moving: true));
        }
        var (first, output) = Jumped();
        Assert.Equal("B", output.Engine.Jump?.ScreenID);
        Assert.Null(output.Warp);

        // And no warp for a second after the jump, even with the look far
        // from where the cursor landed.
        Assert.Equal(new ScreenPoint(1500, 400), first.Cursor);
        var soon = first;
        soon.Run(0.7);
        Assert.Null(soon.Step(moving: true).Warp);  // 0.75 s after the jump
        var later = Jumped().Bench;
        later.Run(1.1);
        AssertNear(later.Step(moving: true).Warp, 1800, 560);  // 1.15 s after the jump
    }

    [Fact]
    public void NoSecondWarpWithinASecond()
    {
        // A bench just after its first warp; the user then looks somewhere else.
        static AssistBench Make()
        {
            var bench = Ready();
            Assert.NotNull(bench.Step(moving: true).Warp);
            bench.Run(0.1, moving: true);
            // The user looks somewhere else, rests the hand and reaches again.
            bench.Look = ("A", 0.2, 0.2);
            return bench;
        }
        var soon = Make();
        soon.Run(0.7);
        Assert.Null(soon.Step(moving: true).Warp);  // 0.85 s after the first
        var later = Make();
        later.Run(1.0);
        AssertNear(later.Step(moving: true).Warp, 200, 160);  // 1.15 s after the first
        Assert.Equal(2, later.Assistant.AssistStats.Warps);
    }

    [Fact]
    public void NoWarpWhenTheLookIsNearTheCursor()
    {
        // 0.2 of the width away: the hand is quicker.
        var bench = new AssistBench(Settings) { Cursor = new ScreenPoint(600, 560), Look = ("A", 0.8, 0.7) };
        bench.Run(1.5);
        Assert.Null(bench.Step(moving: true).Warp);
        // 0.3 of the width away.
        var far = new AssistBench(Settings) { Cursor = new ScreenPoint(500, 560), Look = ("A", 0.8, 0.7) };
        far.Run(1.5);
        Assert.Equal(new ScreenPoint(800, 560), far.Step(moving: true).Warp);
    }

    [Fact]
    public void NoWarpUntilTheLookIsSteady()
    {
        var bench = Ready();
        bench.Look = ("A", 0.3, 0.9);
        bench.Run(0.15);
        var output = bench.Step(moving: true);
        Assert.Equal(false, output.Gaze?.Steady);
        Assert.Null(output.Warp);
    }

    [Fact]
    public void NoWarpWhileTheCameraSeesNoFaceOrTheUserLooksAway()
    {
        var bench = Ready();
        bench.Look = null;
        bench.Run(0.15);
        Assert.Null(bench.Step(moving: true).Warp);  // an estimate kept over a gap is not acted on
        var away = Ready();
        away.Features = [-0.6, -1.2, 0, 0, 0, 0];
        away.Run(0.15);
        Assert.Null(away.Step(moving: true).Warp);
    }

    [Fact]
    public void NoWarpWhenTheUserLookedAtTheCursorAllAlong()
    {
        // The user sits differently than during calibration: every estimate
        // is 0.3 of the width to the right of where they really look.
        var bench = new AssistBench(Settings)
        {
            Posture = [0.24, 0, 0, 0, 0, 0], Cursor = new ScreenPoint(100, 400), Look = ("A", 0.1, 0.5),
        };
        // The hand works at the cursor while the user looks at it.
        bench.Run(1.0, moving: true);
        var resting = bench.Run(1.5);
        Assert.Equal(0.4, resting[^1].Gaze!.U, 1e-6);  // the estimate is off, and far from the cursor
        // The hand reaches again. The look has not moved: nothing appears.
        Assert.Null(bench.Step(moving: true).Warp);
        Assert.All(bench.Run(0.5, moving: true), o => Assert.Null(o.Warp));
        Assert.Equal(0, bench.Assistant.AssistStats.Warps);

        // Now the user looks half a display further right and reaches.
        bench.Look = ("A", 0.6, 0.5);
        bench.Run(1.0);
        AssertNear(bench.Step(moving: true).Warp, 900, 400);  // at the estimate, such as it is
    }

    [Fact]
    public void NoWarpOnADisplayTheCameraSeesAsSmall()
    {
        // Here a display is only 6 noise units wide: half its width is 3.
        static double[] Small(string id, double u, double v) =>
            [(id == "A" ? -0.5 : 0.3) + 0.12 * u, 0.075 - 0.15 * v, 0, 0, 0, 0];
        var profile = AssistProfile(AssistModel(CalibrationPlan.PreciseOffsets, Small));
        Assert.True(profile.IsPrecise);
        var bench = new AssistBench(Settings, profile)
        {
            Seen = Small, Cursor = new ScreenPoint(400, 400), Look = ("A", 0.9, 0.5),
        };
        var waiting = bench.Run(1.5);
        Assert.Equal(true, waiting[^1].Gaze?.Steady);
        Assert.Equal(new ScreenPoint(900, 400), waiting[^1].Gaze?.Point);
        Assert.Null(bench.Step(moving: true).Warp);  // half the width, but only 3 units of noise
        // 0.7 of the width is 4.2 units.
        var far = new AssistBench(Settings, profile)
        {
            Seen = Small, Cursor = new ScreenPoint(200, 400), Look = ("A", 0.9, 0.5),
        };
        far.Run(1.5);
        Assert.Equal(new ScreenPoint(900, 400), far.Step(moving: true).Warp);
    }

    [Fact]
    public void ALongPauseBetweenStepsIsNotAReach()
    {
        // The camera was off for a while (the screen was locked). Whatever the
        // mouse did in between, the first step afterwards moves nothing.
        var bench = Ready();
        bench.T += 30;
        Assert.Null(bench.Step(moving: true).Warp);
    }

    [Fact]
    public void TypingDoesNotBringTheCursor()
    {
        var bench = Ready();
        Assert.Null(bench.Step(typing: true).Warp);
        Assert.All(bench.Run(0.5), o => Assert.Null(o.Warp));
    }
}

// Blinks and scrolling

public class AssistScrollTests
{
    private static LookLeapSettings Settings => new() { BlinkScroll = true };
    private static readonly double[] Rates = [20.0, 30.0];

    /// <summary>The user reading at (0.5, 0.4) of A, hands off, at some measurements a second.</summary>
    private static AssistBench Reading(
        double rate = 30, LookLeapSettings? settings = null, CalibrationProfile? profile = null)
    {
        var bench = new AssistBench(settings ?? Settings, profile ?? PreciseProfile())
        {
            Rate = rate, Look = ("A", 0.5, 0.4),
        };
        bench.Run(1.5);
        return bench;
    }

    /// <summary>The same user with scroll mode on.</summary>
    private static AssistBench Scrolling(double rate = 30, LookLeapSettings? settings = null)
    {
        var bench = Reading(rate, settings);
        bench.DoubleBlink();
        Assert.Equal(1, bench.Assistant.AssistStats.ScrollSessions);
        return bench;
    }

    private static double Sum(IEnumerable<AssistOutput> outputs) => outputs.Sum(o => o.ScrollLines);

    [Fact]
    public void ADoubleBlinkStartsScrollModeAtTwentyAndThirtyASecond()
    {
        foreach (var rate in Rates)
        {
            var bench = Reading(rate);
            var outputs = bench.DoubleBlink();
            Assert.True(outputs[^1].Scrolling, $"at {rate} a second");
            Assert.Equal(1, bench.Assistant.AssistStats.ScrollSessions);
            Assert.All(outputs, o => Assert.Equal(0, o.ScrollLines));  // nothing moves while the look stays put
            Assert.All(outputs, o => Assert.True(o.Warp is null && o.Engine.Jump is null));
            // It starts when the second blink ends, not before.
            var first = outputs.FindIndex(o => o.Scrolling);
            Assert.True(first / rate > 0.39 + 0.2 + 0.39, $"at {rate} a second");
        }
    }

    [Fact]
    public void ASingleBlinkNeverDoesAnything()
    {
        foreach (var rate in Rates)
        {
            var bench = Reading(rate);
            var outputs = new List<AssistOutput>();
            foreach (var shut in new[] { 0.03, 0.1, 0.2, 0.3, 0.45, 0.7, 1.5, 4.0 })
            {
                outputs.AddRange(bench.Blink(shut));
                outputs.AddRange(bench.Run(2.0));
            }
            Assert.All(outputs, o => Assert.True(!o.Scrolling && o.ScrollLines == 0 && o.Warp is null));
            Assert.Equal(new AssistStats(), bench.Assistant.AssistStats);
        }
    }

    [Fact]
    public void TwoOrdinaryBlinksInARowDoNothing()
    {
        // A natural pair: eyes shut for 30 ms each time.
        foreach (var rate in Rates)
        {
            var bench = Reading(rate);
            foreach (var pause in new[] { 0.1, 0.2, 0.4 })
            {
                var pair = bench.DoubleBlink(0.03, pause).Concat(bench.Run(1.0)).ToList();
                Assert.All(pair, o => Assert.False(o.Scrolling, $"pause {pause} at {rate} a second"));
            }
            // One deliberate blink next to an ordinary one is not the signal either.
            var outputs = new List<AssistOutput>();
            foreach (var (first, second) in new[] { (0.3, 0.03), (0.03, 0.3) })
            {
                outputs.AddRange(bench.Blink(first));
                outputs.AddRange(bench.Run(0.2));
                outputs.AddRange(bench.Blink(second));
                outputs.AddRange(bench.Run(1.0));
            }
            Assert.All(outputs, o => Assert.False(o.Scrolling));
            Assert.Equal(0, bench.Assistant.AssistStats.ScrollSessions);
        }
    }

    [Fact]
    public void TwoDeliberateBlinksFarApartDoNothing()
    {
        var bench = Reading();
        var outputs = bench.DoubleBlink(0.3, 1.2).Concat(bench.Run(1.0)).ToList();
        Assert.All(outputs, o => Assert.False(o.Scrolling));
    }

    [Fact]
    public void LookingLowerScrollsDownAndHigherUpAndTheMiddleHolds()
    {
        var bench = Scrolling();
        double LinesPerSecond(double v)
        {
            bench.Look = ("A", 0.5, v);
            bench.Run(2.0);  // the look settles
            return Sum(bench.Run(1.0));
        }
        Assert.Equal(0, LinesPerSecond(0.4));  // where the eyes were at the start
        Assert.Equal(0, LinesPerSecond(0.47));  // inside the dead zone
        Assert.Equal(0, LinesPerSecond(0.33));  // inside the dead zone
        var slow = LinesPerSecond(0.6);
        var faster = LinesPerSecond(0.75);
        var fastest = LinesPerSecond(0.95);
        Assert.True(slow > 0, "lower moves the page down");
        Assert.Equal(ScrollController.LinesPerSecond(0.2), slow, 0.3);
        Assert.True(faster > 2 * slow, "further is faster");
        Assert.Equal(ScrollController.Fastest, fastest, 1.0);
        var up = LinesPerSecond(0.1);
        Assert.True(up < 0, "higher moves the page up");
        Assert.Equal(-ScrollController.LinesPerSecond(0.3), up, 0.3);
        Assert.Equal(0, LinesPerSecond(0.4));  // back at the start
        Assert.True(bench.Step().Scrolling);
        Assert.Equal(1, bench.Assistant.AssistStats.ScrollSessions);
    }

    [Fact]
    public void TheUserCanScrollOnFromTheLastLine()
    {
        // Scroll mode starts while reading at the very bottom; looking lower
        // still, past the edge of the display, scrolls down.
        var bench = new AssistBench(Settings) { Rate = 30, Look = ("A", 0.5, 0.97) };
        bench.Run(1.5);
        bench.DoubleBlink();
        bench.Features = AssistSeen("A", 0.5, 1.15);
        bench.Run(1.0);
        Assert.True(Sum(bench.Run(1.0)) > 0);
        Assert.True(bench.Step().Scrolling);
    }

    [Fact]
    public void TheSpeedCurve()
    {
        Assert.Equal(0, ScrollController.LinesPerSecond(0));
        Assert.Equal(0, ScrollController.LinesPerSecond(0.1));
        Assert.Equal(0, ScrollController.LinesPerSecond(-0.1));
        Assert.True(ScrollController.LinesPerSecond(0.12) > 0);
        Assert.True(ScrollController.LinesPerSecond(0.15) < 1, "slow just outside the dead zone");
        Assert.Equal(ScrollController.Fastest, ScrollController.LinesPerSecond(0.45));
        Assert.Equal(ScrollController.Fastest, ScrollController.LinesPerSecond(2));
        Assert.Equal(-ScrollController.LinesPerSecond(0.3), ScrollController.LinesPerSecond(-0.3));
        var last = 0.0;
        for (var i = 0; i <= 60; i++)
        {
            var speed = ScrollController.LinesPerSecond(i / 100.0);
            Assert.True(speed >= last);
            last = speed;
        }
    }

    [Fact]
    public void AnotherDoubleBlinkStopsAndAThirdStartsAgain()
    {
        var bench = Scrolling();
        bench.Look = ("A", 0.5, 0.7);
        bench.Run(1.0);
        Assert.True(bench.Step().ScrollLines > 0);
        Assert.False(bench.DoubleBlink()[^1].Scrolling);
        // It does not start again by itself.
        Assert.All(bench.Run(1.5), o => Assert.True(!o.Scrolling && o.ScrollLines == 0));
        Assert.Equal(1, bench.Assistant.AssistStats.ScrollSessions);
        bench.DoubleBlink();
        Assert.True(bench.Step().Scrolling);
        Assert.Equal(2, bench.Assistant.AssistStats.ScrollSessions);
        // The page now moves around the new starting point (0.7): nothing here.
        Assert.Equal(0, Sum(bench.Run(1.0)));
    }

    [Fact]
    public void AnyTouchOfTheMouseOrTheKeyboardStops()
    {
        var mouse = Scrolling();
        Assert.True(mouse.Step().Scrolling);
        var moved = mouse.Step(moving: true);
        Assert.False(moved.Scrolling);
        Assert.Equal(0, moved.ScrollLines);

        var key = Scrolling();
        Assert.False(key.Step(typing: true).Scrolling);

        var button = Scrolling();
        button.ButtonDown = true;
        Assert.False(button.Step().Scrolling);

        // Hands that were busy just before the double blink: it does not start.
        var busy = Reading();
        busy.Step(typing: true);
        busy.DoubleBlink(0.3, 0.1);
        Assert.Equal(1, busy.Assistant.AssistStats.ScrollSessions);  // 0.5 s of quiet hands is enough
        var typing = Reading();
        typing.Blink(0.3);
        typing.Run(0.2);
        // A key is pressed while the eyes are shut for the second time.
        var lid = new Lid(typing.T, 0.09, 0.3, 0.19, 1);
        var count = 0;
        while (typing.T < lid.End)
        {
            count += 1;
            typing.Openness = 0.3 * (0.25 + 0.75 * (1 - lid.Closure(typing.T + 1 / typing.Rate)));
            typing.Step(typing: count == 8);
        }
        typing.Openness = 0.3;
        typing.Run(0.4);
        Assert.Equal(0, typing.Assistant.AssistStats.ScrollSessions);  // a key during the signal
    }

    [Fact]
    public void TheTouchThatStopsScrollingDoesNotAlsoBringTheCursor()
    {
        var bench = Reading(settings: Settings with { WarpOnTouch = true });
        bench.Cursor = new ScreenPoint(950, 750);
        bench.DoubleBlink();
        Assert.True(bench.Step().Scrolling);
        var output = bench.Step(moving: true);
        Assert.False(output.Scrolling);
        Assert.Null(output.Warp);  // one touch, one effect
        Assert.All(bench.Run(0.5, moving: true), o => Assert.Null(o.Warp));
    }

    [Fact]
    public void ALostFaceStopsAfterAboutASecond()
    {
        var bench = Scrolling();
        bench.Look = ("A", 0.5, 0.7);
        bench.Run(1.0);
        bench.Look = null;
        var gone = bench.Run(1.3);
        Assert.True(gone[18].Scrolling, "0.6 s without a face: still on");
        Assert.True(gone[2].ScrollLines > 0, "over a short gap the page keeps moving");
        Assert.Equal(0, gone[18].ScrollLines);  // then it waits
        Assert.False(gone[^1].Scrolling);
        bench.Look = ("A", 0.5, 0.7);
        Assert.All(bench.Run(1.0), o => Assert.True(!o.Scrolling && o.ScrollLines == 0));  // and stays off
    }

    [Fact]
    public void AShortGapDoesNotStop()
    {
        var bench = Scrolling();
        bench.Look = null;
        bench.Run(0.5);
        bench.Look = ("A", 0.5, 0.4);
        Assert.All(bench.Run(1.0), o => Assert.True(o.Scrolling));
    }

    [Fact]
    public void LookingAwayStopsAfterAboutASecond()
    {
        var bench = Scrolling();
        bench.Features = [-0.6, -1.2, 0, 0, 0, 0];
        var away = bench.Run(1.3);
        Assert.Equal(TrackingStatus.LookingAway, away[3].Engine.Status);
        Assert.True(away[18].Scrolling);
        Assert.All(away, o => Assert.Equal(0, o.ScrollLines));  // a phone on the desk is not "lower"
        Assert.False(away[^1].Scrolling);
    }

    [Fact]
    public void TurningToAnotherDisplayStops()
    {
        var bench = Scrolling();
        bench.Look = ("B", 0.5, 0.4);
        var outputs = bench.Run(1.0);
        var jump = outputs.FindIndex(o => o.Engine.Jump is not null);
        Assert.True(jump >= 0, "the engine takes the cursor to B as it always does");
        Assert.False(outputs[jump].Scrolling);  // and scroll mode ends in that step
        Assert.All(outputs, o => Assert.Equal(0, o.ScrollLines));
        Assert.All(outputs.Skip(jump), o => Assert.False(o.Scrolling));
        Assert.Equal(1, bench.Assistant.AssistStats.ScrollSessions);
    }

    [Fact]
    public void EyelidsThatLowerSlowlyAreNotABlink()
    {
        foreach (var rate in Rates)
        {
            var bench = Reading(rate);
            var outputs = new List<AssistOutput>();
            // Twice: the lids come down to 40% over 0.6 s, stay a little and
            // come up again over 0.6 s. Slow enough for eyes that follow a
            // page down, far too slow for a blink.
            for (var twice = 0; twice < 2; twice++)
            {
                foreach (var (from, to, seconds) in
                    new[] { (1.0, 0.4, 0.6), (0.4, 0.4, 0.3), (0.4, 1.0, 0.6), (1.0, 1.0, 0.3) })
                {
                    var start = bench.T;
                    while (bench.T < start + seconds - 1e-9)
                    {
                        var part = Math.Min((bench.T + 1 / rate - start) / seconds, 1);
                        bench.Openness = 0.3 * (from + (to - from) * part);
                        outputs.Add(bench.Step());
                    }
                }
            }
            Assert.All(outputs, o => Assert.False(o.Scrolling));
            Assert.Equal(0, bench.Assistant.AssistStats.ScrollSessions);
            // The detector is none the worse for it: the signal still works.
            bench.Openness = 0.3;
            bench.Run(2.0);
            bench.DoubleBlink();
            Assert.Equal(1, bench.Assistant.AssistStats.ScrollSessions);
        }
    }

    [Fact]
    public void EyesThatLookDownAndStayThereAreNotABlink()
    {
        var bench = Reading();
        var outputs = new List<AssistOutput>();
        // Down to the keyboard in a tenth of a second, three seconds there, up again; twice.
        for (var twice = 0; twice < 2; twice++)
        {
            bench.Openness = 0.3 * 0.45;
            outputs.AddRange(bench.Run(3.0));
            bench.Openness = 0.3;
            outputs.AddRange(bench.Run(0.5));
        }
        Assert.All(outputs, o => Assert.False(o.Scrolling));
        // And a user who goes on with lowered lids can still give the signal.
        bench.Openness = 0.3 * 0.45;
        bench.Run(6.0);
        var lowered = 0.3 * 0.45;
        for (var twice = 0; twice < 2; twice++)
        {
            var lid = new Lid(bench.T, 0.09, 0.3, 0.19, 1);
            while (bench.T < lid.End)
            {
                bench.Openness = lowered * (0.25 + 0.75 * (1 - lid.Closure(bench.T + 1 / bench.Rate)));
                bench.Step();
            }
            bench.Openness = lowered;
            bench.Run(0.2);
        }
        Assert.Equal(1, bench.Assistant.AssistStats.ScrollSessions);
    }

    [Fact]
    public void MissingEyeReadingsStartNothing()
    {
        foreach (var rate in Rates)
        {
            var bench = Reading(rate);
            var outputs = new List<AssistOutput>();
            // Glare on glasses: the reading comes and goes in the rhythm of a
            // double blink, and for longer stretches.
            foreach (var gap in new[] { 0.1, 0.3, 0.5, 2.0 })
            {
                for (var i = 0; i < 3; i++)
                {
                    bench.Openness = null;
                    outputs.AddRange(bench.Run(gap));
                    bench.Openness = 0.3;
                    outputs.AddRange(bench.Run(0.2));
                }
            }
            // Never any reading at all.
            bench.Openness = null;
            outputs.AddRange(bench.Run(5.0));
            Assert.All(outputs, o => Assert.True(!o.Scrolling && o.ScrollLines == 0));
            Assert.Equal(0, bench.Assistant.AssistStats.ScrollSessions);

            // Readings that go missing while the eyes are shut hide the blink
            // instead of inventing one: two blinks of which nothing was seen
            // but a single shut frame each.
            bench.Openness = 0.3;
            bench.Run(2.0);
            for (var twice = 0; twice < 2; twice++)
            {
                bench.Openness = 0.3 * 0.25;
                bench.Step();
                bench.Openness = null;
                bench.Run(0.3);
                bench.Openness = 0.3;
                bench.Run(0.2);
            }
            Assert.Equal(0, bench.Assistant.AssistStats.ScrollSessions);
        }
    }

    [Fact]
    public void MissingEyeReadingsStopNothing()
    {
        var bench = Scrolling();
        bench.Look = ("A", 0.5, 0.7);
        bench.Openness = null;
        var outputs = bench.Run(4.0);
        Assert.All(outputs, o => Assert.True(o.Scrolling));
        Assert.True(Sum(outputs) > 10, "and the page goes on moving");
        // The reading comes back: still on, and the signal still stops it.
        bench.Openness = 0.3;
        Assert.All(bench.Run(1.0), o => Assert.True(o.Scrolling));
        bench.DoubleBlink();
        Assert.False(bench.Step().Scrolling);
    }

    [Fact]
    public void AFewMissingReadingsDoNotHideTheSignal()
    {
        // One reading in the middle of each blink is missing.
        foreach (var rate in Rates)
        {
            var bench = Reading(rate);
            for (var twice = 0; twice < 2; twice++)
            {
                var lid = new Lid(bench.T, 0.09, 0.3, 0.19, 1);
                var count = 0;
                while (bench.T < lid.End)
                {
                    count += 1;
                    bench.Openness = count == 5 ? null : 0.3 * (0.25 + 0.75 * (1 - lid.Closure(bench.T + 1 / rate)));
                    bench.Step();
                }
                bench.Openness = 0.3;
                bench.Run(0.2);
            }
            bench.Run(0.3);
            Assert.Equal(1, bench.Assistant.AssistStats.ScrollSessions);
        }
    }

    [Fact]
    public void NothingWithTheSwitchOffOrWithoutAFinerCalibration()
    {
        var off = Reading(settings: new LookLeapSettings());
        Assert.All(off.DoubleBlink(), o => Assert.False(o.Scrolling));
        var coarse = Reading(profile: StandardProfile());
        Assert.All(coarse.DoubleBlink(), o => Assert.False(o.Scrolling));
        Assert.Equal(0, coarse.Assistant.AssistStats.ScrollSessions);
    }

    [Fact]
    public void SwitchingOffStopsAtOnce()
    {
        var bench = Scrolling();
        bench.Look = ("A", 0.5, 0.8);
        bench.Run(1.0);
        Assert.True(bench.Step().ScrollLines > 0);
        bench.Assistant.Update(new LookLeapSettings());
        var output = bench.Step();
        Assert.False(output.Scrolling);
        Assert.Equal(0, output.ScrollLines);
        // A new calibration and a reset end it too.
        var again = Scrolling();
        again.Assistant.Update(PreciseProfile());
        Assert.False(again.Step().Scrolling);
        var third = Scrolling();
        third.Assistant.Reset();
        Assert.False(third.Step().Scrolling);
    }

    [Fact]
    public void TheRhythmWhileBlinksMustBeSeen()
    {
        // Off: the engine's own rhythm, untouched.
        var off = Reading(settings: new LookLeapSettings());
        var output = off.Step();
        Assert.Equal(output.Engine.NextInterval, output.NextInterval);
        Assert.Equal(off.Assistant.Engine.IdleInterval, output.NextInterval);
        Assert.True(output.AllowStillFrameReuse);

        // On: at least twenty analyses a second, and every frame analysed.
        var on = Reading();
        output = on.Step();
        Assert.Equal(on.Assistant.Engine.IdleInterval, output.Engine.NextInterval);
        Assert.Equal(1.0 / 20.0, output.NextInterval);
        Assert.False(output.AllowStillFrameReuse);
        // Never slower than the engine wants.
        on.Look = ("B", 0.5, 0.5);
        output = on.Step();
        Assert.True(output.NextInterval <= output.Engine.NextInterval);
        Assert.True(output.NextInterval <= 1.0 / 20.0);

        // Scroll mode: thirty a second.
        var scroll = Scrolling();
        output = scroll.Step();
        Assert.True(output.Scrolling);
        Assert.Equal(1.0 / 30.0, output.NextInterval);
        Assert.False(output.AllowStillFrameReuse);
        scroll.Step(moving: true);
        Assert.Equal(1.0 / 20.0, scroll.Step().NextInterval);

        // On, but with a calibration that cannot place a look: blinks could
        // start nothing, so nothing is spent on watching them.
        var coarse = Reading(profile: StandardProfile());
        output = coarse.Step();
        Assert.Equal(output.Engine.NextInterval, output.NextInterval);
        Assert.True(output.AllowStillFrameReuse);
    }
}

// The blink detector by itself

public class BlinkDetectorTests
{
    /// <summary>Feeds the detector a lid that blinks as given, rate times a second.</summary>
    private static (List<double> Durations, int Doubles) Watch(Lid[] blinks, double rate, double until, double offset = 0)
    {
        var plain = new BlinkDetector();
        var both = new DoubleBlinkDetector();
        var seen = new List<double>();
        var doubles = 0;
        var frame = 0;
        while (true)
        {
            var t = offset + frame / rate;
            frame += 1;
            if (t > until) break;
            var closure = blinks.Max(b => b.Closure(t));
            var reading = 0.3 * (0.25 + 0.75 * (1 - closure));
            if (plain.Note(reading, t) is { } blink) seen.Add(blink.Duration);
            if (both.Note(reading, t)) doubles += 1;
        }
        return (seen, doubles);
    }

    private static Lid Deliberate(double start) => new(start, 0.09, 0.3, 0.19, 1);

    [Fact]
    public void ABlinkIsTimedToWithinAFrameAtTwentyAndThirtyASecond()
    {
        foreach (var rate in new[] { 20.0, 30.0 })
        {
            foreach (var shut in new[] { 0.03, 0.15, 0.3, 0.5 })
            {
                foreach (var offset in new[] { 0.0, 0.011, 0.023, 0.037 })
                {
                    var result = Watch([new Lid(2, 0.09, shut, 0.19, 1)], rate, 4, offset);
                    var duration = Assert.Single(result.Durations);
                    // From 60% shut on the way down to 53% open on the way up:
                    // the last 39 ms of closing, the time shut, the first 60 ms of opening.
                    Assert.Equal(shut + 0.039 + 0.060, duration, 1 / rate);
                    Assert.Equal(0, result.Doubles);
                }
            }
        }
    }

    [Fact]
    public void ThePairIsRecognisedAtTwentyAndThirtyASecond()
    {
        foreach (var rate in new[] { 20.0, 30.0 })
        {
            foreach (var offset in new[] { 0.0, 0.013, 0.029 })
            {
                var first = Deliberate(2);
                var second = Deliberate(first.End + 0.2);
                var result = Watch([first, second], rate, 5, offset);
                Assert.Equal(2, result.Durations.Count);
                Assert.Equal(1, result.Doubles);

                // Three in a row are one signal, not two.
                var third = Deliberate(second.End + 0.2);
                Assert.Equal(1, Watch([first, second, third], rate, 6, offset).Doubles);
                // Four are two.
                var fourth = Deliberate(third.End + 0.2);
                Assert.Equal(2, Watch([first, second, third, fourth], rate, 7, offset).Doubles);
            }
        }
    }

    [Fact]
    public void ALidThatComesDownSlowlyIsNoBlink()
    {
        // Down to 40% over 0.6 s, a moment there, up again over 0.6 s.
        foreach (var rate in new[] { 20.0, 30.0 })
        {
            static double Openness(double t, double down)
            {
                var x = t - 2;
                if (x < 0) return 1;
                if (x < down) return 1 - 0.6 * x / down;
                if (x < down + 0.3) return 0.4;
                if (x < down + 0.3 + 0.6) return 0.4 + 0.6 * (x - down - 0.3) / 0.6;
                return 1;
            }
            foreach (var (down, blinks) in new[] { (0.6, 0), (0.08, 1) })
            {
                var detector = new BlinkDetector();
                var seen = 0;
                for (var frame = 0; frame / rate < 5; frame++)
                {
                    var t = frame / rate;
                    if (detector.Note(0.3 * Openness(t, down), t) is not null) seen += 1;
                }
                Assert.Equal(blinks, seen);
            }
        }
    }

    [Fact]
    public void AHalfClosedLidIsNoBlink()
    {
        Assert.Empty(Watch([new Lid(2, 0.09, 0.3, 0.19, 0.5)], 30, 4).Durations);
    }

    [Fact]
    public void OpennessIsRelativeToThePerson()
    {
        // Narrow eyes and wide eyes blink alike.
        foreach (var open in new[] { 0.12, 0.3, 0.55 })
        {
            var detector = new DoubleBlinkDetector();
            var doubles = 0;
            var first = Deliberate(2);
            var second = Deliberate(first.End + 0.2);
            for (var t = 0.0; t < 5; t += 1.0 / 30)
            {
                var closure = Math.Max(first.Closure(t), second.Closure(t));
                if (detector.Note(open * (0.25 + 0.75 * (1 - closure)), t)) doubles += 1;
            }
            Assert.Equal(1, doubles);
        }
    }

    [Fact]
    public void ReadingsThatAreNotNumbersAreIgnored()
    {
        var detector = new BlinkDetector();
        Assert.Null(detector.Note(0.3, 0));
        Assert.Null(detector.Note(double.NaN, 0.05));
        Assert.Null(detector.Note(-1, 0.1));
        Assert.Null(detector.Note(double.PositiveInfinity, 0.15));
        Assert.Null(detector.Note(0.3, 0.2));
        Assert.False(detector.IsBlinking(0.2));
        // A reading from the past changes nothing either.
        Assert.Null(detector.Note(0.01, 0.1));
        Assert.False(detector.IsBlinking(0.2));
    }
}

// Follow inside a display

public class FollowInsideTests
{
    private static AssistBench Bench(
        Func<LookLeapSettings, LookLeapSettings>? change = null, CalibrationProfile? profile = null)
    {
        var settings = new LookLeapSettings { FollowInside = true };
        var bench = new AssistBench(change?.Invoke(settings) ?? settings, profile ?? PreciseProfile())
        {
            Look = ("A", 0.5, 0.5),
        };
        bench.Run(1.5);
        return bench;
    }

    private static int Moves(IEnumerable<AssistOutput> outputs) => outputs.Count(o => o.Warp is not null);

    [Fact]
    public void TheCursorFollowsTheLookFromOnePlaceToAnother()
    {
        var b = Bench();
        Assert.Equal(new ScreenPoint(500, 400), b.Cursor);  // already there: nothing moves
        foreach (var (u, v) in new[] { (0.2, 0.2), (0.8, 0.3), (0.5, 0.8) })
        {
            b.Look = ("A", u, v);
            Assert.Equal(1, Moves(b.Run(1.2)));  // one move for one look
            Assert.True(b.Cursor.DistanceTo(new ScreenPoint(1000 * u, 800 * v)) < 40);
        }
        Assert.Equal(3, b.Assistant.AssistStats.Follows);
        Assert.Equal(0, b.Assistant.AssistStats.Warps);
    }

    [Fact]
    public void ItMovesOnlyOnceTheLookHasComeToRest()
    {
        var b = Bench();
        b.Look = ("A", 0.2, 0.2);
        Assert.Equal(0, Moves(b.Run(0.3)));  // a glance is not a look
        b.Look = ("A", 0.5, 0.5);
        Assert.Equal(0, Moves(b.Run(1.5)));
    }

    [Fact]
    public void SmallMovementsOfReadingMoveNothing()
    {
        var b = Bench();
        for (var i = 0; i <= 6; i++)
        {
            b.Look = ("A", 0.44 + i * 0.02, 0.52);
            Assert.Equal(0, Moves(b.Run(0.5)));
        }
    }

    [Fact]
    public void TheHandAlwaysWins()
    {
        var b = Bench();
        b.Look = ("A", 0.2, 0.2);
        Assert.Equal(0, Moves(b.Run(2.0, moving: true)));  // never while the mouse moves
        // The hand leaves the cursor somewhere else while the user looks at (0.2, 0.2).
        b.Cursor = new ScreenPoint(700, 600);
        Assert.Equal(0, Moves(b.Run(3.0)));  // the hand's choice stands while the look rests
        b.Look = ("A", 0.7, 0.2);
        Assert.Equal(1, Moves(b.Run(1.5)));  // a new look is followed again
    }

    [Fact]
    public void NotWhileTypingOrDragging()
    {
        var b = Bench();
        b.Look = ("A", 0.2, 0.2);
        for (var i = 0; i < 60; i++) Assert.Null(b.Step(typing: true).Warp);
        var d = Bench();
        d.ButtonDown = true;
        d.Look = ("A", 0.2, 0.2);
        Assert.Equal(0, Moves(d.Run(2)));
    }

    [Fact]
    public void APostureThatIsOffDoesNotPullTheCursorAway()
    {
        // Everything reads a quarter of the display further right than it is.
        var b = Bench();
        b.Run(0.2, moving: true);
        b.Posture[0] = 0.02;
        Assert.Equal(0, Moves(b.Run(3)));
    }

    [Fact]
    public void OffByDefaultAndNeedsNineDots()
    {
        Assert.False(new LookLeapSettings().FollowInside);
        var off = new AssistBench();
        off.Run(1.5);
        off.Look = ("A", 0.1, 0.1);
        Assert.Equal(0, Moves(off.Run(2)));
        var five = Bench(profile: StandardProfile());
        five.Look = ("A", 0.1, 0.1);
        Assert.Equal(0, Moves(five.Run(2)));
        Assert.True(five.Assistant.IsHeldBackByCalibration);
        Assert.False(Bench().Assistant.IsHeldBackByCalibration);
        Assert.False(new AssistBench(null, StandardProfile()).Assistant.IsHeldBackByCalibration);  // no switch on
    }

    [Fact]
    public void AJumpToAnotherDisplayIsThenCorrectedToTheLook()
    {
        var b = Bench();
        b.Look = ("B", 0.8, 0.2);
        b.Run(2.5);
        Assert.True(b.Cursor.DistanceTo(new ScreenPoint(1800, 160)) < 40);
    }

    [Fact]
    public void NeverInScrollMode()
    {
        var b = Bench(s => s with { BlinkScroll = true });
        b.Assistant.ToggleScroll();
        b.Run(0.5);
        b.Look = ("A", 0.5, 0.9);
        var outputs = b.Run(2);
        Assert.All(outputs, o => Assert.True(o.Warp is null && o.Scrolling));
        Assert.True(outputs.Sum(o => o.ScrollLines) > 5);
    }
}

// The scroll shortcut

public class ScrollShortcutTests
{
    private static AssistBench Bench()
    {
        var b = new AssistBench(new LookLeapSettings { BlinkScroll = true }) { Rate = 30, Look = ("A", 0.5, 0.4) };
        b.Run(1.5);
        return b;
    }

    [Fact]
    public void TheShortcutStartsAndEndsScrollMode()
    {
        var b = Bench();
        b.Assistant.ToggleScroll();
        Assert.True(b.Step(typing: true).Scrolling, "the key press of the shortcut itself does not stand in the way");
        Assert.True(b.Run(1)[^1].Scrolling);
        b.Look = ("A", 0.5, 0.8);
        Assert.True(b.Run(1.5).Sum(o => o.ScrollLines) > 5);
        b.Assistant.ToggleScroll();
        Assert.False(b.Step(typing: true).Scrolling);
        Assert.Equal(1, b.Assistant.AssistStats.ScrollSessions);
    }

    [Fact]
    public void AKeyAfterwardsStillEndsIt()
    {
        var b = Bench();
        b.Assistant.ToggleScroll();
        b.Step(typing: true);
        b.Run(1.2);
        Assert.False(b.Step(typing: true).Scrolling);
    }

    [Fact]
    public void ItWorksWhenTheEyesCannotBeRead()
    {
        var b = Bench();
        b.Openness = null;
        b.Assistant.ToggleScroll();
        Assert.True(b.Step().Scrolling);
    }

    [Fact]
    public void NothingWithTheSwitchOff()
    {
        var b = new AssistBench();
        b.Run(1);
        b.Assistant.ToggleScroll();
        Assert.All(b.Run(1), o => Assert.False(o.Scrolling));
    }

    [Fact]
    public void TheDeadZoneGrowsWithTheCamerasNoise()
    {
        var sure = new ScrollController();
        var unsure = new ScrollController();
        sure.Start("A", height: 0.4, noiseUnits: 30, now: 0);
        unsure.Start("A", height: 0.4, noiseUnits: 5, now: 0);
        static GazeReading At(double h) =>
            new(new GazeEstimate("A", new ScreenPoint(0, 0), 0.5, h, true), Fresh: true, h);
        for (var i = 1; i <= 20; i++)
        {
            sure.Step(At(0.4), 0.05 * i);
            unsure.Step(At(0.4), 0.05 * i);
        }
        Assert.True(sure.Step(At(0.58), 1.05) > 0);
        Assert.Equal(0, unsure.Step(At(0.58), 1.05));
        Assert.True(unsure.Step(At(0.75), 1.1) > 0);
    }
}

// Where on a display: head alone, or head and eyes

public class PlaceModelTests
{
    private static GazeModel Model(Func<double, double, int, (double, double)> eyes)
    {
        // The head does little of the look and does it unevenly.
        double[] uneven = [0.05, -0.04, 0.02, -0.05, 0.04, -0.02, 0.05, -0.03, 0.01];
        var targets = new List<TargetStats>();
        var s = 0;
        foreach (var id in new[] { "A", "B" })
        {
            for (var n = 0; n < CalibrationPlan.PreciseOffsets.Count; n++)
            {
                var (u, v) = CalibrationPlan.PreciseOffsets[n];
                var (x, y) = eyes(u, v, n);
                var off = uneven[n];
                targets.Add(new TargetStats(
                    id, u, v, [s - 0.5 + 0.3 * u + off, 0.2 - 0.3 * v + off, 0, 0, x, y],
                    Enumerable.Repeat(0.0001, 6).ToArray(), 20));
            }
            s += 1;
        }
        return GazeModel.Fit(targets, FeatureSet.Candidates[0])!;
    }

    [Fact]
    public void TheEyesTakePartWhenTheyHelp()
    {
        var places = new PlaceModel(Model((u, v, _) => (0.4 * u, 0.4 * v)));
        Assert.True(places.UsesEyes("A"));
    }

    [Fact]
    public void TheEyesStayOutWhenTheyDoNotHelp()
    {
        double[] noise = [0.1, -0.2, 0.15, 0.05, -0.1, 0.2, -0.15, 0.0, -0.05];
        var places = new PlaceModel(Model((_, _, n) => (noise[n], -noise[n])));
        Assert.False(places.UsesEyes("A"));
        Assert.True(places.Model("A") is not null);
        Assert.True(places.Model("nowhere") is null);
    }
}
