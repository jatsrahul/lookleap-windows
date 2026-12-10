using System.Runtime.InteropServices;

namespace LookLeap.App;

/// <summary>
/// An invisible window that receives two kinds of messages from Windows:
/// "the global shortcut was pressed" and "the display was switched off or
/// on". Registering a shortcut this way needs no permission and shows the
/// app no other keystroke.
/// </summary>
internal sealed class MessageWindow : NativeWindow, IDisposable
{
    private const int HotKeyId = 0x4C4C;   // "LL"
    private bool _hotKeyRegistered;
    private IntPtr _displayNotification;

    /// <summary>Called on the user-interface thread when Ctrl+Alt+Shift+F9 is pressed.</summary>
    public Action? HotKeyPressed { get; set; }
    /// <summary>Called on the user-interface thread with true when the display goes off, false when it comes back.</summary>
    public Action<bool>? DisplayOffChanged { get; set; }

    public MessageWindow()
    {
        // A plain, never-shown window; it exists only to have a message queue.
        CreateHandle(new CreateParams { Caption = "LookLeap messages" });
        try
        {
            var setting = NativeMethods.ConsoleDisplayState;
            _displayNotification = NativeMethods.RegisterPowerSettingNotification(
                Handle, ref setting, NativeMethods.DEVICE_NOTIFY_WINDOW_HANDLE);
        }
        catch (Exception)
        {
            // Without it the app still rests when the PC is locked or nobody is in view.
            _displayNotification = IntPtr.Zero;
        }
    }

    /// <summary>
    /// Claims Ctrl+Alt+Shift+F9. Returns false when another program already
    /// owns it; the shortcut is then simply not available.
    /// </summary>
    public bool RegisterHotKey()
    {
        if (_hotKeyRegistered) return true;
        if (Handle == IntPtr.Zero) return false;
        _hotKeyRegistered = NativeMethods.RegisterHotKey(
            Handle, HotKeyId,
            NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT | NativeMethods.MOD_SHIFT | NativeMethods.MOD_NOREPEAT,
            NativeMethods.VK_F9);
        return _hotKeyRegistered;
    }

    public void UnregisterHotKey()
    {
        if (!_hotKeyRegistered) return;
        _hotKeyRegistered = false;
        if (Handle != IntPtr.Zero) NativeMethods.UnregisterHotKey(Handle, HotKeyId);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == NativeMethods.WM_HOTKEY && m.WParam.ToInt64() == HotKeyId)
        {
            HotKeyPressed?.Invoke();
        }
        else if (m.Msg == NativeMethods.WM_POWERBROADCAST
            && m.WParam.ToInt64() == NativeMethods.PBT_POWERSETTINGCHANGE && m.LParam != IntPtr.Zero)
        {
            // The message carries: the setting's identifier (16 bytes), the
            // length of its data (4 bytes), then the data. For the display
            // state the data is one number: 0 off, 1 on, 2 dimmed.
            var setting = Marshal.PtrToStructure<Guid>(m.LParam);
            var length = Marshal.ReadInt32(m.LParam, 16);
            if (setting == NativeMethods.ConsoleDisplayState && length >= 4)
            {
                DisplayOffChanged?.Invoke(Marshal.ReadInt32(m.LParam, 20) == 0);
            }
        }
        base.WndProc(ref m);
    }

    public void Dispose()
    {
        UnregisterHotKey();
        if (_displayNotification != IntPtr.Zero)
        {
            NativeMethods.UnregisterPowerSettingNotification(_displayNotification);
            _displayNotification = IntPtr.Zero;
        }
        if (Handle != IntPtr.Zero) DestroyHandle();
    }
}
