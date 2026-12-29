namespace LookLeap.Core;

/// <summary>
/// The engine with the "Assist" features around it.
///
/// The engine decides which display the user faces and when the cursor jumps
/// there. The assistant runs the engine on every step, hands its answer on,
/// and adds four things, each behind its own switch and each off unless the
/// user turned it on:
///
/// - Land where I look: a jump lands in the area of the display the user is
///   looking at, instead of where the cursor last was.
/// - Touch to appear: when the hand reaches for the mouse after a pause, the
///   cursor appears where the user has been looking, inside the same display.
/// - Follow inside a display: whenever the look comes to rest somewhere else
///   on the display and the hands are off, the cursor moves there.
/// - Scroll with a double blink: two deliberate blinks start scroll mode, in
///   which looking lower or higher scrolls the page.
///
/// All four need to know where on a display the user looks, which only a
/// calibration with nine dots per display can tell. With any other
/// calibration, and with every switch off, a step returns exactly what the
/// engine returned.
///
/// The app holds one of these where it used to hold a
/// <see cref="LookLeapEngine"/> and feeds it the same way: one
/// <see cref="Step"/> per analysed camera frame, or per timer tick with a null
/// sample when no face is visible.
/// </summary>
public sealed class LookLeapAssistant
{
    /// <summary>
    /// A blink is over in a few tenths of a second. To time one, frames must
    /// be analysed at least this often while "scroll with a double blink" is on…
    /// </summary>
    public const double BlinkWatchInterval = 1.0 / 20.0;
    /// <summary>…this often while the cursor follows the look inside a display…</summary>
    public const double FollowInterval = 1.0 / 12.0;
    /// <summary>…and this often while scroll mode is on, so that the page moves evenly.</summary>
    public const double ScrollInterval = 1.0 / 30.0;
    /// <summary>
    /// A double blink asks for scroll mode. If the look cannot be placed in
    /// that very step (the eyes have only just opened), the mode starts at
    /// the first step within this time in which it can.
    /// </summary>
    internal const double ScrollStartsWithin = 0.3;
    /// <summary>
    /// A shortcut asks for scroll mode just as clearly, and leaves more time:
    /// the hand has yet to leave the keys.
    /// </summary>
    internal const double ShortcutStartsWithin = 1.5;
    /// <summary>Letting go of the shortcut's keys is not a touch that ends scroll mode.</summary>
    internal const double ShortcutRelease = 0.7;

    private readonly GazeEstimator estimator = new();
    private readonly FollowInsideRule follow = new();
    /// <summary>Where on a display a look falls; made anew for every calibration.</summary>
    private PlaceModel? places;
    private readonly DoubleBlinkDetector blinks = new();
    private readonly TouchToAppear touch = new();
    private readonly ScrollController scroll = new();
    /// <summary>The display the user was last clearly facing, and when.</summary>
    private (string ScreenID, double At)? faced;
    /// <summary>When a double blink asked for scroll mode that has not started yet.</summary>
    private double? scrollAskedAt;
    /// <summary>True when it was the shortcut that asked for scroll mode.</summary>
    private bool askedByShortcut;
    /// <summary>The shortcut was pressed since the last step.</summary>
    private bool shortcutPressed;

    /// <summary>
    /// For measurements only: also place the look with a five-dot calibration,
    /// to compare it with nine dots. The app never sets this.
    /// </summary>
    internal bool PlacesLooksWithAnyPatch { get; set; }

    public LookLeapAssistant(LookLeapSettings settings, CalibrationProfile? profile = null)
    {
        Engine = new LookLeapEngine(settings, profile);
        places = profile is null ? null : new PlaceModel(profile.Model);
    }

    /// <summary>The engine inside. Feed and change it through the assistant, not directly.</summary>
    public LookLeapEngine Engine { get; }
    public AssistStats AssistStats { get; private set; }

    /// <summary>The engine's count of what became of the jumps.</summary>
    public JumpStats Stats => Engine.Stats;

    /// <summary>Passes through to the engine.</summary>
    public bool LowPower
    {
        get => Engine.LowPower;
        set => Engine.LowPower = value;
    }

    /// <summary>
    /// True when a switch is on that cannot work with the calibration in use,
    /// because it has fewer than nine dots per display. The app has to say so.
    /// </summary>
    public bool IsHeldBackByCalibration =>
        Engine.Settings.NeedsPreciseCalibration && Engine.Profile is { IsPrecise: false };

    /// <summary>The scroll shortcut was pressed: starts scroll mode, or ends it.</summary>
    public void ToggleScroll() => shortcutPressed = true;

    public void Update(LookLeapSettings settings)
    {
        Engine.UpdateSettings(settings);
        if (!settings.BlinkScroll)
        {
            // Switched off in the middle of scrolling: stop at once.
            EndScrolling();
            blinks.Reset();
        }
    }

    public void Update(CalibrationProfile? profile)
    {
        Engine.UpdateProfile(profile);
        places = profile is null ? null : new PlaceModel(profile.Model);
        follow.Reset();
        // Everything gathered so far was measured against the old calibration.
        estimator.Reset();
        blinks.Reset();
        EndScrolling();
        faced = null;
    }

