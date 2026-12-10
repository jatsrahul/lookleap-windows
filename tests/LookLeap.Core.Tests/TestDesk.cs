namespace LookLeap.Core.Tests;

/// <summary>The two-screen desk that most unit tests share.</summary>
internal static class TestDesk
{
    public static ScreenLayout TwoScreens() => new(
    [
        new ScreenInfo("A", "Left", new ScreenRect(0, 0, 1000, 800), IsMain: true),
        new ScreenInfo("B", "Right", new ScreenRect(1000, 0, 1000, 800)),
    ]);

    /// <summary>The same desk with one screen changed.</summary>
    public static ScreenLayout With(this ScreenLayout layout, int index, Func<ScreenInfo, ScreenInfo> change)
    {
        var screens = layout.Screens.ToArray();
        screens[index] = change(screens[index]);
        return new ScreenLayout(screens);
    }

    /// <summary>
    /// What the camera sees for position (u, v) of a screen in <see cref="SimpleModel"/>:
    /// yaw runs from -0.5 to -0.1 across A and from 0.1 to 0.5 across B (the
    /// gap is the bezel), pitch from 0.15 at the top to -0.15 at the bottom.
    /// </summary>
    public static double[] Seen(string id, double u, double v) =>
        [(id == "A" ? -0.5 : 0.1) + 0.4 * u, 0.15 - 0.3 * v, 0, 0, 0, 0];

    /// <summary>
    /// Two screens side by side as a camera would see them. The noise is 0.02
    /// in yaw and pitch, so one noise unit is 0.02 and a screen measures 25
    /// noise units from corner to corner.
    /// </summary>
    public static GazeModel SimpleModel()
    {
        var targets = new List<TargetStats>();
        foreach (var id in new[] { "A", "B" })
        {
            foreach (var (u, v) in CalibrationPlan.StandardOffsets)
            {
                targets.Add(new TargetStats(id, u, v, Seen(id, u, v), [0.0004, 0.0004, 0, 0, 0, 0], 20));
            }
        }
        return GazeModel.Fit(targets, FeatureSet.Candidates[0])!;
    }

    public static CalibrationProfile Profile(ScreenLayout layout, GazeModel? model = null) => new(
        layout.Signature, "cam", DateTimeOffset.UnixEpoch, model ?? SimpleModel(),
        new CalibrationQuality(1, new Dictionary<string, double>(), "head"));

    public static Classification Looking(string at, double separation = 8, bool onScreen = true, bool away = false) =>
        new(at, 0.5, at == "A" ? "B" : "A", 0.5 + separation, separation, onScreen, away);

    public static double[] Yaw(double yaw) => [yaw, 0, 0, 0, 0, 0];
}
