using LookLeap.Core;

namespace LookLeap.App;

/// <summary>
/// How the recorded footage stands in for a user of the eye features, in the
/// automated end-to-end run and in the scenario test that rehearses it.
///
/// The head-turn clips hold one pose per screen, so by themselves they say
/// nothing about where on a screen the person looks. During the calibration
/// of the eye part some dots on screen 2 are therefore shown other footage:
/// the bottom row the frames of looking down, and dots on the left the blink
/// clip's open-eyed face. Looking down then means "the bottom of screen 2",
/// and the blink clip's face "the left of screen 2".
/// </summary>
internal static class EyeFootage
{
    /// <summary>The screen (1 = leftmost) the cursor is on when the scrolling is tried.</summary>
    public const int Screen = 2;
    /// <summary>Dots further left than this share of the screen are shown the blink clip's face.</summary>
    public const double BlinkFaceLeftOf = 0.4;
    /// <summary>Dots lower than this share of the screen are shown the frames of looking down.</summary>
    public const double LookDownBelow = 0.7;

    /// <summary>The head raised: the footage screen 2 is calibrated with.</summary>
    public static readonly Scenario.Stretch LookAhead = new("B", 61, 73);
    /// <summary>The head bowed.</summary>
    public static readonly Scenario.Stretch LookDown = new("B", 46, 57);

    /// <summary>
    /// The frames to show for <paramref name="dot"/> instead of its screen's
    /// own, or null to leave the screen's own.
    /// </summary>
    public static IReadOnlyList<string>? StandIn(
        CalibrationPoint dot, int screenNumber, string clipsFolder, BlinkFootage? blink)
    {
        if (screenNumber != Screen) return null;
        if (dot.V > LookDownBelow) return Scenario.FramePaths(LookDown, clipsFolder);
        if (dot.U < BlinkFaceLeftOf && blink is not null
            && blink.Clips.TryGetValue("plain", out var clip) && clip.Open.Count > 0)
        {
            var (first, last) = clip.Open[0];
            return Enumerable.Range(first, last - first + 1).Select(number => blink.FramePath(clip.Name, number)).ToArray();
        }
        return null;
    }
}
