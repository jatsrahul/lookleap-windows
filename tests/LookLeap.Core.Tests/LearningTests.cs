using System.Text.Json.Nodes;
using static LookLeap.Core.Tests.TestDesk;

namespace LookLeap.Core.Tests;

// Jump statistics and learning from the mouse. Both are read off the same
// thing: where the cursor is from one engine step to the next.

/// <summary>
/// An engine driven by hand in steps of an eighth of a second. An eighth is
/// exact in binary, so "exactly 3.0 s later" means exactly that.
/// </summary>
internal sealed class Bench
{
    public const double Tick = 0.125;

    public static readonly ScreenPoint OnA = new(100, 100);
    public static readonly ScreenPoint OnB = new(1500, 400);
    /// <summary>Looking at the middle of each screen.</summary>
    public const double AtA = -0.3;
    public const double AtB = 0.3;
    /// <summary>A hand that is using the mouse. It also keeps the engine from jumping.</summary>
    public static readonly HandActivity Busy = new(SecondsSinceMouseMove: 0.5);

    public readonly LookLeapEngine Engine;
    public ScreenLayout Layout = TwoScreens();
    public ScreenPoint Cursor = OnA;
    public double T;
    /// <summary>False pretends the app could not move the cursor.</summary>
    public bool CarriesOutJumps = true;

    public Bench(LookLeapSettings? settings = null)
        : this(Profile(TwoScreens()), settings)
    {
    }

    public Bench(CalibrationProfile? profile, LookLeapSettings? settings = null)
    {
        Engine = new LookLeapEngine(settings, profile);
    }

    /// <summary>One step. A null <paramref name="yaw"/> means the camera sees no face.</summary>
    public EngineOutput Step(double? yaw, HandActivity? hand = null)
    {
        var sample = yaw is { } value ? new FaceSample(T, Yaw(value)) : null;
        var output = Engine.Step(sample, T, new EngineContext(Layout, Cursor, hand));
        if (output.Jump is { } jump && CarriesOutJumps) Cursor = jump.Point;
        T += Tick;
        return output;
    }

    public List<EngineOutput> Run(double? yaw, double seconds, HandActivity? hand = null)
    {
        var outputs = new List<EngineOutput>();
        var steps = (int)Math.Round(seconds / Tick, MidpointRounding.AwayFromZero);
        for (var i = 0; i < steps; i++) outputs.Add(Step(yaw, hand));
        return outputs;
    }

    /// <summary>
    /// Looks at B with idle hands until the engine moves the cursor there.
    /// Returns the time of the jump.
    /// </summary>
    public double JumpToB()
    {
        for (var i = 0; i < 8; i++)
        {
            var time = T;
            if (Step(AtB).Jump is not null) return time;
        }
        Assert.Fail("the engine should have jumped");
        return T;
    }

    /// <summary>
    /// The user carries the cursor to <paramref name="point"/> by hand; then
    /// <paramref name="seconds"/> pass. <paramref name="frame"/> says what the camera
    /// and the hands report at each step, given the seconds since the crossing.
    /// Returns, for every step in which a dot was learned, the seconds since the crossing.
    /// </summary>
    public List<double> Cross(
        ScreenPoint point, double seconds = 3.5, Func<double, (double? Yaw, HandActivity Hand)>? frame = null)
    {
        frame ??= _ => (AtB, Busy);
        Cursor = point;
        var learned = new List<double>();
        var steps = (int)Math.Round(seconds / Tick, MidpointRounding.AwayFromZero);
        for (var i = 0; i <= steps; i++)
        {
            var age = i * Tick;
            var (yaw, hand) = frame(age);
            if (Step(yaw, hand).LearnedProfile is not null) learned.Add(age);
        }
        return learned;
    }
}

public class JumpStatsTests
{
    private const double AtA = Bench.AtA;
    private const double AtB = Bench.AtB;
    private static readonly HandActivity Busy = Bench.Busy;

