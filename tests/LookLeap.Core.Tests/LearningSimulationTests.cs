using System.Globalization;
using Xunit.Abstractions;

namespace LookLeap.Core.Tests;

/// <summary>
/// Does learning from the mouse earn its keep? Thirty simulated minutes at a
/// desk; half-way through, the person's posture changes by nine degrees of
/// azimuth (they lean over, or roll the chair along), so the calibration no
/// longer fits. Whenever the cursor has not followed a look within a second
/// and a half, the person moves it across by hand, as people do. The same
/// session is run with learning on and with learning off, and the looks of
/// the last ten minutes are counted: by then learning has had its chance.
/// </summary>
public class LearningSimulationTests(ITestOutputHelper output)
{
    /// <param name="Followed">Looks followed in the last third of the session.</param>
    /// <param name="Opportunities">Looks in all in the last third of the session.</param>
    private sealed record Outcome(SimResult Result, int Followed, int Opportunities)
    {
        public double Share => Opportunities == 0 ? 1 : (double)Followed / Opportunities;
    }

    private Outcome Session(Desk desk, bool learning, ulong seed = 2026)
    {
        const double minutes = 30.0;
        desk = desk with
        {
            Name = desk.Name + (learning ? "_learning_on" : "_learning_off"),
            PostureShift = (minutes * 60 / 2, 9),
        };
        var settings = new LookLeapSettings { LearnFromMouse = learning };
        var r = DeskSimulator.Run(desk, minutes, seed, settings, handAfter: 1.5);
        var late = r.FollowedFrom(minutes * 60 * 2 / 3);
        var outcome = new Outcome(r, late.Followed, late.Opportunities);
        output.WriteLine(SimulationTests.Line(desk.Name, r) + string.Format(
            CultureInfo.InvariantCulture, " lastThird={0}/{1} ({2:F1}%) byHand={3} learned={4}",
            outcome.Followed, outcome.Opportunities, outcome.Share * 100, r.HandMoves, r.LearnedDots));
        return outcome;
    }

    /// <summary>
    /// A laptop under an external display. A sideways change of posture moves
    /// what the camera sees off both displays to the side. Each look that is
    /// then missed and made good by hand widens the display the hand went to,
    /// and nothing lies in the way of that.
    /// </summary>
    [Fact]
    public void LearningFromTheMouseFollowsAChangeOfPosture()
    {
        var on = Session(Desk.LaptopBelowMonitor, learning: true);
        var off = Session(Desk.LaptopBelowMonitor, learning: false);
        Assert.True(on.Opportunities > 20, "the last third should contain real work");
        Assert.True(on.Result.LearnedDots > 0, "the session should give something to learn from");
        Assert.Equal(0, off.Result.LearnedDots);
        Assert.True(on.Share >= off.Share, "learning must not make things worse");
        Assert.True(on.Share >= 0.90, $"looks followed in the last third, with learning: {on.Share}");
    }

    /// <summary>
    /// The same change of posture where displays stand side by side. This is a
    /// record of what was measured, not a claim: here learning does NOT reach
    /// the 90 percent asked of it above, and on two displays side by side it
    /// was not better than no learning at all (seed 2026: 38 of 43 looks with
    /// learning, 39 of 43 without).
    ///
    /// The reason can be read off the model. The display the hand went to
    /// grows towards where the camera now sees the user. Its neighbour learns
    /// nothing, because looks at the neighbour's near side are still followed
    /// and so nobody carries the cursor there by hand. The neighbour therefore
    /// keeps its old place, the two now overlap, and a look into the overlap
    /// belongs to neither. Wrong jumps become rarer; missed looks do not.
    ///
    /// Nothing is asserted about the share of looks followed, so that the
    /// numbers stay honest. They are printed on every run.
    /// </summary>
    [Fact]
    public void LearningFromTheMouseDoesNotRepairDisplaysSideBySide()
    {
        foreach (var desk in new[] { Desk.TwoSideBySide, Desk.ThreeScreens, Desk.CameraOffCentre })
        {
            var on = Session(desk, learning: true);
            var off = Session(desk, learning: false);
            Assert.True(on.Opportunities > 20, "the last third should contain real work");
            Assert.True(on.Result.LearnedDots > 0);
            Assert.Equal(0, off.Result.LearnedDots);
        }
    }
}