    /// <summary>
    /// Forget everything that depends on the recent past (after sleep, after
    /// the camera changed, after tracking was switched back on).
    /// </summary>
    public void Reset()
    {
        Engine.Reset();
        estimator.Reset();
        blinks.Reset();
        touch.Reset();
        follow.Reset();
        EndScrolling();
        faced = null;
    }

    /// <summary>Start counting again from zero, the engine's counts and the assistant's.</summary>
    public void ResetStats()
    {
        Engine.ResetStats();
        AssistStats = new AssistStats();
    }

    public AssistOutput Step(FaceSample? sample, double now, EngineContext environment)
    {
        var output = Engine.Step(sample, now, environment);
        var settings = Engine.Settings;
        var layout = environment.Layout;
        var activity = environment.Activity;

        // The mouse is watched on every step, so that "it had rested" is
        // known the moment the switch is turned on.
        var reached = touch.HandHasJustReached(now, activity);
        if (output.Jump is not null)
        {
            touch.CursorWasMoved(now);
            follow.CursorWasMoved(now);
        }
        var shortcut = shortcutPressed;
        shortcutPressed = false;

        // The display the user is clearly facing: the engine's own test for
        // a look that may move the cursor. Frames without a clear answer (a
        // blink, the border between two displays) are bridged for a moment;
        // a look away from every display ends it at once.
        var facing = ClearlyFaced(output.Classification, settings);
        if (facing is not null)
        {
            faced = (facing, now);
        }
        else if (output.Classification?.Away == true)
        {
            faced = null;
        }
        else if (faced is { } last && now - last.At > GazeEstimator.GapTolerance)
        {
            faced = null;
        }

        // Where on a display the user looks can only be told with a
        // calibration of nine dots per display, made for these displays.
        // Without one there is nothing to add to the engine's answer.
        if (Engine.Profile is not { } profile || places is not { } placing || layout.Screens.Count < 2
            || profile.LayoutSignature != layout.Signature
            || !(profile.IsPrecise || PlacesLooksWithAnyPatch))
        {
            estimator.Reset();
            blinks.Reset();
            EndScrolling();
            return new AssistOutput
            {
                Engine = output, FacingScreenID = faced?.ScreenID, NextInterval = output.NextInterval,
            };
        }

        // Blinks are only watched while the switch for them is on.
        var doubleBlink = false;
        var blinking = false;
        if (settings.BlinkScroll && sample is not null)
        {
            doubleBlink = blinks.Note(sample.EyeOpenness, sample.Time);
            blinking = blinks.IsBlinking(sample.Time);
        }

        // Where the user looks. A frame taken in the middle of a blink says
        // nothing about that and is left out.
        GazeReading? reading;
        if (sample is not null && sample.IsFinite && !blinking)
        {
            var smoothed = estimator.Smooth(sample.Features, sample.Time);
            if (output.Classification?.Away == true)
            {
                // Looking at something that is not a display: there is no
                // place on a display to speak of, not even the last one.
                estimator.ForgetLook();
                reading = null;
            }
            else if ((facing ?? scroll.ScreenID) is { } id)
            {
                // In scroll mode a look at the border still says how high or
                // low the user looks, and the page should keep moving.
                reading = estimator.Place(AsCalibrated(smoothed, profile, settings), id, placing, layout, now);
            }
            else
            {
                reading = estimator.Nothing(now);
            }
        }
        else
        {
            reading = estimator.Nothing(now);
        }

        // Land where I look: the engine has decided to jump; only the place
        // changes. Without an estimate for that display its own point stands.
        if (output.Jump is { } jump && settings.JumpTarget == JumpTarget.Gaze
            && reading?.Estimate is { } look && look.ScreenID == jump.ScreenID)
        {
            output = output with { Jump = (jump.ScreenID, look.Point) };
            AssistStats = AssistStats with { GazeLandings = AssistStats.GazeLandings + 1 };
        }

        // Touch to appear. Never in the step of a jump, and never by the
        // touch that ends scroll mode: one touch, one effect.
        var wasScrolling = scroll.IsScrolling;
        ScreenPoint? warp = null;
        if (settings.WarpOnTouch && !wasScrolling
            && touch.Target(reached, now, environment, reading, placing, output.Jump is not null) is { } appear)
        {
            warp = appear;
            AssistStats = AssistStats with { Warps = AssistStats.Warps + 1 };
            touch.CursorWasMoved(now);
            follow.CursorWasMoved(now);
        }
        // Follow inside a display.
        if (settings.FollowInside && !wasScrolling && output.Jump is null && warp is null && scrollAskedAt is null
            && follow.Target(now, environment, reading, placing) is { } followed)
        {
            warp = followed;
            AssistStats = AssistStats with { Follows = AssistStats.Follows + 1 };
            touch.CursorWasMoved(now);
        }
        // While the hand moves the mouse the user looks at what it is doing.
        // Not in a step in which the cursor was moved for them: there the
        // hand's movement belongs to where the cursor was before.
        if (output.Jump is null && warp is null)
        {
            touch.NoteLook(reading, activity);
            if (activity.MouseButtonDown || activity.SecondsSinceMouseMove < 0.1) follow.NoteHand(reading);
        }

        // Scroll with a double blink.
        var lines = 0.0;
        var cursorScreen = layout.ScreenContaining(environment.Cursor)?.Id;
        if (!settings.BlinkScroll)
        {
            EndScrolling();
        }
        else if (wasScrolling)
        {
            var sinceStart = now - (scroll.StartedAt ?? now);
            // Any touch of the mouse or the keyboard since scroll mode began.
            var touched = activity.MouseButtonDown
                || Numbers.Min(activity.SecondsSinceMouseMove, activity.SecondsSinceKey)
                    < sinceStart - (askedByShortcut ? ShortcutRelease : 0);
            // The user has turned to another display: the engine has moved
            // the cursor there, or would have if nothing held it back.
            var turned = output.Jump is not null || cursorScreen != scroll.ScreenID
                || (output.PendingScreen is not null && output.DwellProgress >= 1);
            if (doubleBlink || shortcut || touched || turned)
            {
                EndScrolling();
            }
            else
            {
                lines = scroll.Step(reading, now);
            }
        }
        else
        {
            if (doubleBlink || shortcut)
            {
                scrollAskedAt = now;
                askedByShortcut = shortcut;
            }
            if (scrollAskedAt is { } asked)
            {
                var handsOff = askedByShortcut || (!activity.MouseButtonDown
                    && Numbers.Min(activity.SecondsSinceMouseMove, activity.SecondsSinceKey)
                        >= ScrollController.HandsOffFor);
                if (now - asked > (askedByShortcut ? ShortcutStartsWithin : ScrollStartsWithin)
                    || !handsOff || output.Jump is not null)
                {
                    scrollAskedAt = null;
                }
                else if (reading is { Fresh: true } seen && seen.Estimate.ScreenID == cursorScreen)
                {
                    // Scrolling goes to whatever is under the cursor, so the
                    // user must be looking at the display the cursor is on.
                    // And the start must be measured now, with open eyes.
                    var units = placing.Model(seen.Estimate.ScreenID) is { } place
                        ? place.Model.NoiseUnits((0.5, 0), (0.5, 1), place.Region)
                        : null;
                    scroll.Start(seen.Estimate.ScreenID, seen.Height, units ?? 0, now);
                    AssistStats = AssistStats with { ScrollSessions = AssistStats.ScrollSessions + 1 };
                    scrollAskedAt = null;
                }
            }
        }

        // While blinks must be seen, every frame counts and they must come
        // quickly; otherwise the engine's own rhythm stands.
        var interval = output.NextInterval;
        var reuse = true;
        if (settings.BlinkScroll)
        {
            interval = Numbers.Min(interval, scroll.IsScrolling ? ScrollInterval : BlinkWatchInterval);
            reuse = false;
        }
        if (settings.FollowInside)
        {
            // A look moved by the eyes alone changes very little of the picture.
            interval = Numbers.Min(interval, FollowInterval);
            reuse = false;
        }

        return new AssistOutput
        {
            Engine = output, Warp = warp, ScrollLines = lines, Scrolling = scroll.IsScrolling,
            Gaze = reading?.Estimate, FacingScreenID = faced?.ScreenID,
            NextInterval = interval, AllowStillFrameReuse = reuse,
        };
    }