    [Fact]
    public void EveryJumpIsCountedAndIsNotAManualCrossing()
    {
        var bench = new Bench();
        bench.JumpToB();
        Assert.Equal(1, bench.Engine.Stats.Jumps);
        bench.Run(AtA, 2);
        Assert.Equal(2, bench.Engine.Stats.Jumps);  // and back again once the cooldown is over
        bench.Run(AtA, 1);
        Assert.Equal(0, bench.Engine.Stats.ManualCrossings);  // the engine moved the cursor both times
    }

    [Fact]
    public void CarryingTheCursorAcrossByHandIsAManualCrossing()
    {
        var bench = new Bench();
        bench.Run(AtA, 0.5, Busy);
        bench.Cursor = Bench.OnB;
        bench.Run(AtB, 0.5, Busy);
        Assert.Equal(1, bench.Engine.Stats.ManualCrossings);
        bench.Cursor = Bench.OnA;
        bench.Run(AtA, 0.5, Busy);
        Assert.Equal(2, bench.Engine.Stats.ManualCrossings);
        Assert.Equal(0, bench.Engine.Stats.Jumps);
    }

    [Fact]
    public void AJumpTheAppDidNotCarryOutDoesNotExcuseALaterCrossing()
    {
        var bench = new Bench { CarriesOutJumps = false };
        bench.JumpToB();
        bench.Run(AtB, 0.25, Busy);
        Assert.Equal(0, bench.Engine.Stats.ManualCrossings);  // the cursor has not moved
        // Now the user takes it there. The jump was several steps ago.
        bench.Cursor = Bench.OnB;
        bench.Step(AtB, Busy);
        Assert.Equal(1, bench.Engine.Stats.ManualCrossings);
    }

    [Fact]
    public void AJumpTakenStraightBackByHandIsUndone()
    {
        var bench = new Bench();
        var jumped = bench.JumpToB();
        bench.Run(AtB, jumped + 1 - bench.T);
        bench.Cursor = Bench.OnA;
        bench.Step(AtA, Busy);
        Assert.Equal(1, bench.Engine.Stats.Undone);
        Assert.Equal(1, bench.Engine.Stats.ManualCrossings);
        // Once only, and an undone jump is never confirmed later.
        bench.Run(AtA, 4, Busy);
        Assert.Equal(new JumpStats(Jumps: 1, Undone: 1, ManualCrossings: 1), bench.Engine.Stats);
    }

    [Fact]
    public void ThreeSecondsIsTheLimitForUndoing()
    {
        // Exactly three seconds after the jump still counts.
        var bench = new Bench();
        var jumped = bench.JumpToB();
        bench.Run(AtB, jumped + 3 - bench.T);
        Assert.Equal(jumped + 3, bench.T);
        bench.Cursor = Bench.OnA;
        bench.Step(AtA, Busy);
        Assert.Equal(1, bench.Engine.Stats.Undone);
        Assert.Equal(0, bench.Engine.Stats.Confirmed);

        // One step later the jump has already been kept.
        bench = new Bench();
        jumped = bench.JumpToB();
        bench.Run(AtB, jumped + 3.125 - bench.T);
        bench.Cursor = Bench.OnA;
        bench.Step(AtA, Busy);
        Assert.Equal(0, bench.Engine.Stats.Undone);
        Assert.Equal(1, bench.Engine.Stats.Confirmed);
        Assert.Equal(1, bench.Engine.Stats.ManualCrossings);
    }

    [Fact]
    public void AJumpIsConfirmedWhenTheCursorIsStillThereAfterThreeSeconds()
    {
        var bench = new Bench();
        var jumped = bench.JumpToB();
        bench.Run(AtB, jumped + 3 - bench.T);
        Assert.Equal(0, bench.Engine.Stats.Confirmed);  // not yet: 2.875 s
        bench.Step(AtB);
        Assert.Equal(1, bench.Engine.Stats.Confirmed);  // at 3.0 s
        bench.Run(AtB, 5);
        Assert.Equal(1, bench.Engine.Stats.Confirmed);  // once only
        Assert.Equal(0, bench.Engine.Stats.Undone);
    }

