using System.Text;
using static LookLeap.Core.Tests.TestDesk;

namespace LookLeap.Core.Tests;

public class GeometryTests
{
    [Fact]
    public void SharedEdgeBelongsToOneScreen()
    {
        var layout = TwoScreens();
        Assert.Equal("A", layout.ScreenContaining(new ScreenPoint(999.9, 10))?.Id);
        Assert.Equal("B", layout.ScreenContaining(new ScreenPoint(1000, 10))?.Id);
    }

    [Fact]
    public void PointInAGapGoesToTheNearestScreen()
    {
        var layout = TwoScreens();
        Assert.Equal("B", layout.ScreenContaining(new ScreenPoint(2500, 900))?.Id);
        Assert.Equal("A", layout.ScreenContaining(new ScreenPoint(-40, -40))?.Id);
    }

    [Fact]
    public void SignatureIgnoresOrderButNotArrangement()
    {
        var layout = TwoScreens();
        var reversed = new ScreenLayout(layout.Screens.Reverse());
        Assert.Equal(layout.Signature, reversed.Signature);
        var moved = layout.With(1, s => s with { Frame = s.Frame with { Y = 200 } });
        Assert.NotEqual(layout.Signature, moved.Signature);
    }

    [Fact]
    public void NegativeCoordinatesForAScreenLeftOfThePrimary()
    {
        var layout = new ScreenLayout(
        [
            new ScreenInfo("P", "Primary", new ScreenRect(0, 0, 1440, 900)),
            new ScreenInfo("L", "Left", new ScreenRect(-1920, -200, 1920, 1080)),
        ]);
        Assert.Equal("L", layout.ScreenContaining(new ScreenPoint(-1, 0))?.Id);
        Assert.Equal("P", layout.ScreenContaining(new ScreenPoint(0, 0))?.Id);
    }

    [Fact]
    public void ClampKeepsThePointInside()
    {
        var r = new ScreenRect(100, 100, 200, 100);
        var p = r.Clamped(new ScreenPoint(5000, -5000), inset: 6);
        Assert.True(r.Contains(p));
        Assert.Equal(293, p.X);
        Assert.Equal(106, p.Y);
    }
}

public class OneEuroFilterTests
{
    [Fact]
    public void SmoothsJitterAndFollowsATurn()
    {
        var rng = new SeededRNG(7);
        var filter = new OneEuroFilter();
        var rawError = 0.0;
        var filteredError = 0.0;
        var t = 0.0;
        for (var i = 0; i < 400; i++)
        {
            t += 0.05;
            var raw = 0.2 + 0.03 * rng.Normal();
            var result = filter.Filter(raw, t);
            rawError += (raw - 0.2) * (raw - 0.2);
            filteredError += (result - 0.2) * (result - 0.2);
        }
        Assert.True(filteredError < rawError * 0.5, "a resting signal should come out calmer");

        var step = new OneEuroFilter();
        step.Filter(0, 0);
        var value = 0.0;
        var time = 0.0;
        while (time < 0.3)
        {
            time += 0.05;
            value = step.Filter(0.6, time);
        }
        Assert.True(value > 0.45, "a deliberate turn should be through within 0.3 s");
    }

    [Fact]
    public void ALongGapStartsAfresh()
    {
        var filter = new OneEuroFilter();
        filter.Filter(1.0, 0);
        Assert.Equal(5.0, filter.Filter(5.0, 10));
    }
}

public class CalibrationTests
{
    [Fact]
    public void PlanWalksLeftToRightWithFiveDotsPerScreen()
    {
        var points = CalibrationPlan.PointsFor(TwoScreens());
        Assert.Equal(10, points.Count);
        Assert.Equal(Enumerable.Repeat("A", 5), points.Take(5).Select(p => p.ScreenID));
        Assert.Equal(0.5, points[0].U);
        Assert.Equal(2, CalibrationPlan.PointsFor(TwoScreens(), quick: true).Count);
    }

    [Fact]
    public void SummaryIgnoresABlink()
    {
        var samples = Enumerable.Range(0, 20)
            .Select(i => (IReadOnlyList<double>)new[] { 0.10 + 0.001 * (i % 3), 0, 0, 0, 0, 0 })
            .ToList();
        samples.Add([2.5, 0, 0, 0, 0, 0]);
        var point = new CalibrationPoint("A", 0.5, 0.5);
        var stats = TargetStats.Summarise(point, samples)!;
        Assert.Equal(20, stats.Count);
        Assert.Equal(0.101, stats.Mean[0], 0.002);
    }