    private void EndScrolling()
    {
        scroll.Stop();
        scrollAskedAt = null;
    }

    /// <summary>
    /// The measurements as they were when the calibration was made.
    ///
    /// With "learning from the mouse" on, the engine may have learned that the
    /// user sits differently now: <see cref="CalibrationProfile.LearnedShift"/>,
    /// by how much every measurement has moved. The engine takes that off
    /// before it asks the model which display the measurements belong to.
    /// Exactly the same has to happen before the model is asked where on a
    /// display they fall, or the place would be off by the very shift the
    /// engine has learned.
    /// </summary>
    internal static IReadOnlyList<double> AsCalibrated(
        IReadOnlyList<double> values, CalibrationProfile profile, LookLeapSettings settings)
    {
        if (!settings.LearnFromMouse || profile.LearnedShift is not { } shift || shift.Count != values.Count)
        {
            return values;
        }
        var corrected = values.ToArray();
        for (var i = 0; i < corrected.Length; i++) corrected[i] -= shift[i];
        return corrected;
    }

    /// <summary>
    /// The display a frame clearly shows the user facing, or null. "Clearly"
    /// is the engine's own test for a look that may move the cursor: on the
    /// display, not at the border to its neighbour, not away from all of them.
    /// </summary>
    internal static string? ClearlyFaced(Classification? classification, LookLeapSettings settings)
    {
        if (classification is not { } c || !c.OnScreen || c.Away
            || !(c.Separation >= settings.Sensitivity.MinSeparation()))
        {
            return null;
        }
        return c.Best;
    }
}
