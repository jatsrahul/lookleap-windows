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
    /// <summary>The middle of each screen (OnB below is the middle of B).</summary>
    public static readonly ScreenPoint MidA = new(500, 400);
    public static readonly ScreenPoint OnB = new(1500, 400);
    /// <summary>Looking at the middle of each screen.</summary>
    public const double AtA = -0.3;
    public const double AtB = 0.3;
    /// <summary>
    /// In the learning tests the user sits a little differently than during the
    /// calibration: the camera measures every yaw this much larger (five units
    /// of noise). SeenA and SeenB are the middles of the screens as the camera
    /// sees them then.
    /// </summary>
    public const double Lean = 0.1;
    public const double SeenA = AtA + Lean;
    public const double SeenB = AtB + Lean;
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

    /// <summary>
    /// A bench on which the user, sitting Lean further round than at the
    /// calibration, has already corrected the engine once: they carried the
    /// cursor to the middle of B and worked there. The engine has heard that
    /// lesson and waits for a second one. The cursor is back on A; the eyes
    /// have been on the middle of B all along.
    /// </summary>
    public static Bench Primed(LookLeapSettings? settings = null, CalibrationProfile? profile = null)
    {
        var bench = new Bench(profile ?? Profile(TwoScreens()), settings);
        bench.Run(SeenB, 0.5, Busy);
        Assert.Empty(bench.Cross(OnB));  // one correction alone changes nothing
        bench.Cursor = OnA;
        bench.Run(SeenB, 0.5, Busy);
        return bench;
    }

    /// <summary>The learned shift in units of measurement noise, yaw only.</summary>
    public double ShiftInUnits => Engine.Profile!.LearnedShift![0] / 0.02;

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
        frame ??= _ => (SeenB, Busy);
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

// What these tests are about: when a look was not followed and the user
// carries the cursor across by hand, the engine compares what the camera
// measures with what the calibration expects for the place the cursor was
// put. Two such corrections that agree move a shift that is applied to the
// measurements for every display; the calibration itself is never changed.
public class LearningTests
{
    private const double AtA = Bench.AtA;
    private const double AtB = Bench.AtB;
    private const double Lean = Bench.Lean;
    private const double SeenA = Bench.SeenA;
    private const double SeenB = Bench.SeenB;
    private static readonly HandActivity Busy = Bench.Busy;
    private static readonly ScreenPoint OnA = Bench.OnA;
    private static readonly ScreenPoint MidA = Bench.MidA;
    private static readonly ScreenPoint OnB = Bench.OnB;
    private static readonly List<double> AtTheEnd = [2.5];

    [Fact]
    public void TwoCorrectionsThatAgreeShiftTheWholeDesk()
    {
        var original = Profile(TwoScreens());
        var bench = new Bench(original);
        bench.Run(SeenB, 0.5, Busy);

        // The first correction: the cursor is carried to the middle of B, where
        // the camera should measure a yaw of 0.3 and measures 0.4.
        Assert.Empty(bench.Cross(OnB));
        Assert.Equal(original, bench.Engine.Profile);

        // The second, on the other display, says the same: 0.1 too much.
        var learned = bench.Cross(MidA, frame: _ => (SeenA, Busy));
        Assert.Equal(AtTheEnd, learned);  // in the step that ends the two seconds of gathering

        var now = bench.Engine.Profile!;
        Assert.Equal(original.Model, now.Model);  // the calibration itself is never touched
        Assert.DoesNotContain(now.Model.Targets, t => t.Learned);
        Assert.Equal(original.LayoutSignature, now.LayoutSignature);
        Assert.Equal(original.Quality, now.Quality);
        // Three quarters of the way, and only in the measurement that was off.
        var shift = now.LearnedShift!;
        Assert.Equal(GazeFeatures.Count, shift.Count);
        Assert.Equal(0.75 * Lean, shift[0], 1e-3);
        Assert.Equal(0, shift[1], 1e-3);
        Assert.Equal([0, 0, 0, 0], shift.Skip(2));  // measurements the calibration does not use stay out

        // The shift belongs to the whole desk. The right edge of A is at yaw
        // -0.1; the camera now sees a look at it at 0.0, half-way to B, where
        // it used to belong to neither display.
        var before = original.Model.Classify([0, 0, 0, 0, 0, 0])!;
        Assert.False(before.OnScreen);
        Assert.Equal(0, before.Separation, 1e-9);
        bench.Run(0, 1, Busy);
        var after = bench.Step(0, Busy).Classification!;
        Assert.Equal("A", after.Best);
        Assert.True(after.OnScreen);
        Assert.Equal(1.25, after.BestDistance, 0.05);
        Assert.Equal(7.5, after.Separation, 0.1);
    }