    [Fact]
    public void TrainingNeedsEveryDot()
    {
        var points = CalibrationPlan.PointsFor(TwoScreens(), quick: true);
        var recorder = new CalibrationRecorder(points);
        for (var i = 0; i < 10; i++) recorder.Add(new FaceSample(i, [0.1, 0, 0, 0, 0, 0]), toPoint: 0);
        var result = GazeModel.Train(recorder);
        Assert.False(result.IsSuccess);
        Assert.Equal(CalibrationError.NotEnoughSamples(1), result.Error);
    }

    [Fact]
    public void TrainingRejectsScreensThatLookAlike()
    {
        var rng = new SeededRNG(3);
        var points = CalibrationPlan.PointsFor(TwoScreens(), quick: true);
        var recorder = new CalibrationRecorder(points);
        for (var index = 0; index < 2; index++)
        {
            for (var i = 0; i < 20; i++)
            {
                var f = Enumerable.Range(0, GazeFeatures.Count).Select(_ => 0.02 * rng.Normal()).ToArray();
                recorder.Add(new FaceSample(i, f), toPoint: index);
            }
        }
        var result = GazeModel.Train(recorder);
        Assert.False(result.IsSuccess);
        Assert.Equal(CalibrationError.ScreensLookTheSame, result.Error);
    }

    [Fact]
    public void NonFiniteSamplesAreIgnored()
    {
        var recorder = new CalibrationRecorder(CalibrationPlan.PointsFor(TwoScreens(), quick: true));
        recorder.Add(new FaceSample(0, [double.NaN, 0, 0, 0, 0, 0]), toPoint: 0);
        Assert.Equal(0, recorder.CountForPoint(0));
    }

    [Fact]
    public void Grades()
    {
        Assert.Equal(CalibrationGrade.Excellent, CalibrationGrades.ForAccuracy(0.99));
        Assert.Equal(CalibrationGrade.Good, CalibrationGrades.ForAccuracy(0.93));
        Assert.Equal(CalibrationGrade.Fair, CalibrationGrades.ForAccuracy(0.80));
        Assert.Equal(CalibrationGrade.Poor, CalibrationGrades.ForAccuracy(0.50));
    }
}

public class GazeModelTests
{
    [Fact]
    public void TheMiddleOfAScreenIsClearlyThatScreen()
    {
        var model = SimpleModel();
        var left = model.Classify(Yaw(-0.3))!;
        Assert.Equal("A", left.Best);
        Assert.Equal(0, left.BestDistance, 1e-6);
        Assert.True(left.OnScreen);
        Assert.False(left.Away);
        // 0.4 of yaw to the other screen is 20 noise units.
        Assert.Equal(20, left.Separation, 1e-6);
    }

    [Fact]
    public void CornersAndEdgesBelongToTheScreen()
    {
        var model = SimpleModel();
        // Top-left corner of the right screen, well outside its calibration dots.
        var corner = model.Classify([0.1, 0.15, 0, 0, 0, 0])!;
        Assert.Equal("B", corner.Best);
        Assert.Equal(0, corner.BestDistance, 1e-6);
        Assert.True(corner.OnScreen);
    }

    [Fact]
    public void DistanceGrowsWithTheOvershoot()
    {
        var model = SimpleModel();
        // 0.1 of yaw past the right edge of B and 0.06 of pitch above its top edge.
        var c = model.Classify([0.6, 0.21, 0, 0, 0, 0])!;
        Assert.Equal("B", c.Best);
        Assert.Equal(Math.Sqrt(25.0 + 9.0), c.BestDistance, 1e-6);
    }

    [Fact]
    public void TheBezelIsNobodys()
    {
        var model = SimpleModel();
        var seam = model.Classify(Yaw(0.0))!;
        Assert.Equal(0, seam.Separation, 1e-6);
        Assert.False(seam.OnScreen);
    }

    [Fact]
    public void FarFromEveryScreenCountsAsAway()
    {
        var model = SimpleModel();
        var phone = model.Classify([0, -1.0, 0, 0, 0, 0])!;
        Assert.True(phone.Away);
        Assert.False(phone.OnScreen);
        var door = model.Classify(Yaw(1.6))!;
        Assert.True(door.Away);
        // Just below the bottom edge: off the screen, but not "away".
        var keyboard = model.Classify([-0.3, -0.25, 0, 0, 0, 0])!;
        Assert.False(keyboard.OnScreen);
        Assert.False(keyboard.Away);
    }

