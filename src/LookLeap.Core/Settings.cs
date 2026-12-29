namespace LookLeap.Core;

/// <summary>How long a look has to last before the cursor follows it.</summary>
public enum Responsiveness
{
    Instant,
    Fast,
    Balanced,
    Relaxed,
}

public static class ResponsivenessValues
{
    public static double Dwell(this Responsiveness value) => value switch
    {
        Responsiveness.Instant => 0.10,
        Responsiveness.Fast => 0.20,
        Responsiveness.Balanced => 0.35,
        _ => 0.60,
    };

    /// <summary>
    /// How often frames are analysed while the user rests on one screen. A new
    /// look is noticed at the next analysed frame, so this is part of the delay.
    /// </summary>
    public static double IdleInterval(this Responsiveness value) => value switch
    {
        Responsiveness.Instant => 1.0 / 15.0,
        Responsiveness.Fast => 1.0 / 10.0,
        Responsiveness.Balanced => 1.0 / 8.0,
        _ => 1.0 / 5.0,
    };

    public static string Title(this Responsiveness value) => value switch
    {
        Responsiveness.Instant => "Instant (0.1 s)",
        Responsiveness.Fast => "Fast (0.2 s)",
        Responsiveness.Balanced => "Balanced (0.35 s)",
        _ => "Relaxed (0.6 s)",
    };
}

/// <summary>
/// How far past the edge of the current screen a look has to land before it
/// counts, in units of measurement noise.
/// </summary>
public enum Sensitivity
{
    /// <summary>Jumps sooner near the border between screens; may jump on a look at the bezel.</summary>
    Eager,
    Normal,
    /// <summary>Waits for a look well inside the other screen.</summary>
    Careful,
}

public static class SensitivityValues
{
    public static double MinSeparation(this Sensitivity value) => value switch
    {
        Sensitivity.Eager => 0.75,
        Sensitivity.Normal => 1.5,
        _ => 2.5,
    };

    public static string Title(this Sensitivity value) => value switch
    {
        Sensitivity.Eager => "Eager",
        Sensitivity.Normal => "Normal",
        _ => "Careful",
    };
}

/// <summary>
/// Everything the user can change. Stored as JSON; unknown or missing keys
/// fall back to the defaults, so an older file keeps working after an update.
/// </summary>
public sealed record LookLeapSettings
{
    /// <summary>The master switch in the menu.</summary>
    public bool Enabled { get; init; } = true;
    /// <summary>Unique ID of the chosen camera; null means the system default camera.</summary>
    public string? CameraID { get; init; }
    public Responsiveness Responsiveness { get; init; } = Responsiveness.Fast;
    public Sensitivity Sensitivity { get; init; } = Sensitivity.Normal;
    public JumpTarget JumpTarget { get; init; } = JumpTarget.LastPosition;
    /// <summary>Draw a short ring around the cursor after a jump so the eye finds it.</summary>
    public bool ShowJumpHighlight { get; init; } = true;
    /// <summary>Also bring the window under the cursor to the front.</summary>
    public bool FocusWindowAfterJump { get; init; }
    /// <summary>Do nothing while the user looks at a phone, the desk or another person.</summary>
    public bool IgnoreLookingAway { get; init; } = true;
    /// <summary>Seconds after a manual mouse movement during which the cursor never jumps.</summary>
    public double MouseGrace { get; init; } = 1.0;
    /// <summary>Register the global pause/resume shortcut.</summary>
    public bool HotkeyEnabled { get; init; } = true;
    /// <summary>Keep the camera off while the computer runs on battery.</summary>
    public bool PauseOnBattery { get; init; }
    /// <summary>
    /// Ask GitHub once a day whether a newer release exists. This is the only
    /// network request the app ever makes; off means it makes none.
    /// </summary>
    public bool CheckForUpdates { get; init; } = true;
    /// <summary>
    /// Keep the calibration up to date by itself. When a look was not
    /// followed and the user carries the cursor across by hand, the engine
    /// compares what the camera measures with what the calibration expects
    /// for the place the cursor was put. When two such corrections agree, it
    /// concludes that the user sits differently now and shifts the
    /// measurements for the whole desk accordingly (see <see cref="LookLeapEngine"/>).
    /// </summary>
    public bool LearnFromMouse { get; init; } = true;
    /// <summary>
    /// Bring the cursor to where the user looks when the hand starts moving
    /// the mouse after a pause (inside one display). Off unless asked for.
    /// </summary>
    public bool WarpOnTouch { get; init; }
    /// <summary>
    /// Let the cursor follow the look from one place to another inside a
    /// display, whenever the look comes to rest and the hands are off the
    /// mouse and the keyboard. Off unless asked for.
    /// </summary>
    public bool FollowInside { get; init; }
    /// <summary>
    /// Two deliberate blinks (or a shortcut) start scrolling by looking up or
    /// down. Off unless asked for; while it is on, frames are analysed more often.
    /// </summary>
    public bool BlinkScroll { get; init; }
    /// <summary>
    /// Register the global shortcut that sends the frontmost window to the
    /// display the user is facing. Off unless asked for.
    /// </summary>
    public bool SendWindowHotkey { get; init; }

    /// <summary>
    /// True when a switch is on that has to know where on a display the user
    /// looks, not only which display. That takes the calibration with nine
    /// dots per display. One saved by version 0.2 or earlier may have five.
    /// </summary>
    public bool NeedsPreciseCalibration =>
        JumpTarget == JumpTarget.Gaze || WarpOnTouch || FollowInside || BlinkScroll;

    /// <summary>The switching rules these settings ask for.</summary>
    public SwitchConfig SwitchConfig => new(
        Dwell: Responsiveness.Dwell(),
        Cooldown: 0.6,
        MouseGrace: MouseGrace,
        // Moving only the cursor while the user types is harmless (macOS and
        // Windows hide it then anyway). Moving keyboard focus is not.
        TypingGrace: FocusWindowAfterJump ? 2.0 : 0,
        GapTolerance: 0.25,
        MinSeparation: Sensitivity.MinSeparation(),
        RespectLookAway: IgnoreLookingAway);
}
