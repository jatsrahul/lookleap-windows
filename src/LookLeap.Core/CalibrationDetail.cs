namespace LookLeap.Core;

/// <summary>How many dots a calibration shows on every display.</summary>
public enum CalibrationDetail
{
    /// <summary>One dot per display: enough to tell the displays apart, nothing more.</summary>
    Quick,
    /// <summary>Five dots per display: what telling "which display" needs.</summary>
    Standard,
    /// <summary>Nine dots per display, a 3 x 3 grid: what "where on the display" needs.</summary>
    Precise,
}

public static partial class CalibrationPlan
{
    /// <summary>
    /// The nine dots of the finer calibration: the five standard dots in
    /// their usual order (centre first, then the corners), then the middle of
    /// each edge. A corner dot says what the camera sees for one corner; the
    /// edge dots add a second and third reading of every row and column, so
    /// one unsteady dot spoils the fit of a display far less than it does
    /// with five.
    /// </summary>
    public static readonly IReadOnlyList<(double U, double V)> PreciseOffsets =
    [
        (0.5, 0.5), (0.15, 0.2), (0.85, 0.2), (0.85, 0.8), (0.15, 0.8),
        (0.5, 0.2), (0.85, 0.5), (0.5, 0.8), (0.15, 0.5),
    ];

    /// <summary>The offsets within one display for each level of detail.</summary>
    public static IReadOnlyList<(double U, double V)> Offsets(CalibrationDetail detail) => detail switch
    {
        CalibrationDetail.Quick => [StandardOffsets[0]],
        CalibrationDetail.Standard => StandardOffsets,
        _ => PreciseOffsets,
    };

    /// <summary>
    /// The dots for a layout at the asked level of detail. Standard and Quick
    /// give exactly the dots of <see cref="PointsFor"/>, in the same order, so
    /// a calibration with five dots is what it always was.
    /// </summary>
    public static IReadOnlyList<CalibrationPoint> Points(ScreenLayout layout, CalibrationDetail detail)
    {
        var chosen = Offsets(detail);
        // Left-to-right, then top-to-bottom, so the dots walk across the desk.
        var ordered = layout.Screens.OrderBy(s => s.Frame.X).ThenBy(s => s.Frame.Y);
        var points = new List<CalibrationPoint>();
        foreach (var screen in ordered)
        {
            foreach (var (u, v) in chosen) points.Add(new CalibrationPoint(screen.Id, u, v));
        }
        return points;
    }
}

public sealed partial record CalibrationProfile
{
    /// <summary>The fewest calibration dots per display for a profile to count as precise.</summary>
    public const int PreciseDotsPerScreen = 9;

    /// <summary>
    /// True when every display was calibrated with at least nine dots. Dots
    /// the engine learned from the mouse do not count: they say which display
    /// the user worked on, not which spot of it the user looked at.
    /// </summary>
    public bool IsPrecise =>
        Model.Regions.Count > 0 && Model.Regions.All(region =>
            Model.Targets.Count(t => t.ScreenID == region.ScreenID && !t.Learned) >= PreciseDotsPerScreen);
}
