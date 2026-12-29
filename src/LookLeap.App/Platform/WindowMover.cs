using System.Runtime.InteropServices;
using LookLeap.Core;

namespace LookLeap.App;

/// <summary>What became of "send window".</summary>
internal enum SendOutcome
{
    Moved,
    /// <summary>Nothing in front that may be moved: the desktop, the taskbar or a window of LookLeap's own.</summary>
    NoWindow,
    AlreadyThere,
    /// <summary>Windows refused, as it does for a window that runs as administrator.</summary>
    Refused,
}

/// <summary>
/// Other programs' windows: "send window" moves the one in front to another
/// display, and "also bring that window to the front" raises the one under
/// the cursor after a jump. Nothing about a window is read but its kind, its
/// position and its size.
/// </summary>
internal static class WindowMover
{
    /// <summary>Moves the foreground window to <paramref name="target"/>.</summary>
    public static SendOutcome SendFrontWindow(ScreenInfo target, ScreenLayout layout)
    {
        var window = NativeMethods.GetForegroundWindow();
        if (!IsOrdinary(window) || IsOwn(window)) return SendOutcome.NoWindow;
        return Send(window, target, layout);
    }

    /// <summary>
    /// The move itself, for any window. The automated run calls it with a
    /// window of its own, which <see cref="SendFrontWindow"/> would skip.
    /// </summary>
    public static SendOutcome Send(IntPtr window, ScreenInfo target, ScreenLayout layout)
    {
        if (NativeMethods.IsIconic(window)) return SendOutcome.NoWindow;
        // Asking a window that does not answer would freeze this app with it.
        if (NativeMethods.IsHungAppWindow(window)) return SendOutcome.Refused;
        if (VisibleFrame(window) is not { } frame) return SendOutcome.Refused;
        // The display a window is on is the one that holds its middle.
        var current = layout.ScreenContaining(frame.Center)
            ?? layout.Screens.MaxBy(screen => WindowPlacement.Overlap(frame, screen.Frame) is { } o ? o.Width * o.Height : 0);
        if (current is null) return SendOutcome.Refused;
        if (current.Id == target.Id) return SendOutcome.AlreadyThere;

        var maximised = NativeMethods.IsZoomed(window);
        if (maximised)
        {
            // A maximised window cannot be moved: restore it, move it, maximise it again.
            NativeMethods.ShowWindow(window, NativeMethods.SW_RESTORE);
            if (NativeMethods.IsZoomed(window)) return SendOutcome.Refused;
            if (VisibleFrame(window) is not { } restored) return SendOutcome.Refused;
            frame = restored;
        }
        var wanted = WindowPlacement.Frame(frame, DisplayProvider.WorkArea(current), DisplayProvider.WorkArea(target));
        // Twice: on a display with another scaling the window resizes itself
        // as it arrives (and its invisible borders change), so the size and
        // place are set once more when it is there.
        var moved = Place(window, wanted) && Place(window, wanted);
        if (maximised) NativeMethods.ShowWindow(window, NativeMethods.SW_MAXIMIZE);
        if (!moved) return SendOutcome.Refused;
        // Some programs accept the call and stay where they are.
        return VisibleFrame(window) is { } landed && layout.ScreenContaining(landed.Center)?.Id == target.Id
            ? SendOutcome.Moved
            : SendOutcome.Refused;
    }

    /// <summary>Puts the visible part of the window at <paramref name="wanted"/>.</summary>
    private static bool Place(IntPtr window, ScreenRect wanted)
    {
        if (!NativeMethods.GetWindowRect(window, out var outer) || VisibleFrame(window) is not { } seen) return false;
        // The invisible borders that Windows keeps around a window for resizing.
        var left = (int)Math.Round(seen.X) - outer.Left;
        var top = (int)Math.Round(seen.Y) - outer.Top;
        var right = outer.Right - (int)Math.Round(seen.X + seen.Width);
        var bottom = outer.Bottom - (int)Math.Round(seen.Y + seen.Height);
        return NativeMethods.SetWindowPos(
            window, IntPtr.Zero,
            (int)wanted.X - left, (int)wanted.Y - top,
            (int)wanted.Width + left + right, (int)wanted.Height + top + bottom,
            NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_NOOWNERZORDER);
    }

    /// <summary>The window as it is seen on screen; null when Windows cannot say.</summary>
    public static ScreenRect? VisibleFrame(IntPtr window)
    {
        if (NativeMethods.DwmGetWindowAttribute(
                window, NativeMethods.DWMWA_EXTENDED_FRAME_BOUNDS, out var r, Marshal.SizeOf<NativeMethods.RECT>()) != 0
            && !NativeMethods.GetWindowRect(window, out r))
        {
            return null;
        }
        return r.Right > r.Left && r.Bottom > r.Top
            ? new ScreenRect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top)
            : null;
    }

    /// <summary>A program's visible window, not the desktop, the taskbar or another part of Windows' shell.</summary>
    private static bool IsOrdinary(IntPtr window)
    {
        if (window == IntPtr.Zero || window == NativeMethods.GetDesktopWindow() || window == NativeMethods.GetShellWindow()
            || !NativeMethods.IsWindowVisible(window))
        {
            return false;
        }
        var name = new char[256];
        var length = NativeMethods.GetClassName(window, name, name.Length);
        return !WindowPlacement.IsShellClass(new string(name, 0, Math.Max(length, 0)));
    }

    private static bool IsOwn(IntPtr window)
    {
        NativeMethods.GetWindowThreadProcessId(window, out var process);
        return process == (uint)Environment.ProcessId;
    }

    /// <summary>
    /// Brings the window under <paramref name="point"/> to the front. No click
    /// and no key is sent; when Windows refuses, nothing happens.
    /// </summary>
    public static void FocusWindowAt(ScreenPoint point)
    {
        var hit = NativeMethods.WindowFromPoint(
            new NativeMethods.POINT { X = (int)Math.Round(point.X), Y = (int)Math.Round(point.Y) });
        if (hit == IntPtr.Zero) return;
        var window = NativeMethods.GetAncestor(hit, NativeMethods.GA_ROOT);
        var front = NativeMethods.GetForegroundWindow();
        if (window == front || !IsOrdinary(window) || IsOwn(window) || NativeMethods.IsHungAppWindow(window)) return;

        // Windows lets only the program in front change what is in front;
        // for the moment of the call this thread shares that program's input.
        var mine = NativeMethods.GetCurrentThreadId();
        var theirs = front == IntPtr.Zero || NativeMethods.IsHungAppWindow(front)
            ? 0
            : NativeMethods.GetWindowThreadProcessId(front, out _);
        var attached = theirs != 0 && theirs != mine && NativeMethods.AttachThreadInput(mine, theirs, true);
        try
        {
            NativeMethods.BringWindowToTop(window);
            NativeMethods.SetForegroundWindow(window);
        }
        finally
        {
            if (attached) NativeMethods.AttachThreadInput(mine, theirs, false);
        }
    }
}