    [Fact]
    public void TheLearnedProfileIsHandedOutOnlyInTheStepThatLearnedIt()
    {
        var bench = Bench.Primed();
        bench.Cursor = OnB;
        var handedOut = new List<CalibrationProfile>();
        for (var i = 0; i < 40; i++)
        {
            if (bench.Step(SeenB, Busy).LearnedProfile is { } p)
            {
                handedOut.Add(p);
                Assert.Equal(p, bench.Engine.Profile);  // the engine uses it from now on
            }
        }
        Assert.Single(handedOut);
        Assert.NotNull(handedOut[0].LearnedShift);
    }

    [Fact]
    public void NothingIsLearnedWhenSwitchedOff()
    {
        var original = Profile(TwoScreens());
        var bench = Bench.Primed(new LookLeapSettings { LearnFromMouse = false }, original);
        Assert.Empty(bench.Cross(OnB));
        Assert.Equal(original, bench.Engine.Profile);
        Assert.Equal(3, bench.Engine.Stats.ManualCrossings);  // the statistics do not depend on the switch
    }

    [Fact]
    public void AShiftLearnedEarlierIsNotUsedWhileSwitchedOff()
    {
        var shifted = Profile(TwoScreens()) with { LearnedShift = [0.075, 0, 0, 0, 0, 0] };
        var off = new LookLeapSettings { LearnFromMouse = false };

        var with = new Bench(shifted, off);
        var without = new Bench(Profile(TwoScreens()), off);
        foreach (var yaw in new[] { AtA, 0.0, AtB, 0.0, AtA, SeenB })
        {
            var a = with.Run(yaw, 1);
            var b = without.Run(yaw, 1);
            Assert.Equal(a.Select(o => o.Classification), b.Select(o => o.Classification));
            Assert.Equal(a.Select(o => o.Jump?.ScreenID), b.Select(o => o.Jump?.ScreenID));
        }
        Assert.Equal(shifted, with.Engine.Profile);  // and it is kept for when the switch is turned on again

        // Switched on, the same profile does shift the measurements.
        var on = new Bench(shifted);
        Assert.Equal("A", on.Step(0).Classification?.Best);
        Assert.Equal(true, on.Step(0).Classification?.OnScreen);
    }

    [Fact]
    public void SwitchingOffHalfWayDropsWhatWasGatheredAndWhatWasWaiting()
    {
        var bench = Bench.Primed();
        bench.Cursor = OnB;
        bench.Run(SeenB, 1.5, Busy);
        bench.Engine.UpdateSettings(new LookLeapSettings { LearnFromMouse = false });
        bench.Step(SeenB, Busy);
        bench.Engine.UpdateSettings(new LookLeapSettings());
        Assert.All(bench.Run(SeenB, 3, Busy), output => Assert.Null(output.LearnedProfile));

        // The lesson heard before the switch was turned off is gone as well:
        // the next correction is a first one again, the one after it a second.
        bench.Cursor = OnA;
        bench.Run(SeenB, 0.5, Busy);
        Assert.Empty(bench.Cross(OnB));
        bench.Cursor = OnA;
        bench.Run(SeenB, 0.5, Busy);
        Assert.Equal(AtTheEnd, bench.Cross(OnB));
    }

    [Fact]
    public void NothingIsLearnedWithoutACalibrationForTheseDisplays()
    {
        var elsewhere = TwoScreens().With(1, s => s with { Frame = s.Frame with { Y = 300 } });
        var other = Profile(elsewhere);
        var bench = new Bench(other);
        Assert.Equal(TrackingStatus.NeedsCalibration, bench.Step(SeenB, Busy).Status);
        Assert.Empty(bench.Cross(OnB));
        Assert.Empty(bench.Cross(MidA, frame: _ => (SeenA, Busy)));
        Assert.Equal(other, bench.Engine.Profile);

        // A crossing made before the calibration was loaded does not count.
        bench = new Bench(profile: null);
        bench.Run(SeenB, 0.5, Busy);
        bench.Cursor = OnB;
        bench.Run(SeenB, 0.5, Busy);
        bench.Engine.UpdateProfile(Profile(TwoScreens()));
        bench.Run(SeenB, 4, Busy);
        Assert.Empty(bench.Cross(MidA, frame: _ => (SeenA, Busy)));  // this is the first that counts
    }

