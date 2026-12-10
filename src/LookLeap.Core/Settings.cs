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
    /// Keep the calibration up to date by itself: when the user carries the
    /// cursor to another display by hand and goes on working there, what the
    /// camera sees at that moment is added to the calibration of that display.
    /// </summary>
    public bool LearnFromMouse { get; init; } = true;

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