    [Fact]
    public void AClickOnTheNewDisplayConfirmsTheJumpAtOnce()
    {
        var bench = new Bench();
        bench.JumpToB();
        bench.Run(AtB, 0.5);
        Assert.Equal(0, bench.Engine.Stats.Confirmed);
        bench.Step(AtB, new HandActivity(SecondsSinceMouseMove: 0.1, MouseButtonDown: true));
        Assert.Equal(1, bench.Engine.Stats.Confirmed);
        // Going back by hand afterwards does not turn it into an undone jump.
        bench.Cursor = Bench.OnA;
        bench.Run(AtA, 4, Busy);
        Assert.Equal(1, bench.Engine.Stats.Confirmed);
        Assert.Equal(0, bench.Engine.Stats.Undone);
        Assert.Equal(1, bench.Engine.Stats.ManualCrossings);
    }

    [Fact]
    public void AJumpTheEngineItselfReversedIsNeitherUndoneNorConfirmed()
    {
        var bench = new Bench();
        bench.JumpToB();
        // The user looks back; the engine takes the cursor back.
        bench.Run(AtA, 2);
        Assert.Equal(2, bench.Engine.Stats.Jumps);
        Assert.Equal(0, bench.Engine.Stats.Undone);
        Assert.Equal(0, bench.Engine.Stats.Confirmed);
        bench.Run(AtA, 3);
        Assert.Equal(1, bench.Engine.Stats.Confirmed);  // only the second jump was kept
    }

    [Fact]
    public void ADisplayThatWasMovedIsNotACrossing()
    {
        var bench = new Bench();
        bench.Run(AtA, 0.5);
        // The two displays swap places: the same point now belongs to B.
        bench.Layout = new ScreenLayout(
        [
            new ScreenInfo("B", "Right", new ScreenRect(0, 0, 1000, 800)),
            new ScreenInfo("A", "Left", new ScreenRect(1000, 0, 1000, 800)),
        ]);
        bench.Run(AtA, 0.5);
        Assert.Equal(0, bench.Engine.Stats.ManualCrossings);
        bench.Cursor = Bench.OnB;
        bench.Step(AtA, Busy);
        Assert.Equal(1, bench.Engine.Stats.ManualCrossings);  // moving it afterwards is one
    }

    [Fact]
    public void AJumpIsNotJudgedAfterTheDisplaysChanged()
    {
        var bench = new Bench();
        bench.JumpToB();
        bench.Run(AtB, 1);
        // The left display is moved up a little. The cursor is still on B, but
        // whether it stays there no longer says anything about the jump.
        bench.Layout = bench.Layout.With(0, s => s with { Frame = s.Frame with { Y = -100 } });
        bench.Run(AtB, 4);
        Assert.Equal(new JumpStats(Jumps: 1), bench.Engine.Stats);
    }

    [Fact]
    public void AfterAResetTheCursorMayBeAnywhere()
    {
        var bench = new Bench();
        bench.Run(AtA, 0.5);
        bench.Engine.Reset();
        bench.Cursor = Bench.OnB;
        bench.Run(AtB, 0.5);
        Assert.Equal(0, bench.Engine.Stats.ManualCrossings);
    }

    [Fact]
    public void ResetStatsStartsFromZero()
    {
        var bench = new Bench();
        bench.JumpToB();
        bench.Step(AtB);
        bench.Cursor = Bench.OnA;
        bench.Step(AtA, Busy);
        Assert.Equal(new JumpStats(Jumps: 1, Undone: 1, ManualCrossings: 1), bench.Engine.Stats);
        bench.Engine.ResetStats();
        Assert.Equal(new JumpStats(), bench.Engine.Stats);

        // A jump from before the reset is not counted as kept afterwards.
        bench = new Bench();
        bench.JumpToB();
        bench.Engine.ResetStats();
        bench.Run(AtB, 4);
        Assert.Equal(new JumpStats(), bench.Engine.Stats);
    }

    [Fact]
    public void StatsSurviveJSON()
    {
        var stats = new JumpStats(Jumps: 12, Undone: 1, Confirmed: 10, ManualCrossings: 3);
        Assert.Equal(stats, LookLeapJson.DecodeJumpStats(LookLeapJson.Encode(stats)));
    }
}

