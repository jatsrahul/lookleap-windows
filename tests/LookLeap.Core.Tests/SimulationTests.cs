using System.Globalization;
using Xunit.Abstractions;

namespace LookLeap.Core.Tests;

/// <summary>
/// Whole-engine runs against the simulated desks. Thirty simulated minutes per
/// desk; the seed is fixed, so a failure is reproducible. Same desks, seeds and
/// limits as the Mac engine's tests.
/// </summary>
public class SimulationTests(ITestOutputHelper output)
{
    /// <summary>The line the Mac tests print for a session, so the two can be laid side by side.</summary>
    internal static string Line(string name, SimResult r) => string.Format(
        CultureInfo.InvariantCulture,
        "SIM {0,-26} grade={1,-9} set={2,-14} followed={3}/{4} ({5:F1}%) stray/h={6:F1} transit={7} "
        + "glanceJumps={8} p50={9:F0}ms p95={10:F0}ms",
        name, LookLeapJson.Name(r.Grade), r.FeatureSet, r.Followed, r.Opportunities, r.Accuracy * 100,
        r.StrayPerHour, r.TransitHops, r.GlanceJumps, r.Percentile(0.5) * 1000, r.Percentile(0.95) * 1000);

    private void Check(
        Desk desk, double minutes = 30, ulong seed = 2026, LookLeapSettings? settings = null,
        double minAccuracy = 0.97, double maxStrayPerHour = 2, double maxP95 = 0.9)
    {
        var r = DeskSimulator.Run(desk, minutes, seed, settings);
        output.WriteLine(Line(desk.Name, r));
        Assert.True(r.Opportunities > 20, "the script should contain real work");
        Assert.True(r.Accuracy >= minAccuracy, $"looks that the cursor followed: {r.Accuracy}");
        Assert.True(r.StrayPerHour <= maxStrayPerHour, $"jumps nobody asked for, per hour: {r.StrayPerHour}");
        Assert.True(r.Percentile(0.95) <= maxP95, $"95th percentile look-to-jump time: {r.Percentile(0.95)}");
    }

    [Fact]
    public void TwoSideBySide() => Check(Desk.TwoSideBySide);

    // A head turning from the left screen to the right one sweeps across the
    // middle one, so three screens are a little slower and miss a little more.
    [Fact]
    public void ThreeScreens() => Check(Desk.ThreeScreens, minAccuracy: 0.95, maxP95: 1.1);

    [Fact]
    public void LaptopBelowMonitor() => Check(Desk.LaptopBelowMonitor);

    [Fact]
    public void CameraOffCentre() => Check(Desk.CameraOffCentre);

    [Fact]
    public void NoisyEyesBehindGlasses() => Check(Desk.TwoSideBySide with
    {
        Name = "glasses_noisy_eyes",
        Noise = new SensorNoise { EyeX = 0.25, EyeY = 0.25 },
    });

    [Fact]
    public void PoseInCoarseSteps() => Check(
        Desk.ThreeScreens with { Name = "pose_in_steps", PoseStep = 0.6 },
        // Degraded mode: the stepped pose is left out and only the two
        // landmark features remain. It must stay usable, not perfect.
        minAccuracy: 0.93, maxStrayPerHour: 20, maxP95: 1.2);

    [Fact]
    public void OneFrameInFiveLost() => Check(
        Desk.TwoSideBySide with { Name = "frames_lost_20pct", Dropout = 0.2 }, maxP95: 1.1);

    [Fact]
    public void PersonWhoMovesMostlyTheirEyes() => Check(
        Desk.TwoSideBySide with { Name = "eyes_do_most", HeadShareX = 0.35, HeadShareY = 0.3 },
        // The head carries a third of the look, so looks that land close to
        // the border between the screens are missed more often.
        minAccuracy: 0.90, maxP95: 1.3);

    [Fact]
    public void RelaxedSettingIsSlowerButNotWorse() => Check(
        Desk.TwoSideBySide with { Name = "relaxed_setting" },
        settings: new LookLeapSettings { Responsiveness = Responsiveness.Relaxed }, maxP95: 1.4);

    [Fact]
    public void DifferentSeedsAgree()
    {
        foreach (var seed in new ulong[] { 1, 2, 3 })
        {
            Check(
                Desk.ThreeScreens with { Name = $"three_screens_seed{seed}" },
                minutes: 15, seed: seed, minAccuracy: 0.95, maxP95: 1.1);
        }
    }
}
