namespace LookLeap.Core;

/// <summary>What the rest of the system looks like at the moment of a frame.</summary>
public sealed class EngineContext
{
    public EngineContext(ScreenLayout layout, ScreenPoint cursor, HandActivity? activity = null)
    {
        Layout = layout;
        Cursor = cursor;
        Activity = activity ?? HandActivity.Idle;
    }

    public ScreenLayout Layout { get; }
    public ScreenPoint Cursor { get; }
    public HandActivity Activity { get; }
}

/// <summary>The one-line state shown in the menu.</summary>
public enum TrackingStatus
{
    /// <summary>Fewer than two displays: nothing to do.</summary>
    SingleScreen,
    /// <summary>No calibration for this arrangement of displays and this camera.</summary>
    NeedsCalibration,
    /// <summary>The camera sees no face.</summary>
    NoFace,
    /// <summary>A face is in view but it is turned away from every screen.</summary>
    LookingAway,
    /// <summary>Watching and ready to jump.</summary>
    Tracking,
}

public sealed record EngineOutput
{
    /// <summary>Set when the cursor should move now: the screen and the exact point.</summary>
    public (string ScreenID, ScreenPoint Point)? Jump { get; init; }
    public TrackingStatus Status { get; init; }
    public HoldReason? Hold { get; init; }
    public Classification? Classification { get; init; }
    /// <summary>The screen the user appears to be turning to, with dwell progress 0...1.</summary>
    public string? PendingScreen { get; init; }
    public double DwellProgress { get; init; }
    /// <summary>How long the caller may wait before analysing the next frame.</summary>
    public double NextInterval { get; init; }
    /// <summary>
    /// Set only in the step in which the engine added a learned dot to the
    /// calibration: the profile as it is now, for the caller to save.
    /// </summary>
    public CalibrationProfile? LearnedProfile { get; init; }
}

/// <summary>
/// What became of the jumps, so the app can show whether LookLeap is helping.
/// A jump is judged for three seconds: taken back by hand in that time it was
/// wrong, left alone it was right.
/// </summary>
/// <param name="Jumps">Every jump the engine asked for.</param>
/// <param name="Undone">Jumps after which the user carried the cursor straight back by hand.</param>
/// <param name="Confirmed">
/// Jumps the user kept: the cursor was still on the display three seconds later,
/// or the user clicked there before that.
/// </param>
/// <param name="ManualCrossings">Times the user carried the cursor to another display by hand.</param>
public readonly record struct JumpStats(int Jumps = 0, int Undone = 0, int Confirmed = 0, int ManualCrossings = 0);

/// <summary>
/// The whole decision pipeline, free of any operating-system call:
/// smoothing, classification, switching rules and cursor memory.
/// Feed it one <see cref="Step"/> per analysed camera frame (or per timer tick
/// with a null sample when no face is visible) and carry out the jump it returns.
/// </summary>
public sealed class LookLeapEngine
{
    private readonly FeatureSmoother smoother = new();
    private readonly SwitchDecider decider;
    private readonly CursorMemory memory = new();
    private double lastFaceTime = double.NegativeInfinity;

    // What the cursor did between one step and the next. The statistics and
    // the learning are both read off this.

    /// <summary>
    /// The display the cursor was on at the previous step, and the
    /// arrangement of displays that belonged to.
    /// </summary>
    private string? previousCursorScreen;
    private ScreenLayout? previousLayout;
    /// <summary>The display the engine sent the cursor to in the previous step, if any.</summary>
    private string? jumpedToLastStep;
    /// <summary>
    /// The most recent jump. Open until it has been counted as undone or
    /// confirmed, or the three seconds have passed.
    /// </summary>
    private (double Time, string? From, string To, bool Open)? lastJump;
    /// <summary>
    /// The measurements being gathered after the user carried the cursor to
    /// a screen by hand at time Start.
    /// </summary>
    private (string ScreenID, double Start, double[] Sum, int Frames)? attempt;
    private double lastLearned = double.NegativeInfinity;