public class LearningTests
{
    private const double AtA = Bench.AtA;
    private const double AtB = Bench.AtB;
    private static readonly HandActivity Busy = Bench.Busy;
    private static readonly ScreenPoint OnA = Bench.OnA;
    private static readonly ScreenPoint OnB = Bench.OnB;
    private static readonly List<double> AtTheEnd = [2.5];

    [Fact]
    public void WorkingOnADisplayReachedByHandAddsADot()
    {
        var original = Profile(TwoScreens());
        var bench = new Bench(original);
        bench.Run(0.34, 0.5, Busy);
        // The user looks a little right of where the cursor ends up on B.
        var learned = bench.Cross(new ScreenPoint(1250, 600), frame: _ => (0.34, Busy));
        Assert.Equal(AtTheEnd, learned);  // one dot, in the step that ends the two seconds of gathering

        var now = bench.Engine.Profile!;
        Assert.NotEqual(original, now);
        Assert.Equal(original.LayoutSignature, now.LayoutSignature);
        Assert.Equal(original.Quality, now.Quality);
        Assert.Equal(11, now.Model.Targets.Count);
        Assert.Equal(original.Model.Targets, now.Model.Targets.Take(10));  // calibration dots are kept
        Assert.DoesNotContain(now.Model.Targets.Take(10), t => t.Learned);

        var dot = now.Model.Targets[10];
        Assert.True(dot.Learned);
        Assert.Equal("B", dot.ScreenID);
        Assert.Equal(0.25, dot.U);
        Assert.Equal(0.75, dot.V);
        Assert.Equal(0.34, dot.Mean[0], 1e-9);
        Assert.Equal(0, dot.Mean[1], 1e-9);
        Assert.Equal(1, dot.Count);
        Assert.Equal(original.Model.Scale.Select(s => s * s), dot.Variance);

        // Same noise estimate, same measurements in use, refitted screens.
        Assert.Equal(original.Model.Scale, now.Model.Scale);
        Assert.Equal(original.Model.ActiveFeatures, now.Model.ActiveFeatures);
        Assert.Equal(original.Model.FeatureSetName, now.Model.FeatureSetName);
        Assert.Equal(original.Model.Regions[0], now.Model.Regions[0]);  // the other screen is untouched
        var before = original.Model.Regions[1];
        var after = now.Model.Regions[1];
        Assert.Equal(0.2, before.Origin[0] + 0.25 * before.AlongU[0] + 0.75 * before.AlongV[0], 1e-9);
        // The screen has moved towards what the camera saw.
        Assert.True(after.Origin[0] + 0.25 * after.AlongU[0] + 0.75 * after.AlongV[0] > 0.21);
    }

    [Fact]
    public void TheLearnedProfileIsHandedOutOnlyInTheStepThatLearnedIt()
    {
        var bench = new Bench();
        bench.Run(AtB, 0.5, Busy);
        bench.Cursor = OnB;
        var handedOut = new List<CalibrationProfile>();
        for (var i = 0; i < 40; i++)
        {
            if (bench.Step(AtB, Busy).LearnedProfile is { } p)
            {
                handedOut.Add(p);
                Assert.Equal(p, bench.Engine.Profile);  // the engine uses it from now on
            }
        }
        Assert.Single(handedOut);
    }

    [Fact]
    public void NothingIsLearnedWhenSwitchedOff()
    {
        var original = Profile(TwoScreens());
        var bench = new Bench(original, new LookLeapSettings { LearnFromMouse = false });
        bench.Run(AtB, 0.5, Busy);
        Assert.Empty(bench.Cross(OnB));
        Assert.Equal(original, bench.Engine.Profile);
        Assert.Equal(1, bench.Engine.Stats.ManualCrossings);  // the statistics do not depend on the switch
    }

