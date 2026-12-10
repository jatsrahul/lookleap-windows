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
}
