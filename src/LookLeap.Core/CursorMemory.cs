namespace LookLeap.Core;

/// <summary>Where the cursor lands on the screen it jumps to.</summary>
public enum JumpTarget
{
    /// <summary>Where the cursor last was on that screen, or the centre the first time.</summary>
    LastPosition,
    /// <summary>Always the centre of the screen.</summary>
    Center,
    /// <summary>
    /// In the area of the screen the user is looking at ("land where I look").
    /// The place itself is worked out by <see cref="LookLeapAssistant"/>, which
    /// knows where on the display the measurements fall. Here the choice only
    /// has a name: whenever no estimate can be trusted the cursor lands as for
    /// <see cref="LastPosition"/>.
    /// </summary>
    Gaze,
}

/// <summary>
/// Remembers where the cursor last was on each screen, so that looking back at
/// a screen puts the cursor back where the user left it.
/// </summary>
public sealed class CursorMemory
{
    private readonly Dictionary<string, ScreenPoint> last = new();

    /// <summary>
    /// Call on every tick with the current cursor position. Positions are kept
    /// relative to the screen, so they survive a rearrangement of the displays.
    /// </summary>
    public void Note(ScreenPoint cursor, ScreenLayout layout)
    {
        var screen = layout.Screens.FirstOrDefault(s => s.Frame.Contains(cursor));
        if (screen is null) return;
        var (u, v) = screen.Frame.Normalised(cursor);
        last[screen.Id] = new ScreenPoint(u, v);
    }

    public ScreenPoint LandingPointOn(ScreenInfo screen, JumpTarget mode)
    {
        if (mode == JumpTarget.Center || !last.TryGetValue(screen.Id, out var n)) return screen.Frame.Center;
        // Keep a few points away from the edge so the cursor is never
        // parked half off-screen or inside a hot corner.
        var exact = screen.Frame.Point(n.X, n.Y);
        // Whole points: the round trip through 0...1 must not drift.
        var whole = new ScreenPoint(Numbers.Round(exact.X), Numbers.Round(exact.Y));
        return screen.Frame.Clamped(whole, inset: 6);
    }

    public void Forget()
    {
        last.Clear();
    }
}