    [Fact]
    public void SwitchingOffHalfWayDropsWhatWasGathered()
    {
        var bench = new Bench();
        bench.Run(AtB, 0.5, Busy);
        bench.Cursor = OnB;
        bench.Run(AtB, 1.5, Busy);
        bench.Engine.UpdateSettings(new LookLeapSettings { LearnFromMouse = false });
        bench.Step(AtB, Busy);
        bench.Engine.UpdateSettings(new LookLeapSettings());
        Assert.All(bench.Run(AtB, 3, Busy), output => Assert.Null(output.LearnedProfile));
    }

    [Fact]
    public void NothingIsLearnedWithoutACalibrationForTheseDisplays()
    {
        var elsewhere = TwoScreens().With(1, s => s with { Frame = s.Frame with { Y = 300 } });
        var other = Profile(elsewhere);
        var bench = new Bench(other);
        Assert.Equal(TrackingStatus.NeedsCalibration, bench.Step(AtB, Busy).Status);
        Assert.Empty(bench.Cross(OnB));
        Assert.Equal(other, bench.Engine.Profile);

        // A crossing made before the calibration was loaded does not count.
        bench = new Bench(profile: null);
        bench.Run(AtB, 0.5, Busy);
        bench.Cursor = OnB;
        bench.Run(AtB, 0.5, Busy);
        bench.Engine.UpdateProfile(Profile(TwoScreens()));
        Assert.All(bench.Run(AtB, 4, Busy), output => Assert.Null(output.LearnedProfile));
    }

    [Fact]
    public void MeasurementsCountFromHalfASecondToTwoAndAHalfSeconds()
    {
        // A face only before and after the two seconds: nothing to learn from.
        var bench = new Bench();
        bench.Run(AtB, 0.5, Busy);
        Assert.Empty(bench.Cross(OnB, frame: age => (age < 0.5 || age > 2.5 ? AtB : null, Busy)));

        // Both ends belong to the two seconds: these are five frames.
        bench = new Bench();
        bench.Run(AtB, 0.5, Busy);
        double[] five = [0.5, 1.0, 1.5, 2.0, 2.5];
        Assert.Equal(AtTheEnd, bench.Cross(OnB, frame: age => (five.Contains(age) ? AtB : null, Busy)));

        // One of the five just too early: four frames are too few.
        bench = new Bench();
        bench.Run(AtB, 0.5, Busy);
        double[] four = [0.375, 1.0, 1.5, 2.0, 2.5];
        Assert.Empty(bench.Cross(OnB, frame: age => (four.Contains(age) ? AtB : null, Busy)));
    }

    [Fact]
    public void FewerThanFiveFramesAreNotEnough()
    {
        var bench = new Bench();
        bench.Run(AtB, 0.5, Busy);
        Assert.Empty(bench.Cross(OnB, frame: age => (age >= 1.0 && age < 1.5 ? AtB : null, Busy)));  // four frames
        bench = new Bench();
        bench.Run(AtB, 0.5, Busy);
        Assert.Equal(
            AtTheEnd, bench.Cross(OnB, frame: age => (age >= 1.0 && age <= 1.5 ? AtB : null, Busy)));  // five frames
    }

    [Fact]
    public void TheHandsMustHaveBeenAtWorkInTheLastTwoSeconds()
    {
        static List<double> Learned(HandActivity hand)
        {
            var bench = new Bench();
            bench.Run(AtB, 0.5, Busy);
            return bench.Cross(OnB, frame: _ => (AtB, hand));
        }
        Assert.Empty(Learned(new HandActivity(SecondsSinceMouseMove: 5)));  // the mouse was let go long ago
        Assert.Empty(Learned(HandActivity.Idle));
        Assert.Equal(AtTheEnd, Learned(new HandActivity(SecondsSinceMouseMove: 2.0)));
        Assert.Empty(Learned(new HandActivity(SecondsSinceMouseMove: 2.125)));
        Assert.Equal(AtTheEnd, Learned(new HandActivity(SecondsSinceMouseMove: 60, SecondsSinceKey: 0.3)));  // typing counts

        // The hands rest during most of the two seconds: only four frames count.
        var resting = new Bench();
        resting.Run(AtB, 0.5, Busy);
        Assert.Empty(resting.Cross(
            OnB, frame: age => (AtB, age < 1.0 ? Busy : new HandActivity(SecondsSinceMouseMove: 9))));
    }