    /// <summary>A jump is judged this many seconds after it happened.</summary>
    public const double JumpVerdictTime = 3.0;
    /// <summary>
    /// After a crossing by hand the user is still finding the place to work.
    /// Measurements count from this many seconds after it…
    /// </summary>
    public const double LearningStart = 0.5;
    /// <summary>…to this many seconds after it.</summary>
    public const double LearningEnd = 2.5;
    /// <summary>
    /// Measurements count only while the mouse or the keyboard was used this
    /// recently: hands at work on a display mean eyes on that display.
    /// </summary>
    public const double LearningHandRecency = 2.0;
    /// <summary>Fewer measurements than this are too few to trust.</summary>
    public const int LearningMinimumFrames = 5;
    /// <summary>
    /// The measurements must lie within this share of the display's size of
    /// the display as it is calibrated now. Further out, the user was more
    /// likely watching something else while the cursor sat there.
    /// </summary>
    public const double LearningMaxDistanceFraction = 0.35;
    /// <summary>
    /// Nothing is learned from a crossing this soon after a jump: the user is
    /// then reacting to the jump, not choosing where to work.
    /// </summary>
    public const double LearningQuietAfterJump = 3.0;
    /// <summary>
    /// At most one learned dot in this many seconds, so that one busy minute
    /// cannot rewrite the calibration.
    /// </summary>
    public const double LearningMinimumGap = 10.0;

    /// <summary>
    /// Analysis rates. The camera runs at its own rate; these say how many of
    /// its frames are worth the processor.
    /// </summary>
    public const double ActiveInterval = 1.0 / 20.0;
    public const double AbsentInterval = 1.0 / 3.0;

    public LookLeapEngine(LookLeapSettings? settings = null, CalibrationProfile? profile = null)
    {
        Settings = settings ?? new LookLeapSettings();
        Profile = profile;
        decider = new SwitchDecider(Settings.SwitchConfig);
    }

    public LookLeapSettings Settings { get; private set; }
    public CalibrationProfile? Profile { get; private set; }
    public JumpStats Stats { get; private set; }

    /// <summary>The resting rate follows the responsiveness setting.</summary>
    public double IdleInterval => Settings.Responsiveness.IdleInterval() * (LowPower ? 2 : 1);

    /// <summary>Set while Windows is saving energy: resting analysis runs at half rate.</summary>
    public bool LowPower { get; set; }

    public void UpdateSettings(LookLeapSettings settings)
    {
        Settings = settings;
        decider.Config = settings.SwitchConfig;
    }

    public void UpdateProfile(CalibrationProfile? profile)
    {
        Profile = profile;
        decider.Reset();
        smoother.Reset();
        attempt = null;
    }

    /// <summary>
    /// Forget everything that depends on the recent past (after sleep, after
    /// the camera changed, after tracking was switched back on).
    /// </summary>
    public void Reset()
    {
        decider.Reset();
        smoother.Reset();
        lastFaceTime = double.NegativeInfinity;
        // The cursor may have been anywhere in the meantime.
        previousCursorScreen = null;
        previousLayout = null;
        jumpedToLastStep = null;
        lastJump = null;
        attempt = null;
    }

    /// <summary>Start counting again from zero.</summary>
    public void ResetStats()
    {
        Stats = new JumpStats();
        // A jump from before belongs to the old count.
        CloseLastJump();
    }

