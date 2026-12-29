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
    private readonly OwnInputFilter _own = new();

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

    /// <summary>
    /// True while any key or mouse button is down. Only asked in scroll mode,
    /// and only as yes or no: which key it was is never kept. The modifier
    /// keys and LookLeap's own chord (Ctrl+Alt+Shift) do not count.
    /// </summary>
    public static bool KeyOrButtonDown()
    {
        static bool Down(int key) => (NativeMethods.GetAsyncKeyState(key) & 0x8000) != 0;
        const int shift = 0x10, control = 0x11, alt = 0x12;
        if (Down(control) && Down(alt) && Down(shift)) return false;
        for (var key = 1; key < 255; key++)
        {
            // The modifiers by their general and their left and right codes.
            if (key is shift or control or alt or (>= 0xA0 and <= 0xA5)) continue;
            if (Down(key)) return true;
        }
        return false;
    }

    /// <summary>The app has just sent a wheel event of its own.</summary>
    public void NoteOwnScroll() => _own.NotePost(AppInfo.Now);

    /// <summary>Seconds since the user's own last input, with the app's wheel events left out.</summary>
    public double SecondsSinceUserInput() => _own.SecondsSinceRealInput(AppInfo.Now, SecondsSinceAnyInput());

    /// <summary>Called once per analysed frame with the cursor position read for that frame.</summary>
    public HandActivity Sample(double now, ScreenPoint cursor, bool scrolling = false)
    {
        return _tracker.Sample(
            now, (int)Math.Round(cursor.X), (int)Math.Round(cursor.Y), SecondsSinceUserInput(), MouseButtonDown(),
            keyDown: scrolling && KeyOrButtonDown(),
            ownScrolling: scrolling || _own.PostedWithin(AppInfo.Now, 1));
    }
}