    [Fact]
    public void LeavingTheDisplayAbandonsTheAttempt()
    {
        var bench = new Bench();
        bench.Run(AtB, 0.5, Busy);
        var crossed = bench.T;
        bench.Cursor = OnB;
        bench.Run(AtB, 1, Busy);
        // Back to A for half a second, then to B again.
        bench.Cursor = OnA;
        bench.Run(AtB, 0.5, Busy);
        var crossedAgain = bench.T;
        bench.Cursor = OnB;
        var learnedAt = new List<double>();
        for (var i = 0; i < 32; i++)
        {
            var time = bench.T;
            if (bench.Step(AtB, Busy).LearnedProfile is not null) learnedAt.Add(time);
        }
        Assert.Equal(crossed + 1.5, crossedAgain);
        // Counted from the second crossing; nothing from the first.
        Assert.Equal([crossedAgain + 2.5], learnedAt);
        Assert.Equal(11, bench.Engine.Profile?.Model.Targets.Count);
    }

    [Fact]
    public void TheCursorOnOneDisplayWhileWatchingTheOtherIsNotLearned()
    {
        var original = Profile(TwoScreens());
        var bench = new Bench(original);
        bench.Run(AtA, 0.5, Busy);
        // The mouse goes to B; the eyes stay on the film on A.
        Assert.Empty(bench.Cross(OnB, frame: _ => (AtA, Busy)));
        Assert.Equal(original, bench.Engine.Profile);
    }

    [Fact]
    public void TheMeasurementsMustLieWithinAThirdOfTheScreenFromIt()
    {
        static List<double> Learned(double yaw)
        {
            var bench = new Bench();
            bench.Run(yaw, 0.5, Busy);
            return bench.Cross(OnB, frame: _ => (yaw, Busy));
        }
        // B ends at yaw 0.5. It is 25 noise units across the diagonal, so the
        // limit is 0.35 x 25 = 8.75 units, which is 0.175 of yaw.
        var model = SimpleModel();
        Assert.Equal(25, model.SpanOf(model.Regions[1]), 1e-9);
        Assert.Equal(AtTheEnd, Learned(0.66));  // 8 units past the edge
        Assert.Empty(Learned(0.69));  // 9.5 units past the edge
    }

    [Fact]
    public void AtMostThirtyLearnedDotsPerDisplayAndTheOldestGoFirst()
    {
        var model = SimpleModel();
        // Thirty learned dots on B, marked by their height on the screen, and one on A.
        for (var i = 0; i < 30; i++)
        {
            var v = i / 100.0;
            model = model.AddingLearnedDot(Seen("B", 0.5, v), "B", 0.5, v)!;
        }
        model = model.AddingLearnedDot(Seen("A", 0.5, 0.5), "A", 0.5, 0.5)!;
        Assert.Equal(41, model.Targets.Count);

        var bench = new Bench(Profile(TwoScreens(), model));
        bench.Run(AtB, 0.5, Busy);
        Assert.Equal(AtTheEnd, bench.Cross(OnB));

        var targets = bench.Engine.Profile!.Model.Targets;
        Assert.Equal(41, targets.Count);
        Assert.Equal(10, targets.Count(t => !t.Learned));  // calibration dots are never dropped
        var learnedOnB = targets.Where(t => t.Learned && t.ScreenID == "B").ToArray();
        Assert.Equal(30, learnedOnB.Length);
        Assert.Equal(0.01, learnedOnB[0].V);  // the oldest, at height 0.00, has gone
        Assert.Equal(0.5, learnedOnB[^1].V);  // the newest is last
        Assert.Single(targets, t => t.Learned && t.ScreenID == "A");  // other displays keep theirs
    }

