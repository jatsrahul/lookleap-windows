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
    /// Set only in the step in which the engine learned something from the
    /// mouse (see <see cref="LookLeapEngine"/>): the profile as it is now, for
    /// the caller to save.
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
    /// a screen by hand at time Start: their sum, the sum of their squares (for
    /// how steady they were) and their number.
    /// </summary>
    private (string ScreenID, double Start, double[] Sum, double[] Squares, int Frames)? attempt;
    /// <summary>The last time the learned shift was changed.</summary>
    private double lastLearned = double.NegativeInfinity;
    /// <summary>
    /// What recent crossings by hand suggested, each waiting for a second one
    /// that says the same before anything is changed.
    /// </summary>
    private readonly List<Lesson> lessons = [];

    /// <summary>
    /// What one crossing by hand suggests: by how much the measurements were
    /// off, compared with what the calibration expects for the place the
    /// cursor was put.
    /// </summary>
    /// <param name="Clear">
    /// True when the measurements lay at the display the hand went to, or just
    /// off its edge and on no other display. False when they lay on another
    /// display: that is what a changed posture looks like near a border, and
    /// also what a person looks like who moved the cursor across without
    /// looking. Such a lesson only ever supports a clear one.
    /// </param>
    private sealed record Lesson(double Time, double[] Shift, bool Clear);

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
    /// Measurements off every display count as a clear lesson only within
    /// this share of the display's size of the display the hand went to.
    /// Further out, the user was more likely watching something else while
    /// the cursor sat there.
    /// </summary>
    public const double LearningMaxDistanceFraction = 0.35;
    /// <summary>
    /// Nothing is learned from a crossing this soon after a jump: the user is
    /// then reacting to the jump, not choosing where to work.
    /// </summary>
    public const double LearningQuietAfterJump = 3.0;
    /// <summary>
    /// At most one change to what was learned in this many seconds, so that
    /// one busy minute cannot rewrite it.
    /// </summary>
    public const double LearningMinimumGap = 10.0;
    /// <summary>
    /// While the measurements were gathered they must not have wobbled more
    /// than this, in units of measurement noise (root mean square over the
    /// measurements in use). More means the head was turning: the user was on
    /// the way to somewhere else.
    /// </summary>
    public const double LearningSteadiness = 1.0;
    /// <summary>Two lessons say the same when they differ by no more than this many units of measurement noise.</summary>
    public const double LearningAgreement = 3.0;
    /// <summary>
    /// Each change moves the learned shift this share of the way the lessons
    /// point, so that it arrives in two or three steps and not in one.
    /// </summary>
    public const double LearningRate = 0.75;
    /// <summary>
    /// The learned shift never grows beyond this share of a display's size,
    /// and a single lesson that asks for more is not believed.
    /// </summary>
    public const double LearningMaxShiftFraction = 0.5;
    /// <summary>A lesson waits this many seconds at most for a second one…</summary>
    public const double LearningLessonLifetime = 600;
    /// <summary>…and at most this many wait at a time.</summary>
    public const int LearningLessonsKept = 3;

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
        // What waited for a second opinion was about the profile before.
        lessons.Clear();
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
        lessons.Clear();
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
            classification = profile.Model.Classify(CorrectedForPosture(smoothed, profile));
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
        if (!Settings.LearnFromMouse)
        {
            attempt = null;
            lessons.Clear();
        }
        else if (jump is null)
        {
            learnedProfile = Learn(crossedByHand, cursorScreen, smoothed, now, environment, profile);
        }
        else if (attempt is { } gathered)
        {
            // The cursor is about to leave under its own power, which ends the
            // gathering. What was gathered until now is still worth hearing:
            // after a change of posture the cursor is often taken away again
            // before the two seconds are up.
            attempt = null;
            if (!environment.Activity.MouseButtonDown)
            {
                learnedProfile = Conclude(gathered, now, environment, profile);
            }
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

    // What is learned, and why this and nothing more.
    //
    // A calibration goes stale when the user sits differently: they lean
    // back, roll the chair along, raise the desk. That moves what the camera
    // measures for EVERY display by about the same amount. So one thing is
    // learned for the whole desk: a shift, CalibrationProfile.LearnedShift,
    // which is taken off the measurements before the model is asked which
    // display they belong to. The model itself (the dots of the calibration
    // and the patches fitted to them) is never touched.
    //
    // The teacher is the hand. When a look was not followed, the user carries
    // the cursor across and puts it where they are looking. The calibration
    // says what the camera should measure for that place; the difference to
    // what it does measure is the lesson.
    //
    // A hand can also lie: the cursor is pushed out of the way, or a slider is
    // dragged on one display while the eyes are on the other. So:
    //  - a small difference teaches nothing: the look was missed for some
    //    other reason, and the calibration is as good as it was;
    //  - a difference larger than any change of posture is not believed;
    //  - nothing changes until two crossings have asked for the same shift,
    //    and one of them must have been clear (see Lesson.Clear);
    //  - each change goes only part of the way, at most once in ten seconds,
    //    and the shift as a whole is bounded.
    // And it is easy to undo: as soon as one crossing shows the camera
    // measuring just what the calibration expects, the shift is dropped at
    // once, and a new calibration starts without one.

    /// <summary>
    /// The measurements as they would have been in the posture of the
    /// calibration: the learned shift taken off. Unchanged while learning is
    /// switched off, so that switching it off gives exactly the calibration.
    /// </summary>
    private IReadOnlyList<double> CorrectedForPosture(IReadOnlyList<double> values, CalibrationProfile profile) =>
        LookLeapAssistant.AsCalibrated(values, profile, Settings);

    /// <summary>
    /// Gathers what the camera measures while the user works on a display
    /// they have just carried the cursor to by hand. Returns the updated
    /// profile in the step in which that changed what is learned.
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
                attempt = (crossedTo, now, new double[GazeFeatures.Count], new double[GazeFeatures.Count], 0);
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
                current.Squares[i] += measurements[i] * measurements[i];
            }
            current.Frames += 1;
            attempt = current;
        }
        if (!(age >= LearningEnd)) return null;

        // The gathering is over. Either a lesson comes out of it now or nothing does.
        attempt = null;
        if (activity.MouseButtonDown) return null;
        return Conclude(current, now, environment, profile);
    }

    /// <summary>
    /// Turns what was gathered into a lesson, and the lesson, if a second one
    /// agrees with it, into a change of the learned shift. Returns the updated
    /// profile when the shift changed.
    /// </summary>
    private CalibrationProfile? Conclude(
        (string ScreenID, double Start, double[] Sum, double[] Squares, int Frames) gathered,
        double now, EngineContext environment, CalibrationProfile profile)
    {
        var model = profile.Model;
        var region = model.Regions.FirstOrDefault(r => r.ScreenID == gathered.ScreenID);
        var screen = environment.Layout.ScreenWithID(gathered.ScreenID);
        if (gathered.Frames < LearningMinimumFrames
            || !(now - lastLearned >= LearningMinimumGap)
            || region is null || screen is null)
        {
            return null;
        }

        double frames = gathered.Frames;
        var mean = gathered.Sum.Select(sum => sum / frames).ToArray();
        // A head that was turning while the frames were gathered was on its
        // way somewhere: their average is a place nobody looked at.
        var wobble = 0.0;
        foreach (var i in model.ActiveFeatures)
        {
            var variance = Numbers.Max(gathered.Squares[i] / frames - mean[i] * mean[i], 0);
            wobble += variance / (model.Scale[i] * model.Scale[i]);
        }
        wobble = Math.Sqrt(wobble / Math.Max(model.ActiveFeatures.Count, 1));
        if (!(wobble <= LearningSteadiness)) return null;

        // What the calibration expects the camera to measure while the user
        // looks at the place where they have put the cursor. A display with
        // too few dots for a patch has no such expectation and teaches nothing.
        var (u, v) = screen.Frame.Normalised(environment.Cursor);
        var expected = model.Expected(region, u, v);
        if (expected is null) return null;

        var zeros = new double[GazeFeatures.Count];
        var corrected = CorrectedForPosture(mean, profile);
        var difference = new double[GazeFeatures.Count];
        foreach (var i in model.ActiveFeatures) difference[i] = corrected[i] - expected[i];
        var size = model.ScaledDistance(difference, zeros);
        // The margin within which a frame counts as "on" a display is also
        // the margin within which the measurements count as "where the
        // cursor is": the hand is not put down more exactly than that.
        var margin = model.OnScreenLimit(region);
        // Nothing to learn: the camera already measures what is expected.
        // The look was missed for another reason (a glance too short, a
        // blurred frame, the hand on the mouse).
        if (!(size > margin)) return null;

        if (profile.LearnedShift is not null && model.ScaledDistance(mean, expected) <= margin)
        {
            // Without the learned shift the measurements are just what the
            // calibration expects: the user sits as they did when it was
            // made. Going back to the calibration needs no second opinion.
            var restored = profile with { LearnedShift = null };
            Profile = restored;
            lessons.Clear();
            lastLearned = now;
            return restored;
        }

        // The largest shift there is any use in learning.
        var most = LearningMaxShiftFraction * model.TypicalSpan;
        if (!(size <= most)) return null;

        var near = model.Distance(corrected, region).Distance;
        var onSomeDisplay = model.Classify(corrected)?.OnScreen ?? false;
        var clear = near <= margin
            || (!onSomeDisplay && near <= LearningMaxDistanceFraction * model.SpanOf(region));
        var lesson = new Lesson(now, difference, clear);

        lessons.RemoveAll(other => now - other.Time > LearningLessonLifetime);
        var agreeing = lessons
            .Where(other => model.ScaledDistance(other.Shift, lesson.Shift) <= LearningAgreement)
            .ToArray();
        if (agreeing.Length == 0 || !(clear || agreeing.Any(other => other.Clear)))
        {
            // The first to say so, or nobody clear has said so yet: remember it and wait.
            lessons.Add(lesson);
            if (lessons.Count > LearningLessonsKept) lessons.RemoveAt(0);
            return null;
        }

        // Two or more crossings ask for the same shift. Go part of the way
        // to their average.
        var average = lesson.Shift.ToArray();
        foreach (var other in agreeing)
        {
            foreach (var i in model.ActiveFeatures) average[i] += other.Shift[i];
        }
        var shift = profile.LearnedShift is { } learned && learned.Count == zeros.Length
            ? learned.ToArray()
            : new double[GazeFeatures.Count];
        foreach (var i in model.ActiveFeatures)
        {
            shift[i] += LearningRate * average[i] / (agreeing.Length + 1);
        }
        var length = model.ScaledDistance(shift, zeros);
        if (length > most)
        {
            foreach (var i in model.ActiveFeatures) shift[i] *= most / length;
        }

        var updated = profile with { LearnedShift = shift };
        Profile = updated;
        lessons.Clear();
        lastLearned = now;
        return updated;
    }
}