    [Fact]
    public void FitNeedsTwoScreens()
    {
        var a = new TargetStats("A", 0.5, 0.5, new double[6], new double[6], 10);
        Assert.Null(GazeModel.Fit([a], FeatureSet.Candidates[0]));
    }

    [Fact]
    public void FeaturesWithoutSignalAreLeftOut()
    {
        var model = SimpleModel();
        Assert.Equal([(int)GazeFeature.Yaw, (int)GazeFeature.Pitch], model.ActiveFeatures);
        // A wild value in an unused feature must not change the answer.
        var c = model.Classify([-0.3, 0, 9, 9, 9, 9])!;
        Assert.Equal("A", c.Best);
        Assert.Equal(0, c.BestDistance, 1e-6);
    }

    [Fact]
    public void OneDotPerScreenFallsBackToNearestDot()
    {
        var a = new TargetStats("A", 0.5, 0.5, Yaw(-0.3), [0.0004, 0.0004, 0, 0, 0, 0], 20);
        var b = new TargetStats("B", 0.5, 0.5, Yaw(0.3), [0.0004, 0.0004, 0, 0, 0, 0], 20);
        var model = GazeModel.Fit([a, b], FeatureSet.Candidates[0])!;
        Assert.False(model.Regions[0].IsPatch);
        Assert.Equal("A", model.Classify(Yaw(-0.25))!.Best);
        Assert.Equal("B", model.Classify(Yaw(0.25))!.Best);
    }

    [Fact]
    public void DotsOnOneLineFallBackToNearestDot()
    {
        Assert.Null(Numbers.Solve3([[1, 2, 3], [2, 4, 6], [1, 1, 1]], [1, 2, 3]));
        var targets = new List<TargetStats>();
        foreach (var (id, yaw0) in new[] { ("A", -0.5), ("B", 0.1) })
        {
            foreach (var u in new[] { 0.2, 0.5, 0.8 })
            {
                targets.Add(new TargetStats(id, u, 0.5, Yaw(yaw0 + 0.4 * u), [0.0004, 0, 0, 0, 0, 0], 20));
            }
        }
        var model = GazeModel.Fit(targets, FeatureSet.Candidates[0])!;
        Assert.False(model.Regions[0].IsPatch);
        Assert.Equal("A", model.Classify(Yaw(-0.3))!.Best);
    }

    [Fact]
    public void ModelSurvivesJSON()
    {
        var model = SimpleModel();
        var json = LookLeapJson.Encode(model);
        Assert.Equal(model, LookLeapJson.DecodeGazeModel(json));
    }

    [Fact]
    public void APoseThatComesInStepsIsLeftOut()
    {
        var desk = Desk.TwoSideBySide with { PoseStep = 0.6 };
        var fit = DeskSimulator.Calibrate(desk, new SeededRNG(11));
        Assert.True(fit.IsSuccess, "calibration failed");
        Assert.DoesNotContain((int)GazeFeature.Yaw, fit.Model.ActiveFeatures);
        Assert.DoesNotContain((int)GazeFeature.Pitch, fit.Model.ActiveFeatures);
        Assert.Contains((int)GazeFeature.NoseX, fit.Model.ActiveFeatures);
        Assert.True(fit.Quality.Accuracy >= 0.9);
    }

    [Fact]
    public void CalibrationLeavesOutEyesThatAreAllNoise()
    {
        var desk = Desk.TwoSideBySide with { Noise = new SensorNoise { EyeX = 0.4, EyeY = 0.4 } };
        var fit = DeskSimulator.Calibrate(desk, new SeededRNG(5));
        Assert.True(fit.IsSuccess, "calibration failed");
        Assert.False(fit.Quality.FeatureSet.Contains("eyes"), $"chose {fit.Quality.FeatureSet}");
    }
}

public class SwitchDeciderTests
{
    private static readonly HandActivity Idle = HandActivity.Idle;

    [Fact]
    public void ALookMustLastTheDwell()
    {
        var d = new SwitchDecider(new SwitchConfig(Dwell: 0.2));
        Assert.Equal(Decision.Hold(HoldReason.Dwelling), d.Step(0.00, Looking("B"), "A", Idle));
        Assert.Equal(Decision.Hold(HoldReason.Dwelling), d.Step(0.10, Looking("B"), "A", Idle));
        Assert.Equal(0.5, d.DwellProgress(0.10), 1e-9);
        Assert.Equal(Decision.Jump("B"), d.Step(0.20, Looking("B"), "A", Idle));
    }

