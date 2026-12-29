using System.Globalization;
using LookLeap.Core;

namespace LookLeap.App;

/// <summary>
/// How good or bad something in the control panel is; decides the colour of
/// the dot in front of it.
/// </summary>
internal enum PanelLevel
{
    /// <summary>Green.</summary>
    Good,
    /// <summary>Amber.</summary>
    Fair,
    /// <summary>Red.</summary>
    Bad,
    /// <summary>Grey: not in use.</summary>
    Idle,
}

/// <summary>
/// The wording of the control panel that depends on state. Kept apart from
/// the windows so that the words can be checked by a test on any machine, and
/// so that the Mac and Windows panels can be compared line by line.
/// </summary>
internal static class PanelText
{
    public const string NotCalibrated = "Not calibrated for these displays";
    public const string NoJumps = "No jumps yet";
    public const string EdgeCaption = "Eager jumps sooner at the border between screens.";
    public const string ShortcutName = "Ctrl+Alt+Shift+F9";
    public const string SendWindowShortcutName = "Ctrl+Alt+Shift+F10";
    public const string ScrollShortcutName = "Ctrl+Alt+Shift+F11";

    /// <summary>"Excellent", "Good", "Fair", "Poor".</summary>
    public static string GradeName(CalibrationGrade grade) => grade switch
    {
        CalibrationGrade.Excellent => "Excellent",
        CalibrationGrade.Good => "Good",
        CalibrationGrade.Fair => "Fair",
        _ => "Poor",
    };

    /// <summary>A share as a whole percentage, halves rounded up as on the Mac: 0.985 is "99".</summary>
    public static string Percent(double share) =>
        ((int)Math.Round(share * 100, MidpointRounding.AwayFromZero)).ToString(CultureInfo.InvariantCulture);

    /// <summary>"Calibration: Excellent, 99%"</summary>
    public static string Calibration(CalibrationQuality quality) =>
        $"Calibration: {GradeName(quality.Grade)}, {Percent(quality.Accuracy)}%";

    public static PanelLevel LevelOf(CalibrationGrade grade) => grade switch
    {
        CalibrationGrade.Excellent or CalibrationGrade.Good => PanelLevel.Good,
        CalibrationGrade.Fair => PanelLevel.Fair,
        _ => PanelLevel.Bad,
    };

    /// <summary>
    /// The short names on the speed control (the engine's own titles also
    /// carry the number, which the panel shows in the caption instead).
    /// </summary>
    public static string TitleOf(Responsiveness speed) => speed switch
    {
        Responsiveness.Instant => "Instant",
        Responsiveness.Fast => "Fast",
        Responsiveness.Balanced => "Balanced",
        _ => "Relaxed",
    };

    /// <summary>"A look must last 0.2 s before the cursor follows."</summary>
    public static string SpeedCaption(Responsiveness speed) =>
        $"A look must last {speed.Dwell().ToString("0.##", CultureInfo.InvariantCulture)} s before the cursor follows.";

    /// <summary>The engine's running totals: "12 jumps · 1 undone", or "No jumps yet".</summary>
    public static string Stats(int jumps, int undone) =>
        jumps > 0 ? $"{jumps} {(jumps == 1 ? "jump" : "jumps")} · {undone} undone" : NoJumps;

    // Where the cursor lands

    public const string LandingLabel = "Cursor lands";

    /// <summary>The names on the three-way landing control.</summary>
    public static string TitleOf(JumpTarget landing) => landing switch
    {
        JumpTarget.LastPosition => "Last spot",
        JumpTarget.Gaze => "Where I look",
        _ => "Middle",
    };

    /// <summary>The line under the landing control, for the choice in force.</summary>
    public static string LandingCaption(JumpTarget landing) => landing switch
    {
        JumpTarget.LastPosition => "Back where you left it on that screen.",
        JumpTarget.Gaze => "In the part of the screen you are looking at. A camera cannot find the exact spot; "
            + "your hand does the last few centimetres.",
        _ => "Always the middle of the screen.",
    };