    [Fact]
    public void MeasurementsCountFromHalfASecondToTwoAndAHalfSeconds()
    {
        // A face only before and after the two seconds: nothing to learn from.
        var bench = Bench.Primed();
        Assert.Empty(bench.Cross(OnB, frame: age => (age < 0.5 || age > 2.5 ? SeenB : null, Busy)));

        // Both ends belong to the two seconds: these are five frames.
        bench = Bench.Primed();
        double[] five = [0.5, 1.0, 1.5, 2.0, 2.5];
        Assert.Equal(AtTheEnd, bench.Cross(OnB, frame: age => (five.Contains(age) ? SeenB : null, Busy)));

        // One of the five just too early: four frames are too few.
        bench = Bench.Primed();
        double[] four = [0.375, 1.0, 1.5, 2.0, 2.5];
        Assert.Empty(bench.Cross(OnB, frame: age => (four.Contains(age) ? SeenB : null, Busy)));
    }

    [Fact]
    public void FewerThanFiveFramesAreNotEnough()
    {
        var bench = Bench.Primed();
        Assert.Empty(bench.Cross(OnB, frame: age => (age >= 1.0 && age < 1.5 ? SeenB : null, Busy)));  // four frames
        bench = Bench.Primed();
        Assert.Equal(
            AtTheEnd, bench.Cross(OnB, frame: age => (age >= 1.0 && age <= 1.5 ? SeenB : null, Busy)));  // five frames
    }

    [Fact]
    public void TheHandsMustHaveBeenAtWorkInTheLastTwoSeconds()
    {
        static List<double> Learned(HandActivity hand) => Bench.Primed().Cross(OnB, frame: _ => (SeenB, hand));
        Assert.Empty(Learned(new HandActivity(SecondsSinceMouseMove: 5)));  // the mouse was let go long ago
        Assert.Empty(Learned(HandActivity.Idle));
        Assert.Equal(AtTheEnd, Learned(new HandActivity(SecondsSinceMouseMove: 2.0)));
        Assert.Empty(Learned(new HandActivity(SecondsSinceMouseMove: 2.125)));
        Assert.Equal(AtTheEnd, Learned(new HandActivity(SecondsSinceMouseMove: 60, SecondsSinceKey: 0.3)));  // typing counts

        // The hands rest during most of the two seconds: only four frames count.
        var resting = Bench.Primed();
        Assert.Empty(resting.Cross(
            OnB, frame: age => (SeenB, age < 1.0 ? Busy : new HandActivity(SecondsSinceMouseMove: 9))));
    }

    [Fact]
    public void LeavingTheDisplayAbandonsTheAttempt()
    {
        var bench = Bench.Primed();
        var crossed = bench.T;
        bench.Cursor = OnB;
        bench.Run(SeenB, 1, Busy);
        // Back to A for half a second, then to B again.
        bench.Cursor = OnA;
        bench.Run(SeenB, 0.5, Busy);
        var crossedAgain = bench.T;
        bench.Cursor = OnB;
        var learnedAt = new List<double>();
        for (var i = 0; i < 32; i++)
        {
            var time = bench.T;
            if (bench.Step(SeenB, Busy).LearnedProfile is not null) learnedAt.Add(time);
        }
        Assert.Equal(crossed + 1.5, crossedAgain);
        // Counted from the second crossing; nothing from the first.
        Assert.Equal([crossedAgain + 2.5], learnedAt);
    }