    [Fact]
    public void AShortGlanceDoesNothing()
    {
        var d = new SwitchDecider(new SwitchConfig(Dwell: 0.2));
        d.Step(0.00, Looking("B"), "A", Idle);
        d.Step(0.08, Looking("B"), "A", Idle);
        Assert.Equal(Decision.Hold(HoldReason.AlreadyThere), d.Step(0.13, Looking("A"), "A", Idle));
        Assert.Null(d.PendingScreen);
        // Looking over again starts a new dwell.
        Assert.Equal(Decision.Hold(HoldReason.Dwelling), d.Step(0.25, Looking("B"), "A", Idle));
    }

    [Fact]
    public void TheBezelIsIgnored()
    {
        var d = new SwitchDecider();
        for (var i = 0; i < 20; i++)
        {
            var r = d.Step(i * 0.05, Looking("B", separation: 0.5), "A", Idle);
            Assert.Equal(Decision.Hold(HoldReason.Uncertain), r);
        }
    }

    [Fact]
    public void ABlinkDoesNotRestartTheDwell()
    {
        var d = new SwitchDecider(new SwitchConfig(Dwell: 0.2, GapTolerance: 0.25));
        d.Step(0.00, Looking("B"), "A", Idle);
        Assert.Equal(Decision.Hold(HoldReason.NoFace), d.Step(0.10, null, "A", Idle));
        Assert.Equal(Decision.Jump("B"), d.Step(0.22, Looking("B"), "A", Idle));
    }

    [Fact]
    public void ALongGapForgetsTheLook()
    {
        var d = new SwitchDecider(new SwitchConfig(Dwell: 0.2, GapTolerance: 0.25));
        d.Step(0.0, Looking("B"), "A", Idle);
        d.Step(0.5, null, "A", Idle);
        Assert.Null(d.PendingScreen);
        Assert.Equal(Decision.Hold(HoldReason.Dwelling), d.Step(0.55, Looking("B"), "A", Idle));
    }

    [Fact]
    public void LookingAwayNeverJumps()
    {
        var d = new SwitchDecider();
        for (var i = 0; i < 40; i++)
        {
            var r = d.Step(i * 0.05, Looking("B", away: true), "A", Idle);
            Assert.Equal(Decision.Hold(HoldReason.LookingAway), r);
        }
        var relaxed = new SwitchDecider(new SwitchConfig(Dwell: 0.1, RespectLookAway: false));
        relaxed.Step(0, Looking("B", away: true), "A", Idle);
        Assert.Equal(Decision.Jump("B"), relaxed.Step(0.1, Looking("B", away: true), "A", Idle));
    }

    [Fact]
    public void TheMouseAlwaysWins()
    {
        var d = new SwitchDecider(new SwitchConfig(Dwell: 0.1, MouseGrace: 1.0));
        var busy = new HandActivity(SecondsSinceMouseMove: 0.3);
        d.Step(0.0, Looking("B"), "A", busy);
        Assert.Equal(Decision.Hold(HoldReason.MouseInUse), d.Step(0.2, Looking("B"), "A", busy));
        // Still looking once the hand has let go: the jump follows.
        Assert.Equal(
            Decision.Jump("B"),
            d.Step(1.4, Looking("B"), "A", new HandActivity(SecondsSinceMouseMove: 1.2)));
    }

    [Fact]
    public void NoJumpDuringADrag()
    {
        var d = new SwitchDecider(new SwitchConfig(Dwell: 0.1));
        var dragging = new HandActivity(MouseButtonDown: true);
        d.Step(0.0, Looking("B"), "A", dragging);
        Assert.Equal(Decision.Hold(HoldReason.Dragging), d.Step(0.3, Looking("B"), "A", dragging));
    }

    [Fact]
    public void TypingGraceOnlyWhenAskedFor()
    {
        var typing = new HandActivity(SecondsSinceKey: 0.5);
        var off = new SwitchDecider(new SwitchConfig(Dwell: 0.1, TypingGrace: 0));
        off.Step(0.0, Looking("B"), "A", typing);
        Assert.Equal(Decision.Jump("B"), off.Step(0.1, Looking("B"), "A", typing));
        var on = new SwitchDecider(new SwitchConfig(Dwell: 0.1, TypingGrace: 2.0));
        on.Step(0.0, Looking("B"), "A", typing);
        Assert.Equal(Decision.Hold(HoldReason.Typing), on.Step(0.1, Looking("B"), "A", typing));
    }

