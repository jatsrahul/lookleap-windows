using System.Runtime.InteropServices;

namespace LookLeap.App;

/// <summary>
/// Sends mouse-wheel events, as a wheel would. Windows delivers them to the
/// window under the cursor, which is where the user is reading. A window that
/// runs as administrator does not accept them from this app.
/// </summary>
internal static class ScrollPoster
{
    /// <summary>The event for scrolling the page <paramref name="lines"/> lines down (negative: up).</summary>
    public static NativeMethods.INPUT Event(int lines) => new()
    {
        type = NativeMethods.INPUT_MOUSE,
        mi = new NativeMethods.MOUSEINPUT
        {
            mouseData = ScrollWheel.Delta(lines),
            dwFlags = NativeMethods.MOUSEEVENTF_WHEEL,
        },
    };

    /// <summary>Returns false when no event was sent.</summary>
    public static bool Post(int lines)
    {
        if (lines == 0) return false;
        NativeMethods.INPUT[] inputs = [Event(lines)];
        return NativeMethods.SendInput(1, inputs, Marshal.SizeOf<NativeMethods.INPUT>()) == 1;
    }
}
