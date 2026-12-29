using LookLeap.Core;

namespace LookLeap.App;

/// <summary>
/// Where a window goes when it is sent to another display, and where the
/// little pill goes beside the cursor. Only arithmetic on rectangles, so it
/// is checked without a window. The same rules as in the Mac app.
/// </summary>
internal static class WindowPlacement
{
    /// <summary>
    /// The frame for <paramref name="window"/>, which sits on a display whose
    /// usable area is <paramref name="source"/>, once it is moved to a display
    /// whose usable area is <paramref name="target"/>. The window keeps its
    /// size unless the new display is too small for it, keeps its place (left
    /// edge to left edge, middle to middle) and ends up wholly inside the
    /// target.
    /// </summary>
    public static ScreenRect Frame(ScreenRect window, ScreenRect source, ScreenRect target)
    {
        var width = Math.Min(window.Width, target.Width);
        var height = Math.Min(window.Height, target.Height);

        // How far along the free room the window sits: 0 at the near edge,
        // 1 at the far edge, the middle when it has no room to move.
        static double Share(double position, double size, double start, double room)
        {
            var free = room - size;
            return free > 0 ? Math.Clamp((position - start) / free, 0, 1) : 0.5;
        }

        var across = Share(window.X, window.Width, source.X, source.Width);
        var down = Share(window.Y, window.Height, source.Y, source.Height);
        return new ScreenRect(
            Math.Round(target.X + across * (target.Width - width), MidpointRounding.AwayFromZero),
            Math.Round(target.Y + down * (target.Height - height), MidpointRounding.AwayFromZero),
            width, height);
    }

    /// <summary>The part two rectangles share, or null when they do not overlap.</summary>
    public static ScreenRect? Overlap(ScreenRect a, ScreenRect b)
    {
        var left = Math.Max(a.X, b.X);
        var top = Math.Max(a.Y, b.Y);
        var right = Math.Min(a.X + a.Width, b.X + b.Width);
        var bottom = Math.Min(a.Y + a.Height, b.Y + b.Height);
        return right > left && bottom > top ? new ScreenRect(left, top, right - left, bottom - top) : null;
    }

    /// <summary>
    /// The window classes of Windows' own furniture (desktop, taskbar, Start,
    /// search), which is never moved or brought to the front.
    /// </summary>
    public static bool IsShellClass(string className) => className is
        "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd"
        or "NotifyIconOverflowWindow" or "Windows.UI.Core.CoreWindow" or "XamlExplorerHostIslandWindow";
}

/// <summary>Where the pill sits: below and to the right of the cursor, or on the other side where the display ends.</summary>
internal static class PillPlacement
{
    public const double Offset = 18;

    /// <summary>The pill's top-left corner.</summary>
    public static ScreenPoint Corner(ScreenPoint cursor, double width, double height, ScreenRect? display, double offset = Offset)
    {
        var x = cursor.X + offset;
        var y = cursor.Y + offset;
        if (display is { } area)
        {
            var right = area.X + area.Width;
            var bottom = area.Y + area.Height;
            if (x + width > right) x = cursor.X - offset - width;
            if (y + height > bottom) y = cursor.Y - offset - height;
            x = Math.Min(Math.Max(x, area.X), Math.Max(right - width, area.X));
            y = Math.Min(Math.Max(y, area.Y), Math.Max(bottom - height, area.Y));
        }
        return new ScreenPoint(Math.Round(x), Math.Round(y));
    }
}