    [Fact]
    public void TheCursorOnOneDisplayWhileWatchingTheOtherIsNotLearned()
    {
        var original = Profile(TwoScreens());
        var bench = new Bench(original);
        bench.Run(AtA, 0.5, Busy);
        // The mouse goes to B; the eyes stay on the film on A. However often
        // that happens and however alike the crossings are, it teaches nothing:
        // the camera is thirty units of noise from where the cursor was put,
        // and no change of posture is that large.
        for (var i = 0; i < 4; i++)
        {
            Assert.Empty(bench.Cross(OnB, frame: _ => (AtA, Busy)));
            bench.Cursor = OnA;
            bench.Run(AtA, 0.5, Busy);
        }
        Assert.Equal(original, bench.Engine.Profile);
    }

    [Fact]
    public void CrossingsWithoutLookingTeachNothingEvenWhenTheEyesAreNearTheBorder()
    {
        // The eyes rest on the right edge of A (yaw -0.1) while the hand puts
        // the cursor just across the border, a twentieth into B, where a yaw of
        // 0.12 is expected. That is eleven units off: not too large to be a
        // change of posture. But the camera sees the user on A, not at B, and
        // such a lesson only ever supports a clear one. Alone, however often
        // it is repeated, it changes nothing.
        var original = Profile(TwoScreens());
        var bench = new Bench(original);
        var nearBorder = new ScreenPoint(1050, 400);
        bench.Run(-0.1, 0.5, Busy);
        for (var i = 0; i < 5; i++)
        {
            Assert.Empty(bench.Cross(nearBorder, frame: _ => (-0.1, Busy)));
            bench.Cursor = OnA;
            bench.Run(-0.1, 0.5, Busy);
        }
        Assert.Equal(original, bench.Engine.Profile);
    }

    [Fact]
    public void ALessonSeenOnTheOtherDisplaySupportsAClearOne()
    {
        // The same measurements as in the test before, but this time they are
        // true: the user sits 0.22 further to the left as the camera sees it,
        // and does look at the left edge of B. Then they carry the cursor to
        // the middle of A, and the camera sees them at A, 0.22 off. That is
        // clear, the earlier lesson agrees with it, and the shift is learned.
        var bench = new Bench();
        var nearBorder = new ScreenPoint(1050, 400);
        bench.Run(-0.1, 0.5, Busy);
        Assert.Empty(bench.Cross(nearBorder, frame: _ => (-0.1, Busy)));
        Assert.Equal(AtTheEnd, bench.Cross(MidA, frame: _ => (AtA - 0.22, Busy)));
        Assert.Equal(0.75 * -11, bench.ShiftInUnits, 0.05);
    }

    /// <summary>Three corrections in which the camera measures units of noise more than expected on B.</summary>
    private static List<double> LearnedOff(double units)
    {
        var bench = new Bench();
        var yaw = AtB + units * 0.02;
        bench.Run(yaw, 0.5, Busy);
        var all = new List<double>();
        for (var i = 0; i < 3; i++)
        {
            all.AddRange(bench.Cross(OnB, frame: _ => (yaw, Busy)));
            bench.Cursor = OnA;
            bench.Run(yaw, 0.5, Busy);
        }
        return all;
    }

    [Fact]
    public void ASmallDifferenceTeachesNothing()
    {
        // The camera measures within three units of noise of what the
        // calibration expects for the place of the cursor: the look was missed
        // for some other reason, and there is nothing to learn. Three units is
        // the margin within which a frame counts as "on" a display.
        Assert.Empty(LearnedOff(0));
        Assert.Empty(LearnedOff(2.9));
        Assert.Empty(LearnedOff(-2.9));
        Assert.Equal(AtTheEnd, LearnedOff(3.1));  // at the second of the three corrections
    }

    [Fact]
    public void ADifferenceLargerThanHalfADisplayIsNotBelieved()
    {
        // A display measures 25 units of noise from corner to corner. Half of
        // that is the most the engine will take for a change of posture.
        var model = SimpleModel();
        Assert.Equal(25, model.SpanOf(model.Regions[1]), 1e-9);
        Assert.Equal(AtTheEnd, LearnedOff(12.4));
        Assert.Empty(LearnedOff(12.6));
    }

    [Fact]
    public void TwoCorrectionsThatDisagreeChangeNothing()
    {
        // Five units too far right on B, then five units too far left on A:
        // whatever made these two looks miss, it was not one change of posture.
        var bench = new Bench();
        bench.Run(SeenB, 0.5, Busy);
        Assert.Empty(bench.Cross(OnB));
        Assert.Empty(bench.Cross(MidA, frame: _ => (AtA - Lean, Busy)));
        Assert.Null(bench.Engine.Profile?.LearnedShift);
        // Each of the two is still waiting for one that agrees with it.
        Assert.Equal(AtTheEnd, bench.Cross(OnB));
        Assert.Equal(3.75, bench.ShiftInUnits, 0.05);
    }