    [Fact]
    public void ARefitThatFailsKeepsTheOldModel()
    {
        // A damaged profile: the dots of B are missing, so after one more dot
        // on A all dots sit on one display and nothing can be fitted to them.
        var whole = SimpleModel();
        var model = new GazeModel(
            whole.Targets.Where(t => t.ScreenID != "B").ToArray(), whole.Regions, whole.ActiveFeatures,
            whole.Scale, whole.FeatureSetName, whole.TypicalSpan);
        Assert.Null(model.AddingLearnedDot(Seen("A", 0.5, 0.5), "A", 0.5, 0.5));

        var damaged = Profile(TwoScreens(), model);
        var bench = new Bench(damaged) { Cursor = OnB };
        bench.Run(AtA, 0.5, Busy);
        Assert.Empty(bench.Cross(OnA, frame: _ => (AtA, Busy)));
        Assert.Equal(damaged, bench.Engine.Profile);
    }

    [Fact]
    public void AMeasurementTheCalibrationLeftOutStaysOut()
    {
        // Head pose in coarse steps: the calibration uses the nose only.
        var desk = Desk.TwoSideBySide with { PoseStep = 0.6 };
        var fit = DeskSimulator.Calibrate(desk, new SeededRNG(11));
        Assert.True(fit.IsSuccess, "calibration failed");
        var model = fit.Model;
        Assert.DoesNotContain((int)GazeFeature.Yaw, model.ActiveFeatures);
        // Learned dots must not water down "most dots never wobbled" until the
        // stepped pose counts as a real measurement again.
        for (var i = 0; i < 12; i++)
        {
            model = model.AddingLearnedDot(model.Targets[0].Mean, model.Targets[0].ScreenID, 0.5, 0.5)!;
        }
        Assert.Equal(fit.Model.ActiveFeatures, model.ActiveFeatures);
        Assert.Equal(fit.Model.FeatureSetName, model.FeatureSetName);
        Assert.Equal(fit.Model.Scale, model.Scale);
    }

    [Fact]
    public void NothingIsLearnedWithinThreeSecondsOfAJump()
    {
        // The engine jumps to B; the user takes the cursor back to A by hand
        // `after` seconds later and works there.
        static (List<double> Ages, JumpStats Stats) Learned(double after)
        {
            var bench = new Bench();
            var jumped = bench.JumpToB();
            bench.Run(AtB, jumped + after - bench.T);
            var ages = bench.Cross(OnA, frame: _ => (AtA, Busy));
            return (ages, bench.Engine.Stats);
        }
        Assert.Empty(Learned(1).Ages);
        Assert.Equal(1, Learned(1).Stats.Undone);
        Assert.Empty(Learned(3).Ages);  // three seconds exactly is still too soon
        Assert.Equal(AtTheEnd, Learned(3.125).Ages);
        Assert.Equal(0, Learned(3.125).Stats.Undone);
    }

    [Fact]
    public void AJumpEndsTheGathering()
    {
        var bench = new Bench();
        bench.Run(AtB, 0.5, Busy);
        bench.Cursor = OnB;
        bench.Run(AtB, 1, Busy);
        // The user lets go of the mouse and looks back at A: the engine jumps.
        var outputs = bench.Run(AtA, 4);
        Assert.Equal(1, bench.Engine.Stats.Jumps);
        Assert.All(outputs, output => Assert.Null(output.LearnedProfile));
    }

    [Fact]
    public void NothingIsLearnedWhileAMouseButtonIsDown()
    {
        var drag = new HandActivity(SecondsSinceMouseMove: 0.5, MouseButtonDown: true);

        // Something is dragged across: no attempt starts.
        var bench = new Bench();
        bench.Run(AtB, 0.5, Busy);
        Assert.Empty(bench.Cross(OnB, frame: age => (AtB, age == 0 ? drag : Busy)));

        // Frames with the button down are left out. The button is up at the
        // crossing, for four frames of the two seconds and at the end: too few.
        bench = new Bench();
        bench.Run(AtB, 0.5, Busy);
        double[] four = [0, 1.0, 1.125, 1.25, 2.5];
        Assert.Empty(bench.Cross(OnB, frame: age => (AtB, four.Contains(age) ? Busy : drag)));
        // One frame more with the button up is enough.
        bench = new Bench();
        bench.Run(AtB, 0.5, Busy);
        double[] five = [.. four, 1.375];
        Assert.Equal(AtTheEnd, bench.Cross(OnB, frame: age => (AtB, five.Contains(age) ? Busy : drag)));

        // The button is down at the moment of deciding.
        bench = new Bench();
        bench.Run(AtB, 0.5, Busy);
        Assert.Empty(bench.Cross(OnB, frame: age => (AtB, age == 2.5 ? drag : Busy)));

        // A click in between costs one frame and nothing else.
        bench = new Bench();
        bench.Run(AtB, 0.5, Busy);
        Assert.Equal(AtTheEnd, bench.Cross(OnB, frame: age => (AtB, age == 1.0 ? drag : Busy)));
    }

