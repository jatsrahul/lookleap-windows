using LookLeap.Core;

namespace LookLeap.App;

/// <summary>What became of an attempt to move the cursor.</summary>
/// <param name="Accepted">Windows carried the move out and the cursor is where it was sent (within 2 pixels).</param>
/// <param name="Landed">Where Windows says the cursor is now; null when even that could not be read.</param>
/// <param name="SecondAttempt">True when the first attempt left the cursor somewhere else and it was sent once more.</param>
internal readonly record struct CursorMove(bool Accepted, ScreenPoint? Landed, bool SecondAttempt);

/// <summary>
/// Moves the cursor and reads where it is. Neither needs any permission or
/// administrator rights. Coordinates are real pixels of the virtual desktop.
/// </summary>
internal static class CursorController
{
    /// <summary>The cursor counts as having arrived when it is no further than this from where it was sent.</summary>
    public const int Tolerance = 2;

    /// <summary>The cursor position, or null when Windows will not say (the secure desktop is in front).</summary>
    public static ScreenPoint? Location()
    {
        return NativeMethods.GetCursorPos(out var point) ? new ScreenPoint(point.X, point.Y) : null;
    }

    /// <summary>
    /// Moves the cursor to <paramref name="target"/> and checks that it got
    /// there. On displays of different sizes or scaling the first move can
    /// leave the cursor at the wrong edge (a long-known quirk of Windows);
    /// setting the position a second time cures it, so that is done once.
    /// </summary>
    public static CursorMove Warp(ScreenPoint target)
    {
        var x = (int)Math.Round(target.X);
        var y = (int)Math.Round(target.Y);
        if (!NativeMethods.SetCursorPos(x, y))
        {
            // Refused outright: an administrator's window or the secure desktop is in front.
            return new CursorMove(false, Location(), false);
        }
        if (Arrived(x, y, out var landed)) return new CursorMove(true, landed, false);

        var accepted = NativeMethods.SetCursorPos(x, y) && Arrived(x, y, out landed);
        return new CursorMove(accepted, landed, true);
    }

    private static bool Arrived(int x, int y, out ScreenPoint? landed)
    {
        landed = null;
        if (!NativeMethods.GetCursorPos(out var point)) return false;
        landed = new ScreenPoint(point.X, point.Y);
        return Math.Abs(point.X - x) <= Tolerance && Math.Abs(point.Y - y) <= Tolerance;
    }
}