    [Fact]
    public void AHeadThatWasTurningTeachesNothing()
    {
        // During the two seconds the head goes from B to A: the average is a
        // place between the displays that nobody looked at.
        var bench = Bench.Primed();
        Assert.Empty(bench.Cross(OnB, frame: age => (age < 1.5 ? SeenB : SeenB - 0.1, Busy)));
        // The same frames held still are learned.
        bench = Bench.Primed();
        Assert.Equal(AtTheEnd, bench.Cross(OnB));
    }

    [Fact]
    public void GoingBackToTheCalibrationNeedsOnlyOneCorrection()
    {
        var original = Profile(TwoScreens());
        var bench = Bench.Primed(profile: original);
        Assert.Equal(AtTheEnd, bench.Cross(OnB));
        Assert.NotNull(bench.Engine.Profile?.LearnedShift);

        // Later the user sits as they did when the calibration was made. One
        // correction in which the camera measures just what the calibration
        // expects is enough: the shift is dropped, all of it, at once.
        bench.Run(AtB, 10, Busy);
        Assert.Equal(AtTheEnd, bench.Cross(MidA, frame: _ => (AtA, Busy)));
        Assert.Equal(original, bench.Engine.Profile);  // exactly the calibration again
    }

    [Fact]
    public void TheShiftIsBounded()
    {
        // The user leans twelve units, and later twenty-one. Each correction
        // is believable by itself, but the shift stops at half a display.
        var bench = new Bench();
        var posture = 0.24;
        bench.Run(AtB + posture, 0.5, Busy);
        Assert.Empty(bench.Cross(OnB, frame: _ => (AtB + posture, Busy)));
        Assert.Equal(AtTheEnd, bench.Cross(MidA, frame: _ => (AtA + posture, Busy)));
        Assert.Equal(9, bench.ShiftInUnits, 0.05);

        posture = 0.42;
        bench.Run(AtA + posture, 10, Busy);
        Assert.Empty(bench.Cross(OnB, frame: _ => (AtB + posture, Busy)));
        Assert.Equal(AtTheEnd, bench.Cross(MidA, frame: _ => (AtA + posture, Busy)));
        Assert.Equal(12.5, bench.ShiftInUnits, 1e-9);
    }

    [Fact]
    public void ANewCalibrationStartsWithNothingLearned()
    {
        var original = Profile(TwoScreens());
        var bench = Bench.Primed(profile: original);
        Assert.Equal(AtTheEnd, bench.Cross(OnB));
        Assert.NotNull(bench.Engine.Profile?.LearnedShift);

        // "Calibrate" makes a new profile and hands it to the engine.
        var fresh = Profile(TwoScreens());
        Assert.Null(fresh.LearnedShift);
        bench.Engine.UpdateProfile(fresh);
        Assert.Equal(original, bench.Engine.Profile);
        Assert.Equal(false, bench.Step(0, Busy).Classification?.OnScreen);  // no shift is applied

        // A lesson that was waiting belongs to the calibration before.
        bench = Bench.Primed(profile: original);
        bench.Engine.UpdateProfile(fresh);
        Assert.Empty(bench.Cross(OnB));  // the first for the new calibration
        bench.Cursor = OnA;
        bench.Run(SeenB, 0.5, Busy);
        Assert.Equal(AtTheEnd, bench.Cross(OnB));
    }