    [Fact]
    public void AtMostOneLearnedDotInTenSeconds()
    {
        // A dot is learned on B; `gap` seconds after it a second attempt, on A, comes to its end.
        static List<double> Second(double gap)
        {
            var bench = new Bench();
            bench.Run(AtB, 0.5, Busy);
            Assert.Equal(AtTheEnd, bench.Cross(OnB, seconds: 2.5));
            var first = bench.T - Bench.Tick;
            bench.Run(AtB, first + gap - 2.5 - bench.T, Busy);
            return bench.Cross(OnA, frame: _ => (AtA, Busy));
        }
        Assert.Empty(Second(4));
        Assert.Empty(Second(9.875));
        Assert.Equal(AtTheEnd, Second(10));
    }

    [Fact]
    public void ProfilesSavedBeforeLearningStillLoad()
    {
        var old = """{"screenID":"A","u":0.5,"v":0.5,"mean":[0,0,0,0,0,0],"variance":[0,0,0,0,0,0],"count":20}""";
        Assert.False(LookLeapJson.DecodeTargetStats(old).Learned);

        // A whole model with the mark removed from every dot, as an older version wrote it.
        var model = SimpleModel();
        var json = JsonNode.Parse(LookLeapJson.Encode(model))!.AsObject();
        foreach (var dot in json["targets"]!.AsArray())
        {
            Assert.True(dot!.AsObject().Remove("learned"));
        }
        Assert.Equal(model, LookLeapJson.DecodeGazeModel(json.ToJsonString()));

        // And the mark survives a round trip.
        var learned = model.AddingLearnedDot(Seen("B", 0.5, 0.5), "B", 0.5, 0.5)!;
        var back = LookLeapJson.DecodeGazeModel(LookLeapJson.Encode(learned));
        Assert.Equal(learned, back);
        Assert.Equal(Enumerable.Repeat(false, 10).Append(true), back.Targets.Select(t => t.Learned));
    }

    [Fact]
    public void TheSettingIsOnByDefaultAndReadTolerantly()
    {
        Assert.True(new LookLeapSettings().LearnFromMouse);
        Assert.True(LookLeapJson.DecodeSettings("{}").LearnFromMouse);
        Assert.False(LookLeapJson.DecodeSettings("""{"learnFromMouse": false}""").LearnFromMouse);
        // A bad value falls back to the default.
        Assert.True(LookLeapJson.DecodeSettings("""{"learnFromMouse": "no"}""").LearnFromMouse);
        var off = new LookLeapSettings { LearnFromMouse = false };
        Assert.Equal(off, LookLeapJson.DecodeSettings(LookLeapJson.Encode(off)));
    }

    [Fact]
    public void WithoutCrossingsByHandTheSwitchChangesNothing()
    {
        var a = new Bench();
        var b = new Bench(new LookLeapSettings { LearnFromMouse = false });
        foreach (var yaw in new[] { AtA, AtB, AtB, AtA, 0.0, AtB, AtA })
        {
            Assert.Equal(a.Run(yaw, 1.5), b.Run(yaw, 1.5));
        }
        Assert.True(a.Engine.Stats.Jumps > 2);
        Assert.Equal(a.Engine.Stats, b.Engine.Stats);
        Assert.Equal(a.Engine.Profile, b.Engine.Profile);
    }
}