    // The card "Eyes (beta)"

    public const string EyesTitle = "Eyes (beta)";
    public const string AllEyesButton = "Turn on all eye features";
    public const string FollowInsideTitle = "Follow my eyes inside a screen";
    public const string FollowInsideCaption =
        "When your look rests somewhere new and your hands are off, the cursor goes there. "
        + "Turn your head a little: a webcam reads the head better than the eyes.";
    public const string WarpOnTouchTitle = "Bring the cursor to where I look when I touch the mouse";
    public const string WarpOnTouchCaption = "Inside one screen. The cursor stays still until your hand moves.";
    public const string BlinkScrollTitle = "Scroll with my eyes";
    public const string SendWindowTitle = "Send window to the screen I'm facing";
    public const string ShortcutTaken = "The shortcut is in use by another app.";
    public const string FocusWindowTitle = "Also bring that window to the front";

    public const string FocusWindowCaption =
        "After a jump, the window under the cursor comes forward and takes the keyboard.";

    /// <summary>The line under "Scroll with my eyes"; the blink works even when another app owns the shortcut.</summary>
    public static string ScrollCaption(bool taken) =>
        "Double blink slowly" + (taken ? "" : ", or press " + ScrollShortcutName)
        + ", then look up or down. Do it again or touch the mouse to stop. Uses more battery."
        + (taken ? $" The shortcut {ScrollShortcutName} is in use by another app." : "");

    public static string SendWindowCaption(bool taken) =>
        taken ? ShortcutTaken : $"Press {SendWindowShortcutName}.";

    // A calibration that is too coarse for the eye features

    public const string HeldBack = "Eye features are waiting for a new calibration";
    public const string HeldBackTitle = "Your eye features need a new calibration";
    public const string HeldBackBody =
        "This calibration was made with five dots per screen. Scrolling, landing where you look and "
        + "following your eyes need nine, so they cannot work yet. It takes about twenty seconds per screen.";
    /// <summary>The amber line on the Eyes card.</summary>
    public const string HeldBackLine = "These are waiting for a new calibration.";
    public const string CalibrateNow = "Calibrate now";
    public const string Later = "Later";
    public const string CalibrateButton = "Calibrate…";

    // The calibration's pages

    public const string CalibrationTiming = "Nine dots per screen, about twenty seconds each.";

    /// <summary>The line on the result page that says what happens to the calibration.</summary>
    /// <param name="secondsLeft">Seconds until it saves itself; null when it never does (a poor result).</param>
    public static string SaveNotice(int? secondsLeft) =>
        (secondsLeft is { } seconds
            ? $"Saving in {seconds}…  Press Enter, Space or click to save now."
            : "Press Enter, Space or click to save it anyway.")
        + "\nR to try again.  Esc to throw it away.";

    // While scrolling

    /// <summary>On the pill near the cursor.</summary>
    public const string ScrollPill = "Scrolling · double blink to stop";
    public const string ScrollingStatus = "Scrolling with your eyes";

    // Send window: why nothing happened

    public const string FacingUnknown = "Can't tell which screen you're facing";
    public const string AlreadyThere = "Already on the screen you're facing";
    public const string MoveRefused = "Windows didn't let me move that window (is it running as administrator?)";
    public const string NoWindow = "No window to send";

    // Live preview

    /// <summary>"Looking at: 62% across, 40% down (steady)"</summary>
    public static string PreviewGaze(double? u, double? v, bool steady) => u is { } across && v is { } down
        ? $"Looking at: {Percent(across)}% across, {Percent(down)}% down ({(steady ? "steady" : "moving")})"
        : "Looking at: not known";

    public static string PreviewEyes(double? openness) => openness is { } open && double.IsFinite(open)
        ? "Eyes: open " + open.ToString("0.00", CultureInfo.InvariantCulture)
        : "Eyes: not readable";

    public static string PreviewScrollMode(bool on) => "Scroll mode: " + (on ? "on" : "off");
}