    public EngineOutput Step(FaceSample? sample, double now, EngineContext environment)
    {
        var layout = environment.Layout;
        // Track the cursor on every tick, also while nothing else can be done.
        memory.Note(environment.Cursor, layout);
        var cursorScreen = layout.ScreenContaining(environment.Cursor)?.Id;
        var crossedByHand = FollowCursor(cursorScreen, now, environment);

        if (layout.Screens.Count < 2)
        {
            attempt = null;
            return new EngineOutput { Status = TrackingStatus.SingleScreen, NextInterval = AbsentInterval };
        }
        if (Profile is not { } profile || profile.LayoutSignature != layout.Signature)
        {
            attempt = null;
            return new EngineOutput { Status = TrackingStatus.NeedsCalibration, NextInterval = AbsentInterval };
        }

        Classification? classification = null;
        double[]? smoothed = null;
        if (sample is not null && sample.IsFinite)
        {
            lastFaceTime = now;
            smoothed = smoother.Smooth(sample.Features, sample.Time);
            classification = profile.Model.Classify(smoothed);
        }

        var decision = decider.Step(now, classification, cursorScreen, environment.Activity);

        (string ScreenID, ScreenPoint Point)? jump = null;
        HoldReason? hold = null;
        if (decision.JumpTo is { } id)
        {
            if (layout.ScreenWithID(id) is { } screen)
            {
                var point = memory.LandingPointOn(screen, Settings.JumpTarget);
                jump = (id, point);
                // The cursor is about to be there; remember it right away so a
                // quick look back returns to the screen that was just left.
                memory.Note(point, layout);
                Stats = Stats with { Jumps = Stats.Jumps + 1 };
                lastJump = (now, cursorScreen, id, true);
                jumpedToLastStep = id;
            }
        }
        else
        {
            hold = decision.HoldReason;
        }

        CalibrationProfile? learnedProfile = null;
        if (Settings.LearnFromMouse && jump is null)
        {
            learnedProfile = Learn(crossedByHand, cursorScreen, smoothed, now, environment, profile);
        }
        else
        {
            // Switched off, or the cursor is about to leave under its own power.
            attempt = null;
        }

        TrackingStatus status;
        if (classification is null)
        {
            status = TrackingStatus.NoFace;
        }
        else if (hold == HoldReason.LookingAway)
        {
            status = TrackingStatus.LookingAway;
        }
        else
        {
            status = TrackingStatus.Tracking;
        }

        double interval;
        if (decider.PendingScreen is not null || hold == HoldReason.Uncertain || jump is not null)
        {
            interval = ActiveInterval;
        }
        else if (classification is null && now - lastFaceTime > 3)
        {
            interval = AbsentInterval;
        }
        else
        {
            interval = IdleInterval;
        }

        return new EngineOutput
        {
            Jump = jump,
            Status = status,
            Hold = hold,
            Classification = classification,
            PendingScreen = decider.PendingScreen,
            DwellProgress = decider.DwellProgress(now),
            NextInterval = interval,
            LearnedProfile = learnedProfile,
        };
    }

    // Statistics

    private void CloseLastJump()
    {
        if (lastJump is { } jump) lastJump = jump with { Open = false };
    }

    /// <summary>
    /// Compares where the cursor is with where it was at the previous step
    /// and keeps the statistics. Returns the display the user has just carried
    /// the cursor to by hand, or null when that did not happen.
    /// </summary>
    private string? FollowCursor(string? screen, double now, EngineContext environment)
    {
        var previous = previousCursorScreen;
        var jumpedTo = jumpedToLastStep;
        var sameDisplays = previousLayout is not null && previousLayout.Equals(environment.Layout);
        previousCursorScreen = screen;
        previousLayout = environment.Layout;
        jumpedToLastStep = null;

        if (!sameDisplays)
        {
            // The first step, or a display was plugged in, unplugged or moved.
            // The cursor can then be on another display without anyone having
            // moved it, so nothing is read into where it is now.
            CloseLastJump();
            attempt = null;
            return null;
        }

        // On another display than a moment ago, and the engine did not send it there.
        string? crossedTo = null;
        if (screen is not null && previous is not null && screen != previous && screen != jumpedTo)
        {
            crossedTo = screen;
            Stats = Stats with { ManualCrossings = Stats.ManualCrossings + 1 };
        }

        if (lastJump is { Open: true } jump)
        {
            var age = now - jump.Time;
            if (crossedTo is not null && crossedTo == jump.From && age <= JumpVerdictTime)
            {
                // Straight back to where the jump took the cursor from.
                Stats = Stats with { Undone = Stats.Undone + 1 };
                CloseLastJump();
            }
            else if (age >= JumpVerdictTime)
            {
                if (screen == jump.To) Stats = Stats with { Confirmed = Stats.Confirmed + 1 };
                CloseLastJump();
            }
            else if (screen == jump.To && environment.Activity.MouseButtonDown)
            {
                // A click on the display the cursor was sent to: the user has taken it up.
                Stats = Stats with { Confirmed = Stats.Confirmed + 1 };
                CloseLastJump();
            }
        }
        return crossedTo;
    }

