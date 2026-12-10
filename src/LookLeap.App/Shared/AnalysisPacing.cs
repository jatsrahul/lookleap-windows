namespace LookLeap.App;

/// <summary>
/// How far apart two face analyses are kept.
///
/// The engine asks for a rate (about 10 a second at rest, 20 while a look is
/// being confirmed, 3 when nobody is there). On a slow PC that rate could eat
/// a whole processor core, so the gap is stretched by what one analysis
/// actually costs: analysis never takes more than a fifth of one core at
/// rest, or half for the fraction of a second in which a look is being
/// confirmed. A slow PC analyses fewer frames instead of using more power.
/// The same rule, with the same numbers, as in the Mac app.
/// </summary>
internal static class AnalysisPacing
{
    public const double RestingDuty = 0.2;
    public const double UrgentDuty = 0.5;
    /// <summary>The camera never needs to be read more often than this.</summary>
    public const double ShortestInterval = 1.0 / 30.0;

    /// <summary>
    /// Seconds from one analysis to the next: the wanted interval (a little
    /// less, so that a camera delivering exactly at that rate is not missed
    /// by a hair), stretched when analysis is slow.
    /// </summary>
    public static double Spacing(double interval, double cost, bool urgent) =>
        Math.Max(interval * 0.9, cost / (urgent ? UrgentDuty : RestingDuty));
}