    [Fact]
    public void AtMostThirtyLearnedDotsPerDisplayAndTheOldestGoFirst()
    {
        // The engine no longer adds dots to a calibration, but profiles saved
        // by earlier versions contain them and the model still keeps this rule.
        var model = SimpleModel();
        // Thirty learned dots on B, marked by their height on the screen, and one on A.
        for (var i = 0; i < 30; i++)
        {
            var v = i / 100.0;
            model = model.AddingLearnedDot(Seen("B", 0.5, v), "B", 0.5, v)!;
        }
        model = model.AddingLearnedDot(Seen("A", 0.5, 0.5), "A", 0.5, 0.5)!;
        Assert.Equal(41, model.Targets.Count);
        model = model.AddingLearnedDot(Seen("B", 0.5, 0.5), "B", 0.5, 0.5)!;

        var targets = model.Targets;
        Assert.Equal(41, targets.Count);
        Assert.Equal(10, targets.Count(t => !t.Learned));  // calibration dots are never dropped
        var learnedOnB = targets.Where(t => t.Learned && t.ScreenID == "B").ToArray();
        Assert.Equal(30, learnedOnB.Length);
        Assert.Equal(0.01, learnedOnB[0].V);  // the oldest, at height 0.00, has gone
        Assert.Equal(0.5, learnedOnB[^1].V);  // the newest is last
        Assert.Single(targets, t => t.Learned && t.ScreenID == "A");  // other displays keep theirs
    }

    [Fact]
    public void AProfileWithDotsLearnedByAnEarlierVersionIsLeftAsItIs()
    {
        // Such a profile still works, and the engine neither adds to its dots
        // nor removes them: only a new calibration does away with them.
        var model = SimpleModel().AddingLearnedDot(Seen("B", 0.5, 0.5), "B", 0.5, 0.5)!;
        var old = Profile(TwoScreens(), model);
        var bench = Bench.Primed(profile: old);
        Assert.Equal(AtTheEnd, bench.Cross(OnB));
        Assert.Equal(model, bench.Engine.Profile?.Model);
        Assert.NotNull(bench.Engine.Profile?.LearnedShift);
    }

    [Fact]
    public void ADotThatCannotBeFittedGivesNoModel()
    {
        // A damaged profile: the dots of B are missing, so after one more dot
        // on A all dots sit on one display and nothing can be fitted to them.
        var whole = SimpleModel();
        var model = new GazeModel(
            whole.Targets.Where(t => t.ScreenID != "B").ToArray(), whole.Regions, whole.ActiveFeatures,
            whole.Scale, whole.FeatureSetName, whole.TypicalSpan);
        Assert.Null(model.AddingLearnedDot(Seen("A", 0.5, 0.5), "A", 0.5, 0.5));
    }

    [Fact]
    public void ADisplayWithoutAPatchTeachesNothing()
    {
        // One dot per display (a quick calibration): the model knows where the
        // middle of each display is, but not what the camera should measure
        // for any other place on it. There is nothing to compare a correction with.
        var targets = new[] { "A", "B" }
            .Select(id => new TargetStats(id, 0.5, 0.5, Seen(id, 0.5, 0.5), [0.0004, 0.0004, 0, 0, 0, 0], 20))
            .ToArray();
        var quick = Profile(TwoScreens(), GazeModel.Fit(targets, FeatureSet.Candidates[0])!);
        var bench = new Bench(quick);
        bench.Run(SeenB, 0.5, Busy);
        for (var i = 0; i < 3; i++)
        {
            Assert.Empty(bench.Cross(OnB));
            bench.Cursor = OnA;
            bench.Run(SeenB, 0.5, Busy);
        }
        Assert.Equal(quick, bench.Engine.Profile);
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
        // One lesson is waiting. The engine jumps to B; the user takes the
        // cursor back to A by hand `after` seconds later and works there.
        static (List<double> Ages, JumpStats Stats) Learned(double after)
        {
            var bench = Bench.Primed();
            bench.Run(AtA, 1.5);
            var jumped = bench.JumpToB();
            bench.Run(AtB, jumped + after - bench.T);
            var ages = bench.Cross(MidA, frame: _ => (SeenA, Busy));
            return (ages, bench.Engine.Stats);
        }
        Assert.Empty(Learned(1).Ages);
        Assert.Equal(1, Learned(1).Stats.Undone);
        Assert.Empty(Learned(3).Ages);  // three seconds exactly is still too soon
        Assert.Equal(AtTheEnd, Learned(3.125).Ages);
        Assert.Equal(0, Learned(3.125).Stats.Undone);
    }

