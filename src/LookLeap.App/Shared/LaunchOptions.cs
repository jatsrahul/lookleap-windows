using LookLeap.Core;

namespace LookLeap.App;

/// <summary>
/// The developer switches on the command line. A build machine has one
/// display, no camera and nobody sitting at it; with these switches the real
/// app can still be run from end to end there. They change where input comes
/// from (which displays, which pictures), never the logic under test.
///
///   --test-layout split   report the two halves of the primary display as two displays
///   --replay &lt;folder&gt;     recorded footage in place of the camera
///   --autotest &lt;folder&gt;   drive the whole user journey, write pictures and a report, exit
///   --show-panel          open the control panel right after launch
/// </summary>
internal sealed record LaunchOptions
{
    public bool SplitLayout { get; init; }
    public string? ReplayFolder { get; init; }
    public string? AutotestFolder { get; init; }
    public bool ShowPanel { get; init; }
    /// <summary>What is wrong with the command line, in words; empty when it is fine.</summary>
    public IReadOnlyList<string> Problems { get; init; } = [];

    /// <summary>True when any developer switch was given.</summary>
    public bool IsActive => SplitLayout || ReplayFolder is not null || AutotestFolder is not null || ShowPanel;

    /// <summary>
    /// Reads the switches from the arguments after the program's own name.
    /// Arguments it does not know are left alone.
    /// </summary>
    public static LaunchOptions Parse(IReadOnlyList<string> arguments)
    {
        var split = false;
        string? replay = null;
        string? autotest = null;
        var panel = false;
        var problems = new List<string>();

        for (var index = 0; index < arguments.Count; index++)
        {
            var next = index + 1 < arguments.Count ? arguments[index + 1] : null;
            switch (arguments[index])
            {
                case "--test-layout":
                    if (next == "split")
                    {
                        split = true;
                        index++;
                    }
                    else
                    {
                        problems.Add("--test-layout must be followed by the word split");
                    }
                    break;
                case "--replay":
                    if (next is not null && !next.StartsWith("--", StringComparison.Ordinal))
                    {
                        replay = next;
                        index++;
                    }
                    else
                    {
                        problems.Add("--replay must be followed by the folder that holds the clips");
                    }
                    break;
                case "--autotest":
                    if (next is not null && !next.StartsWith("--", StringComparison.Ordinal))
                    {
                        autotest = next;
                        index++;
                    }
                    else
                    {
                        problems.Add("--autotest must be followed by the folder for its results");
                    }
                    break;
                case "--show-panel":
                    panel = true;
                    break;
            }
        }
        if (autotest is not null && (!split || replay is null))
        {
            problems.Add("--autotest also needs --test-layout split and --replay <clips folder>");
        }
        return new LaunchOptions
        {
            SplitLayout = split, ReplayFolder = replay, AutotestFolder = autotest, ShowPanel = panel, Problems = problems,
        };
    }
}

/// <summary>
/// --test-layout split: the two halves of one real display, reported as two
/// displays. The cursor really moves between them, so the whole chain from
/// picture to cursor can be exercised on a machine with a single display.
/// </summary>
internal static class TestLayout
{
    public const string LeftID = "test-left";
    public const string RightID = "test-right";

    public static bool IsTestScreen(string id) => id is LeftID or RightID;

    /// <summary>
    /// The two halves of <paramref name="display"/>. They share an edge and
    /// together cover the display exactly.
    /// </summary>
    public static ScreenLayout Halves(ScreenRect display)
    {
        var leftWidth = Math.Floor(display.Width / 2);
        var left = new ScreenRect(display.X, display.Y, leftWidth, display.Height);
        var right = new ScreenRect(display.X + leftWidth, display.Y, display.Width - leftWidth, display.Height);
        return new ScreenLayout(
        [
            // The left half holds the display's top-left corner, so it plays
            // the part of the primary display.
            new ScreenInfo(LeftID, "Left half", left, IsMain: true),
            new ScreenInfo(RightID, "Right half", right, IsMain: false),
        ]);
    }
}
