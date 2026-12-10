using System.Diagnostics;

namespace LookLeap.App;

/// <summary>
/// The one clock for frames, dwell times and cooldowns: seconds that only
/// ever go forward, unaffected by the user or the network changing the time
/// of day.
/// </summary>
internal static class Clock
{
    public static double Now => (double)Stopwatch.GetTimestamp() / Stopwatch.Frequency;
}