    [Fact]
    public void CooldownStopsPingPong()
    {
        var d = new SwitchDecider(new SwitchConfig(Dwell: 0.1, Cooldown: 0.6));
        d.Step(0.0, Looking("B"), "A", Idle);
        Assert.Equal(Decision.Jump("B"), d.Step(0.1, Looking("B"), "A", Idle));
        d.Step(0.15, Looking("A"), "B", Idle);
        Assert.Equal(Decision.Hold(HoldReason.CoolingDown), d.Step(0.3, Looking("A"), "B", Idle));
        Assert.Equal(Decision.Jump("A"), d.Step(0.75, Looking("A"), "B", Idle));
    }

    [Fact]
    public void CarryingOnToAThirdScreenIsNotDelayed()
    {
        var d = new SwitchDecider(new SwitchConfig(Dwell: 0.1, Cooldown: 0.6));
        d.Step(0.0, Looking("B"), "A", Idle);
        Assert.Equal(Decision.Jump("B"), d.Step(0.1, Looking("B"), "A", Idle));
        var c = new Classification("C", 0.5, "B", 9, 8.5, OnScreen: true, Away: false);
        d.Step(0.15, c, "B", Idle);
        Assert.Equal(Decision.Jump("C"), d.Step(0.25, c, "B", Idle));
    }

    [Fact]
    public void OffScreenFramesNeverSupportAJump()
    {
        var d = new SwitchDecider(new SwitchConfig(Dwell: 0.1));
        for (var i = 0; i < 20; i++)
        {
            var r = d.Step(i * 0.05, Looking("B", onScreen: false), "A", Idle);
            Assert.Equal(Decision.Hold(HoldReason.Uncertain), r);
        }
    }

    [Fact]
    public void ChangingTargetRestartsTheDwell()
    {
        var d = new SwitchDecider(new SwitchConfig(Dwell: 0.2));
        d.Step(0.00, Looking("B"), "A", Idle);
        var c = new Classification("C", 0.5, "B", 9, 8.5, OnScreen: true, Away: false);
        Assert.Equal(Decision.Hold(HoldReason.Dwelling), d.Step(0.15, c, "A", Idle));
        Assert.Equal(Decision.Hold(HoldReason.Dwelling), d.Step(0.30, c, "A", Idle));
        Assert.Equal(Decision.Jump("C"), d.Step(0.36, c, "A", Idle));
    }
}

public class CursorMemoryTests
{
    [Fact]
    public void ReturnsToTheLastPositionOnEachScreen()
    {
        var layout = TwoScreens();
        var memory = new CursorMemory();
        memory.Note(new ScreenPoint(250, 600), layout);
        memory.Note(new ScreenPoint(1700, 100), layout);
        Assert.Equal(new ScreenPoint(250, 600), memory.LandingPointOn(layout.Screens[0], JumpTarget.LastPosition));
        Assert.Equal(new ScreenPoint(1700, 100), memory.LandingPointOn(layout.Screens[1], JumpTarget.LastPosition));
        Assert.Equal(new ScreenPoint(500, 400), memory.LandingPointOn(layout.Screens[0], JumpTarget.Center));
    }

    [Fact]
    public void FirstVisitLandsInTheCentre()
    {
        var layout = TwoScreens();
        var memory = new CursorMemory();
        Assert.Equal(new ScreenPoint(1500, 400), memory.LandingPointOn(layout.Screens[1], JumpTarget.LastPosition));
    }

    [Fact]
    public void AnEdgePositionIsPulledInside()
    {
        var layout = TwoScreens();
        var memory = new CursorMemory();
        memory.Note(new ScreenPoint(0, 0), layout);
        var p = memory.LandingPointOn(layout.Screens[0], JumpTarget.LastPosition);
        Assert.Equal(new ScreenPoint(6, 6), p);
    }

    [Fact]
    public void PositionFollowsAScreenThatMoved()
    {
        var layout = TwoScreens();
        var memory = new CursorMemory();
        memory.Note(new ScreenPoint(1500, 400), layout);
        layout = layout.With(1, s => s with { Frame = new ScreenRect(-1000, 0, 1000, 800) });
        Assert.Equal(new ScreenPoint(-500, 400), memory.LandingPointOn(layout.Screens[1], JumpTarget.LastPosition));
    }
}

