using System.Globalization;
using System.Runtime.InteropServices;
using LookLeap.Core;

namespace LookLeap.App;

/// <summary>
/// Reads the display arrangement in the coordinate space the cursor uses:
/// real pixels of the virtual desktop, origin at the top-left corner of the
/// primary display, y growing downward. Displays left of or above the
/// primary one have negative coordinates. Because the app is per-monitor DPI
/// aware, these are the same numbers SetCursorPos takes, whatever scaling
/// each display uses.
/// </summary>
internal static class DisplayProvider
{
    public static ScreenLayout CurrentLayout()
    {
        // Developer switch --test-layout split: the two halves of the
        // primary display stand in for two displays.
        if (TestMode.Options.SplitLayout && Screen.PrimaryScreen is { } primary
            && primary.Bounds.Width >= 2 && primary.Bounds.Height >= 1)
        {
            return TestLayout.Halves(ToRect(primary.Bounds));
        }
        var screens = new List<ScreenInfo>();
        foreach (var screen in Screen.AllScreens)
        {
            var bounds = screen.Bounds;
            if (bounds.Width <= 0 || bounds.Height <= 0) continue;
            screens.Add(new ScreenInfo(StableId(screen), DisplayName(screen), ToRect(bounds), screen.Primary));
        }
        return new ScreenLayout(screens);
    }

    /// <summary>
    /// The part of <paramref name="screen"/> that windows may use: the display
    /// without the taskbar.
    /// </summary>
    public static ScreenRect WorkArea(ScreenInfo screen)
    {
        var work = System.Windows.Forms.Screen.FromRectangle(ToRectangle(screen.Frame)).WorkingArea;
        return WindowPlacement.Overlap(ToRect(work), screen.Frame) ?? screen.Frame;
    }

    public static ScreenRect ToRect(Rectangle bounds) => new(bounds.X, bounds.Y, bounds.Width, bounds.Height);

    public static Rectangle ToRectangle(ScreenRect frame) => new(
        (int)Math.Round(frame.X), (int)Math.Round(frame.Y), (int)Math.Round(frame.Width), (int)Math.Round(frame.Height));

    /// <summary>
    /// A key for one display in one place: Windows' device name plus where the
    /// display sits and how large it is. Moving or resizing a display gives it
    /// a new key, and with it a calibration of its own.
    /// </summary>
    public static string StableId(Screen screen)
    {
        var b = screen.Bounds;
        return string.Create(CultureInfo.InvariantCulture, $"{screen.DeviceName}@{b.X},{b.Y},{b.Width}x{b.Height}");
    }

    /// <summary>"Display 2 (DELL U2723QE)", or just "Display 2" when Windows knows no better name.</summary>
    public static string DisplayName(Screen screen)
    {
        // "\\.\DISPLAY2" -> "Display 2": the number Windows' own display settings show.
        var digits = new string(screen.DeviceName.Where(char.IsAsciiDigit).ToArray());
        var name = digits.Length > 0 ? "Display " + digits : screen.DeviceName;
        var model = MonitorModel(screen.DeviceName);
        return model is null ? name : $"{name} ({model})";
    }

    /// <summary>The monitor's own name as its driver reports it, unless that is only a generic one.</summary>
    private static string? MonitorModel(string deviceName)
    {
        try
        {
            var device = new NativeMethods.DISPLAY_DEVICE { cb = (uint)Marshal.SizeOf<NativeMethods.DISPLAY_DEVICE>() };
            if (!NativeMethods.EnumDisplayDevices(deviceName, 0, ref device, 0)) return null;
            var text = device.DeviceString?.Trim();
            if (string.IsNullOrEmpty(text)) return null;
            if (text.Contains("Generic", StringComparison.OrdinalIgnoreCase)
                || text.Contains("Default Monitor", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
            return text;
        }
        catch (Exception)
        {
            // A name is a nicety; the display works without one.
            return null;
        }
    }

    /// <summary>
    /// How much larger than 100% things are drawn on the display that holds
    /// <paramref name="point"/> (1.0 at 100%, 1.5 at 150%).
    /// </summary>
    public static float ScaleAt(Point point)
    {
        try
        {
            var monitor = NativeMethods.MonitorFromPoint(
                new NativeMethods.POINT { X = point.X, Y = point.Y }, NativeMethods.MONITOR_DEFAULTTONEAREST);
            if (monitor != IntPtr.Zero
                && NativeMethods.GetDpiForMonitor(monitor, NativeMethods.MDT_EFFECTIVE_DPI, out var dpiX, out _) == 0
                && dpiX >= 48)
            {
                return dpiX / 96f;
            }
        }
        catch (Exception)
        {
            // Fall through to 100%.
        }
        return 1f;
    }
}
