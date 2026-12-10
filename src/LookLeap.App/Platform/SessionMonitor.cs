using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace LookLeap.App;

/// <summary>Why LookLeap must not watch or move the cursor right now, if at all.</summary>
internal enum SessionPause
{
    /// <summary>Nothing stands in the way.</summary>
    None,
    /// <summary>The PC is locked, shows the sign-in screen or a security prompt, or the display is off.</summary>
    Locked,
    /// <summary>The PC is asleep or about to be.</summary>
    Asleep,
    /// <summary>The session is shown through Remote Desktop; the camera and the displays are elsewhere.</summary>
    Remote,
    /// <summary>A full-screen game or a presentation is in front.</summary>
    FullScreen,
}

/// <summary>
/// Tracks whether the user's session is in front, awake and at the PC itself.
/// The cursor can only be moved on the active desktop, and watching while
/// nobody can be at the desk only costs battery.
/// </summary>
internal sealed class SessionMonitor : IDisposable
{
    private readonly Action _changed;
    private bool _locked;
    private bool _asleep;
    private bool _disconnected;
    private bool _displayOff;
    private bool _started;

    /// <param name="changed">Called on the user-interface thread when <see cref="Pause"/> may have changed.</param>
    public SessionMonitor(Action changed)
    {
        _changed = changed;
    }

    /// <summary>
    /// Starts listening. Must be called on the user-interface thread: Windows
    /// then delivers these events on that thread too.
    /// </summary>
    public void Start()
    {
        if (_started) return;
        _started = true;
        SystemEvents.SessionSwitch += OnSessionSwitch;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
    }

    public void Dispose()
    {
        if (!_started) return;
        _started = false;
        // These are events of the whole process; a handler left behind would keep this object alive.
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
    }

    /// <summary>Told by the message window when Windows switches the display off or on.</summary>
    public void SetDisplayOff(bool off)
    {
        if (_displayOff == off) return;
        _displayOff = off;
        _changed();
    }

    /// <summary>
    /// The reason to pause, checked afresh. Called about once a second: the
    /// security prompt, a remote session and a full-screen program in front
    /// announce themselves through no event.
    /// </summary>
    public SessionPause Pause
    {
        get
        {
            if (_asleep) return SessionPause.Asleep;
            if (_locked || _disconnected || _displayOff || SecureDesktopInFront()) return SessionPause.Locked;
            if (SystemInformation.TerminalServerSession) return SessionPause.Remote;
            if (FullScreenProgramInFront()) return SessionPause.FullScreen;
            return SessionPause.None;
        }
    }

    private void OnSessionSwitch(object? sender, SessionSwitchEventArgs e)
    {
        switch (e.Reason)
        {
            case SessionSwitchReason.SessionLock:
                _locked = true;
                break;
            case SessionSwitchReason.SessionUnlock:
            case SessionSwitchReason.SessionLogon:
                _locked = false;
                break;
            case SessionSwitchReason.ConsoleDisconnect:
            case SessionSwitchReason.RemoteDisconnect:
                _disconnected = true;
                break;
            case SessionSwitchReason.ConsoleConnect:
            case SessionSwitchReason.RemoteConnect:
                _disconnected = false;
                break;
        }
        _changed();
    }

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Suspend) _asleep = true;
        else if (e.Mode == PowerModes.Resume) _asleep = false;
        _changed();
    }

    /// <summary>
    /// True while the desktop that takes input is one this program may not
    /// open: the security prompt ("Do you want to allow this app...") or the
    /// Ctrl+Alt+Del screen. The cursor cannot be moved there.
    /// </summary>
    private static bool SecureDesktopInFront()
    {
        var desktop = NativeMethods.OpenInputDesktop(0, false, NativeMethods.DESKTOP_READOBJECTS);
        if (desktop != IntPtr.Zero)
        {
            NativeMethods.CloseDesktop(desktop);
            return false;
        }
        // Only "access denied" means the secure desktop; any other failure says nothing.
        return Marshal.GetLastWin32Error() == NativeMethods.ERROR_ACCESS_DENIED;
    }

    /// <summary>
    /// True while a full-screen game, a full-screen window of another program
    /// or a presentation is in front. A cursor that jumps away in the middle
    /// of a game or a talk is the last thing anyone wants.
    /// </summary>
    private static bool FullScreenProgramInFront()
    {
        if (NativeMethods.SHQueryUserNotificationState(out var state) != 0) return false;
        if (state is NativeMethods.QUNS_RUNNING_D3D_FULL_SCREEN or NativeMethods.QUNS_PRESENTATION_MODE) return true;
        if (state != NativeMethods.QUNS_BUSY) return false;
        // "Busy" is a broad answer. Windows also gives it while LookLeap's own
        // calibration windows cover the displays, and some overlays (of
        // graphics drivers, of screen recorders) make it give it all day. So
        // it only counts when the window in front belongs to another program
        // and really covers the whole of its display.
        var window = NativeMethods.GetForegroundWindow();
        if (window == IntPtr.Zero) return false;
        NativeMethods.GetWindowThreadProcessId(window, out var processId);
        if (processId == (uint)Environment.ProcessId) return false;
        if (!NativeMethods.GetWindowRect(window, out var r)) return false;
        var bounds = Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
        if (bounds.Width <= 0 || bounds.Height <= 0) return false;
        return bounds.Contains(Screen.FromRectangle(bounds).Bounds);
    }
}

/// <summary>Whether the PC runs on its battery, and whether Windows is saving energy.</summary>
internal static class PowerMonitor
{
    public static bool OnBattery =>
        NativeMethods.GetSystemPowerStatus(out var status) && status.ACLineStatus == 0;

    /// <summary>Battery saver is on: resting analysis runs at half rate.</summary>
    public static bool BatterySaver =>
        NativeMethods.GetSystemPowerStatus(out var status) && status.SystemStatusFlag == 1;
}