public class SettingsTests
{
    [Fact]
    public void MissingAndUnknownKeysFallBackToDefaults()
    {
        var json = """{"enabled": false, "responsiveness": "relaxed", "somethingNew": 42}""";
        var s = LookLeapJson.DecodeSettings(json);
        Assert.False(s.Enabled);
        Assert.Equal(Responsiveness.Relaxed, s.Responsiveness);
        Assert.Equal(JumpTarget.LastPosition, s.JumpTarget);
        Assert.True(s.ShowJumpHighlight);
    }

    [Fact]
    public void BadValuesFallBackToDefaults()
    {
        var json = """{"responsiveness": "warp-speed", "mouseGrace": 500, "enabled": "yes"}""";
        var s = LookLeapJson.DecodeSettings(json);
        Assert.Equal(Responsiveness.Fast, s.Responsiveness);
        Assert.Equal(10, s.MouseGrace);
        Assert.True(s.Enabled);
    }

    [Fact]
    public void TypingGraceFollowsWindowFocus()
    {
        var s = new LookLeapSettings();
        Assert.Equal(0, s.SwitchConfig.TypingGrace);
        s = s with { FocusWindowAfterJump = true };
        Assert.Equal(2.0, s.SwitchConfig.TypingGrace);
        s = s with { Responsiveness = Responsiveness.Instant };
        Assert.Equal(0.1, s.SwitchConfig.Dwell);
        s = s with { Sensitivity = Sensitivity.Careful };
        Assert.Equal(2.5, s.SwitchConfig.MinSeparation);
    }
}

public class StateFileTests
{
    private static string TemporaryPath() =>
        Path.Combine(Path.GetTempPath(), $"lookleap-tests-{Guid.NewGuid()}", "state.json");

    private static void Remove(string path)
    {
        var folder = Path.GetDirectoryName(path)!;
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
    }

    [Fact]
    public void RoundTrip()
    {
        var path = TemporaryPath();
        try
        {
            var state = new StoredState();
            state.Settings = state.Settings with { Responsiveness = Responsiveness.Balanced, CameraID = "cam-1" };
            var quality = new CalibrationQuality(
                0.98, new Dictionary<string, double> { ["A"] = 1, ["B"] = 0.96 }, "head");
            state.Save(new CalibrationProfile(
                TwoScreens().Signature, "cam-1", DateTimeOffset.FromUnixTimeSeconds(1_800_000_000),
                SimpleModel(), quality));
            var file = new StateFile(path);
            file.Save(state);
            var loaded = file.Load();
            Assert.Equal(state, loaded);
            Assert.NotNull(loaded.Profile(TwoScreens().Signature, "cam-1"));
            Assert.Null(loaded.Profile(TwoScreens().Signature, "other-camera"));
        }
        finally
        {
            Remove(path);
        }
    }

    /// <summary>
    /// A state file exactly as the Mac app wrote it (only the line breaks are
    /// taken out): two displays calibrated with one dot each, one learned dot.
    /// </summary>
    private const string WrittenByTheMacApp =
        """
        {"profiles":{"cam-1#A@0,0,1000x800|B@1000,0,1000x800":{"cameraID":"cam-1","createdAt":"2027-01-15T08:00:00Z",
        "layoutSignature":"A@0,0,1000x800|B@1000,0,1000x800","model":{"activeFeatures":[0,1],"featureSetName":"head",
        "regions":[{"alongU":[0,0,0,0,0,0],"alongV":[0,0,0,0,0,0],"dots":[[-0.3,0,0,0,0,0]],"isPatch":false,
        "origin":[0,0,0,0,0,0],"screenID":"A"},{"alongU":[0,0,0,0,0,0],"alongV":[0,0,0,0,0,0],
        "dots":[[0.3,0.1,0,0,0,0],[0.31,0.09,0,0,0,0]],"isPatch":false,"origin":[0,0,0,0,0,0],"screenID":"B"}],
        "scale":[0.02,0.02,0.02,0.02,0.02,0.02],"targets":[{"count":20,"learned":false,"mean":[-0.3,0,0,0,0,0],
        "screenID":"A","u":0.5,"v":0.5,"variance":[0.0004,0.0004,0,0,0,0]},{"count":20,"learned":false,
        "mean":[0.3,0.1,0,0,0,0],"screenID":"B","u":0.5,"v":0.5,"variance":[0.0004,0.0004,0,0,0,0]},{"count":1,
        "learned":true,"mean":[0.31,0.09,0,0,0,0],"screenID":"B","u":0.25,"v":0.75,
        "variance":[0.0004,0.0004,0.0004,0.0004,0.0004,0.0004]}],"typicalSpan":0.7071067811865481},
        "quality":{"accuracy":0.98,"featureSet":"head","grade":"excellent","perScreen":{"A":1,"B":0.96}},"version":1}},
        "settings":{"blinkScroll":false,"cameraID":"cam-1","checkForUpdates":true,"enabled":true,"focusWindowAfterJump":false,"followInside":false,
        "hotkeyEnabled":true,"ignoreLookingAway":true,"jumpTarget":"lastPosition","learnFromMouse":false,
        "mouseGrace":1.5,"pauseOnBattery":false,"responsiveness":"balanced","sensitivity":"normal",
        "sendWindowHotkey":false,"showJumpHighlight":true,"warpOnTouch":false}}
        """;

