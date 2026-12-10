using System.Runtime.InteropServices;
using LookLeap.Core;

namespace LookLeap.App;

/// <summary>
/// Asks Windows what the user's hands are doing, without any keyboard or
/// mouse hook: one counter ("time since any input"), the cursor position and
/// whether a mouse button is held. What they mean together is worked out by
/// <see cref="HandTracker"/>. No keystroke ever reaches LookLeap.
/// </summary>
internal sealed class HandMonitor
{
    private readonly HandTracker _tracker = new();

    /// <summary>Seconds since any keyboard or mouse input at all; infinite when Windows cannot say.</summary>
    public static double SecondsSinceAnyInput()
    {
        var info = new NativeMethods.LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<NativeMethods.LASTINPUTINFO>() };
        if (!NativeMethods.GetLastInputInfo(ref info)) return double.PositiveInfinity;
        // Both are milliseconds since Windows started, in 32 bits; the
        // subtraction stays right when they wrap round after 49 days.
        var elapsed = unchecked((uint)Environment.TickCount - info.dwTime);
        return elapsed / 1000.0;
    }

    /// <summary>True while any mouse button is held down: a click or a drag is in progress.</summary>
    public static bool MouseButtonDown()
    {
        static bool Down(int key) => (NativeMethods.GetAsyncKeyState(key) & 0x8000) != 0;
        return Down(NativeMethods.VK_LBUTTON) || Down(NativeMethods.VK_RBUTTON) || Down(NativeMethods.VK_MBUTTON);
    }

    /// <summary>The app itself has just put the cursor at <paramref name="point"/>.</summary>
    public void NoteOwnMove(ScreenPoint point)
    {
        _tracker.NoteOwnMove((int)Math.Round(point.X), (int)Math.Round(point.Y));
    }

    /// <summary>Called once per analysed frame with the cursor position read for that frame.</summary>
    public HandActivity Sample(double now, ScreenPoint cursor)
    {
        return _tracker.Sample(
            now, (int)Math.Round(cursor.X), (int)Math.Round(cursor.Y), SecondsSinceAnyInput(), MouseButtonDown());
    }
}
