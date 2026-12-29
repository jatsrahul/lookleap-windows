namespace LookLeap.App;

/// <summary>
/// Turns the engine's fractions of a line into whole lines. In scroll mode
/// the engine asks for a little scrolling many times a second, usually less
/// than one line at a time, so the fractions are saved up here until they
/// make a line. The same rule as in the Mac app.
/// </summary>
internal sealed class ScrollAccumulator
{
    /// <summary>One event never asks for more than this many lines.</summary>
    public const int MostLinesAtOnce = 10;

    /// <summary>The part of a line that has been asked for and not yet scrolled.</summary>
    public double Carried { get; private set; }

    /// <summary>
    /// Adds what one step asks for (positive moves the page down). Returns
    /// the whole lines to scroll now; the rest is kept for the next step.
    /// </summary>
    public int Add(double lines)
    {
        if (!double.IsFinite(lines)) return 0;
        Carried += lines;
        var whole = Math.Truncate(Carried);
        Carried -= whole;
        return (int)Math.Clamp(whole, -MostLinesAtOnce, MostLinesAtOnce);
    }

    /// <summary>Forgets what was saved up (scroll mode has ended).</summary>
    public void Reset() => Carried = 0;
}

/// <summary>What a mouse wheel would report for a number of lines.</summary>
internal static class ScrollWheel
{
    /// <summary>One notch of a wheel is 120 units and scrolls three lines.</summary>
    public const int UnitsPerLine = 40;

    /// <summary>
    /// The wheel movement that scrolls the page <paramref name="lines"/> lines
    /// down (negative: up). A wheel counts the other way round: a positive
    /// number shows what is above.
    /// </summary>
    public static int Delta(int lines) =>
        -Math.Clamp(lines, -ScrollAccumulator.MostLinesAtOnce, ScrollAccumulator.MostLinesAtOnce) * UnitsPerLine;
}