    /// <summary>What <see cref="WrittenByTheMacApp"/> holds, built here.</summary>
    private static StoredState WhatTheMacAppWrote()
    {
        var a = new TargetStats("A", 0.5, 0.5, [-0.3, 0, 0, 0, 0, 0], [0.0004, 0.0004, 0, 0, 0, 0], 20);
        var b = new TargetStats("B", 0.5, 0.5, [0.3, 0.1, 0, 0, 0, 0], [0.0004, 0.0004, 0, 0, 0, 0], 20);
        var model = GazeModel.Fit([a, b], FeatureSet.Candidates[0])!
            .AddingLearnedDot([0.31, 0.09, 0, 0, 0, 0], "B", 0.25, 0.75)!;
        var state = new StoredState(new LookLeapSettings
        {
            Responsiveness = Responsiveness.Balanced, CameraID = "cam-1", LearnFromMouse = false, MouseGrace = 1.5,
        });
        state.Save(new CalibrationProfile(
            "A@0,0,1000x800|B@1000,0,1000x800", "cam-1", DateTimeOffset.FromUnixTimeSeconds(1_800_000_000), model,
            new CalibrationQuality(0.98, new Dictionary<string, double> { ["A"] = 1, ["B"] = 0.96 }, "head")));
        return state;
    }

    [Fact]
    public void ReadsAStateFileWrittenByTheMacApp()
    {
        var loaded = LookLeapJson.DecodeStoredState(WrittenByTheMacApp);
        Assert.Equal(WhatTheMacAppWrote(), loaded);
        // And writes the same content back: the same names, the same values.
        var written = System.Text.Json.Nodes.JsonNode.Parse(LookLeapJson.Encode(loaded));
        var original = System.Text.Json.Nodes.JsonNode.Parse(WrittenByTheMacApp);
        Assert.True(System.Text.Json.Nodes.JsonNode.DeepEquals(original, written));
    }

    [Fact]
    public void OneProfileThatCannotBeReadMeansNoProfilesButTheSettingsStay()
    {
        // The calibration has lost its model: a calibration with a piece
        // missing is worse than none.
        var damaged = WrittenByTheMacApp.Replace("\"model\":", "\"lost\":");
        var loaded = LookLeapJson.DecodeStoredState(damaged);
        Assert.Empty(loaded.Profiles);
        Assert.Equal(WhatTheMacAppWrote().Settings, loaded.Settings);

        // A grade this version does not know, a date that is not a date.
        Assert.Empty(LookLeapJson.DecodeStoredState(WrittenByTheMacApp.Replace("excellent", "superb")).Profiles);
        Assert.Empty(LookLeapJson.DecodeStoredState(WrittenByTheMacApp.Replace("2027-01-15T08:00:00Z", "yesterday")).Profiles);
    }

    [Fact]
    public void SettingsThatCannotBeReadAreTheDefaultsButTheProfilesStay()
    {
        var start = WrittenByTheMacApp.IndexOf("\"settings\":", StringComparison.Ordinal);
        var loaded = LookLeapJson.DecodeStoredState(WrittenByTheMacApp[..start] + "\"settings\":[1,2,3]}");
        Assert.Equal(new LookLeapSettings(), loaded.Settings);
        Assert.Equal(WhatTheMacAppWrote().Profiles, loaded.Profiles);

        // Nothing but an empty object: everything at its default.
        Assert.Equal(new StoredState(), LookLeapJson.DecodeStoredState("{}"));
    }