    // Learning from the mouse

    /// <summary>
    /// When the user carries the cursor to another display by hand and goes on
    /// working there, they are almost certainly looking at it. What the camera
    /// measures in those seconds is a calibration sample nobody had to ask for.
    /// Returns the updated profile in the step in which a dot was added.
    /// </summary>
    private CalibrationProfile? Learn(
        string? crossedTo, string? cursorScreen, double[]? measurements,
        double now, EngineContext environment, CalibrationProfile profile)
    {
        var activity = environment.Activity;

        if (crossedTo is not null)
        {
            // A new crossing ends whatever was being gathered before it.
            attempt = null;
            var soonAfterJump = lastJump is { } last && now - last.Time <= LearningQuietAfterJump;
            // A crossing with the button held is something being dragged
            // across; the eyes may be anywhere.
            var dragging = activity.MouseButtonDown;
            if (!soonAfterJump && !dragging && profile.Model.ScreenIDs.Contains(crossedTo))
            {
                attempt = (crossedTo, now, new double[GazeFeatures.Count], 0);
            }
            return null;
        }

        if (attempt is not { } current) return null;
        if (cursorScreen != current.ScreenID)
        {
            // The cursor has left the display: the user did not stay to work there.
            attempt = null;
            return null;
        }

        var age = now - current.Start;
        var handsAtWork = Numbers.Min(activity.SecondsSinceMouseMove, activity.SecondsSinceKey)
            <= LearningHandRecency;
        if (age >= LearningStart && age <= LearningEnd
            && handsAtWork && !activity.MouseButtonDown && measurements is not null)
        {
            for (var i = 0; i < Math.Min(measurements.Length, current.Sum.Length); i++)
            {
                current.Sum[i] += measurements[i];
            }
            current.Frames += 1;
            attempt = current;
        }
        if (!(age >= LearningEnd)) return null;

        // The gathering is over. Either a dot comes out of it now or nothing does.
        attempt = null;
        var model = profile.Model;
        var region = model.Regions.FirstOrDefault(r => r.ScreenID == current.ScreenID);
        var screen = environment.Layout.ScreenWithID(current.ScreenID);
        if (current.Frames < LearningMinimumFrames
            || activity.MouseButtonDown
            || !(now - lastLearned >= LearningMinimumGap)
            || region is null || screen is null)
        {
            return null;
        }

        var mean = current.Sum.Select(sum => sum / current.Frames).ToArray();
        // "Mouse on this display while watching a film on the other one" lands
        // far from this display and is thrown away here.
        var limit = LearningMaxDistanceFraction * model.SpanOf(region);
        if (!(model.Distance(mean, region).Distance <= limit)) return null;

        var (u, v) = screen.Frame.Normalised(environment.Cursor);
        var refitted = model.AddingLearnedDot(mean, current.ScreenID, u, v);
        if (refitted is null) return null;

        var updated = profile with { Model = refitted };
        Profile = updated;
        lastLearned = now;
        return updated;
    }
}
