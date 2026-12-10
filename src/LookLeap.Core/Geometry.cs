using System.Globalization;

namespace LookLeap.Core;

/// <summary>
/// A point in global display coordinates (origin at the top-left corner of the
/// primary display, y grows downward), measured in points.
/// </summary>
public readonly record struct ScreenPoint(double X, double Y)
{
    public double DistanceTo(ScreenPoint other)
    {
        var dx = X - other.X;
        var dy = Y - other.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }
}

/// <summary>An axis-aligned rectangle in global display coordinates.</summary>
public readonly record struct ScreenRect(double X, double Y, double Width, double Height)
{
    public ScreenPoint Center => new(X + Width / 2, Y + Height / 2);
    public double MaxX => X + Width;
    public double MaxY => Y + Height;

    /// <summary>
    /// Half-open containment, so that two screens sharing an edge never both
    /// claim the same point.
    /// </summary>
    public bool Contains(ScreenPoint p) => p.X >= X && p.X < MaxX && p.Y >= Y && p.Y < MaxY;

    /// <summary>
    /// The point at normalised position (u, v), where (0, 0) is the top-left
    /// corner and (1, 1) the bottom-right corner.
    /// </summary>
    public ScreenPoint Point(double u, double v) => new(X + u * Width, Y + v * Height);

    /// <summary>The normalised position of <paramref name="p"/> inside the rectangle, clamped to 0...1.</summary>
    public (double U, double V) Normalised(ScreenPoint p)
    {
        if (!(Width > 0 && Height > 0)) return (0.5, 0.5);
        var u = Numbers.Min(Numbers.Max((p.X - X) / Width, 0), 1);
        var v = Numbers.Min(Numbers.Max((p.Y - Y) / Height, 0), 1);
        return (u, v);
    }

    /// <summary>
    /// <paramref name="p"/> moved inside the rectangle, keeping <paramref name="inset"/>
    /// points away from every edge.
    /// </summary>
    public ScreenPoint Clamped(ScreenPoint p, double inset = 0)
    {
        var i = Numbers.Max(0, Numbers.Min(inset, Numbers.Min(Width, Height) / 2));
        return new ScreenPoint(
            Numbers.Min(Numbers.Max(p.X, X + i), MaxX - i - 1),
            Numbers.Min(Numbers.Max(p.Y, Y + i), MaxY - i - 1));
    }

    /// <summary>Distance from <paramref name="p"/> to the nearest point of the rectangle (0 when inside).</summary>
    public double DistanceTo(ScreenPoint p)
    {
        var dx = Numbers.Max(X - p.X, 0, p.X - MaxX);
        var dy = Numbers.Max(Y - p.Y, 0, p.Y - MaxY);
        return Math.Sqrt(dx * dx + dy * dy);
    }
}

/// <summary>One display as the operating system reports it.</summary>
/// <param name="Id">A key that stays the same for a physical display across restarts.</param>
/// <param name="Name">The name shown to the user, for example "DELL U2720Q".</param>
/// <param name="Frame">The display's frame in global display coordinates.</param>
public sealed record ScreenInfo(string Id, string Name, ScreenRect Frame, bool IsMain = false);

/// <summary>The current arrangement of displays.</summary>
public sealed class ScreenLayout : IEquatable<ScreenLayout>
{
    private string? signature;

    public ScreenLayout(IEnumerable<ScreenInfo> screens)
    {
        // A copy: a layout must not change because the caller's list did.
        Screens = screens.ToArray();
    }

    public IReadOnlyList<ScreenInfo> Screens { get; }

    public ScreenInfo? ScreenWithID(string id) => Screens.FirstOrDefault(s => s.Id == id);

    /// <summary>The screen that contains <paramref name="p"/>, or the nearest one when it lies in a gap.</summary>
    public ScreenInfo? ScreenContaining(ScreenPoint p)
    {
        foreach (var screen in Screens)
        {
            if (screen.Frame.Contains(p)) return screen;
        }
        ScreenInfo? nearest = null;
        foreach (var screen in Screens)
        {
            if (nearest is null || screen.Frame.DistanceTo(p) < nearest.Frame.DistanceTo(p)) nearest = screen;
        }
        return nearest;
    }

    /// <summary>
    /// A stable description of the arrangement. A calibration belongs to one
    /// signature: plugging in a display or moving one in the display settings
    /// produces a different signature and therefore asks for its own calibration.
    /// </summary>
    public string Signature
    {
        get
        {
            if (signature is null)
            {
                // Always written the same way, whatever the user's regional
                // format: in some of them a minus sign is not "-".
                static string Whole(double value) =>
                    ((long)Numbers.Round(value)).ToString(CultureInfo.InvariantCulture);
                var parts = Screens
                    .Select(s => $"{s.Id}@{Whole(s.Frame.X)},{Whole(s.Frame.Y)},"
                        + $"{Whole(s.Frame.Width)}x{Whole(s.Frame.Height)}")
                    .ToArray();
                Array.Sort(parts, StringComparer.Ordinal);
                signature = string.Join("|", parts);
            }
            return signature;
        }
    }

    public bool Equals(ScreenLayout? other) => other is not null && Numbers.SameValues(Screens, other.Screens);
    public override bool Equals(object? obj) => Equals(obj as ScreenLayout);
    public override int GetHashCode() => Numbers.Hash(Screens);
}