    [Fact]
    public void ADamagedFileGivesDefaults()
    {
        var path = TemporaryPath();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "{ not json", Encoding.UTF8);
            Assert.Equal(new StoredState(), new StateFile(path).Load());
            Assert.Equal(new StoredState(), new StateFile(TemporaryPath()).Load());
        }
        finally
        {
            Remove(path);
        }
    }
}

public class EngineTests
{
    private static FaceSample Sample(double yaw, double t) => new(t, Yaw(yaw));

    [Fact]
    public void OneScreenMeansNothingToDo()
    {
        var engine = new LookLeapEngine();
        var layout = new ScreenLayout([TwoScreens().Screens[0]]);
        var output = engine.Step(null, 0, new EngineContext(layout, new ScreenPoint(1, 1)));
        Assert.Equal(TrackingStatus.SingleScreen, output.Status);
        Assert.Null(output.Jump);
    }

    [Fact]
    public void NoCalibrationOrAnotherArrangementAsksForCalibration()
    {
        var layout = TwoScreens();
        var engine = new LookLeapEngine();
        var env = new EngineContext(layout, new ScreenPoint(10, 10));
        Assert.Equal(TrackingStatus.NeedsCalibration, engine.Step(Sample(0.3, 0), 0, env).Status);
        engine.UpdateProfile(Profile(layout));
        Assert.Equal(TrackingStatus.Tracking, engine.Step(Sample(0.3, 0), 0, env).Status);
        var rearranged = layout.With(1, s => s with { Frame = s.Frame with { Y = 300 } });
        var output = engine.Step(Sample(0.3, 0.1), 0.1, new EngineContext(rearranged, new ScreenPoint(10, 10)));
        Assert.Equal(TrackingStatus.NeedsCalibration, output.Status);
        Assert.Null(output.Jump);
    }

    [Fact]
    public void JumpsAfterTheDwellAndComesBackToWhereTheCursorWas()
    {
        var layout = TwoScreens();
        var engine = new LookLeapEngine(profile: Profile(layout));
        var cursor = new ScreenPoint(123, 456);
        var t = 0.0;
        var jumps = new List<(string ScreenID, ScreenPoint Point)>();
        void Run(double yaw, double seconds)
        {
            var end = t + seconds;
            while (t < end)
            {
                var output = engine.Step(Sample(yaw, t), t, new EngineContext(layout, cursor));
                if (output.Jump is { } j)
                {
                    jumps.Add(j);
                    cursor = j.Point;
                }
                t += output.NextInterval;
            }
        }
        Run(-0.3, 1);
        Assert.Empty(jumps);  // looking at the cursor's own screen moves nothing
        Run(0.3, 1.5);
        Assert.Single(jumps);
        Assert.Equal("B", jumps[0].ScreenID);
        Assert.Equal(new ScreenPoint(1500, 400), jumps[0].Point);  // first visit lands in the centre
        Run(-0.3, 1.5);
        Assert.Equal(2, jumps.Count);
        Assert.Equal("A", jumps[1].ScreenID);
        Assert.Equal(new ScreenPoint(123, 456), jumps[1].Point);  // back where the cursor was left
    }

    [Fact]
    public void NoFaceReportsNoFaceAndSlowsDown()
    {
        var layout = TwoScreens();
        var engine = new LookLeapEngine(profile: Profile(layout));
        var env = new EngineContext(layout, new ScreenPoint(10, 10));
        engine.Step(Sample(-0.3, 0), 0, env);
        var soon = engine.Step(null, 1, env);
        Assert.Equal(TrackingStatus.NoFace, soon.Status);
        Assert.Equal(engine.IdleInterval, soon.NextInterval);
        var later = engine.Step(null, 6, env);
        Assert.Equal(LookLeapEngine.AbsentInterval, later.NextInterval);
    }

    [Fact]
    public void AnalysisSpeedsUpWhileALookIsPending()
    {
        var layout = TwoScreens();
        var engine = new LookLeapEngine(profile: Profile(layout));
        var env = new EngineContext(layout, new ScreenPoint(10, 10));
        Assert.Equal(engine.IdleInterval, engine.Step(Sample(-0.3, 0), 0, env).NextInterval);
        var output = engine.Step(Sample(0.3, 0.1), 0.1, env);
        Assert.Equal("B", output.PendingScreen);
        Assert.Equal(LookLeapEngine.ActiveInterval, output.NextInterval);
    }
}