    [Fact]
    public void AJumpEndsTheGatheringAndWhatWasGatheredStillCounts()
    {
        // After a change of posture the cursor is often taken away again
        // before the two seconds are up. Five frames had been gathered by then.
        var bench = Bench.Primed();
        bench.Cursor = OnB;
        bench.Run(SeenB, 1.125, Busy);
        // The user lets go of the mouse and looks back at A: the engine jumps.
        var outputs = bench.Run(SeenA, 4);
        Assert.Equal(1, bench.Engine.Stats.Jumps);
        var learned = Assert.Single(outputs, o => o.LearnedProfile is not null);
        Assert.Equal("A", learned.Jump?.ScreenID);  // in the step of the jump

        // Four frames are too few, as always.
        bench = Bench.Primed();
        bench.Cursor = OnB;
        bench.Run(SeenB, 1, Busy);
        Assert.All(bench.Run(SeenA, 4), output => Assert.Null(output.LearnedProfile));
        Assert.Equal(1, bench.Engine.Stats.Jumps);
    }

    [Fact]
    public void NothingIsLearnedWhileAMouseButtonIsDown()
    {
        var drag = new HandActivity(SecondsSinceMouseMove: 0.5, MouseButtonDown: true);

        // Something is dragged across: no attempt starts.
        var bench = Bench.Primed();
        Assert.Empty(bench.Cross(OnB, frame: age => (SeenB, age == 0 ? drag : Busy)));

        // Frames with the button down are left out. The button is up at the
        // crossing, for four frames of the two seconds and at the end: too few.
        bench = Bench.Primed();
        double[] four = [0, 1.0, 1.125, 1.25, 2.5];
        Assert.Empty(bench.Cross(OnB, frame: age => (SeenB, four.Contains(age) ? Busy : drag)));
        // One frame more with the button up is enough.
        bench = Bench.Primed();
        double[] five = [.. four, 1.375];
        Assert.Equal(AtTheEnd, bench.Cross(OnB, frame: age => (SeenB, five.Contains(age) ? Busy : drag)));

        // The button is down at the moment of deciding.
        bench = Bench.Primed();
        Assert.Empty(bench.Cross(OnB, frame: age => (SeenB, age == 2.5 ? drag : Busy)));

        // A click in between costs one frame and nothing else.
        bench = Bench.Primed();
        Assert.Equal(AtTheEnd, bench.Cross(OnB, frame: age => (SeenB, age == 1.0 ? drag : Busy)));
    }

    [Fact]
    public void AtMostOneChangeInTenSeconds()
    {
        // The shift has just been changed. The user leans further, to twice
        // as much. A correction that ends `gap` seconds after the change is
        // followed by another one: do the two together change the shift?
        static List<double> Second(double gap)
        {
            var bench = Bench.Primed();
            Assert.Equal(AtTheEnd, bench.Cross(OnB, seconds: 2.5));
            var first = bench.T - Bench.Tick;
            bench.Run(SeenB + Lean, first + gap - 2.5 - bench.T, Busy);
            Assert.Empty(bench.Cross(MidA, seconds: 2.5, frame: _ => (SeenA + Lean, Busy)));
            Assert.Equal(first + gap, bench.T - Bench.Tick);
            return bench.Cross(OnB, frame: _ => (SeenB + Lean, Busy));
        }
        Assert.Empty(Second(4));  // the correction came too soon and was not even heard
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
    public void TheLearnedShiftIsSavedWithTheProfileAndOptionalWhenReading()
    {
        // A profile in which nothing was learned is written exactly as before:
        // without the key. That is also what every older file looks like.
        var plain = Profile(TwoScreens());
        var written = JsonNode.Parse(LookLeapJson.Encode(plain))!.AsObject();
        Assert.Equal(
            ["cameraID", "createdAt", "layoutSignature", "model", "quality", "version"],
            written.Select(pair => pair.Key).Order(StringComparer.Ordinal));
        Assert.Equal(plain, LookLeapJson.DecodeProfile(LookLeapJson.Encode(plain)));

        // What was learned survives the file, in the profile and in the stored state.
        var bench = Bench.Primed(profile: plain);
        Assert.Equal(AtTheEnd, bench.Cross(OnB));
        var learned = bench.Engine.Profile!;
        Assert.Equal(learned, LookLeapJson.DecodeProfile(LookLeapJson.Encode(learned)));
        var state = new StoredState();
        state.Save(learned);
        var back = LookLeapJson.DecodeStoredState(LookLeapJson.Encode(state));
        Assert.Equal(learned.LearnedShift, back.Profiles[learned.Key].LearnedShift);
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
