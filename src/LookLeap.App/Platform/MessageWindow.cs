using System.Runtime.InteropServices;

namespace LookLeap.App;

/// <summary>The app's global shortcuts. The number is the one Windows reports a press under.</summary>
internal enum Shortcut
{
    /// <summary>Ctrl+Alt+Shift+F9: on and off.</summary>
    Toggle = 0x4C4C,
    /// <summary>Ctrl+Alt+Shift+F10: send the front window to the display being faced.</summary>
    SendWindow,
    /// <summary>Ctrl+Alt+Shift+F11: start or stop scrolling.</summary>
    Scroll,
}

/// <summary>
/// An invisible window that receives two kinds of messages from Windows:
/// "a global shortcut was pressed" and "the display was switched off or
/// on". Registering a shortcut this way needs no permission and shows the
/// app no other keystroke.
/// </summary>
internal sealed class MessageWindow : NativeWindow, IDisposable
{
    private readonly HashSet<Shortcut> _registered = [];
    private IntPtr _displayNotification;

    /// <summary>Called on the user-interface thread when one of the registered shortcuts is pressed.</summary>
    public Action<Shortcut>? HotKeyPressed { get; set; }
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
    /// Claims a shortcut. Returns false when another program already owns it;
    /// the shortcut is then simply not available.
    /// </summary>
    public bool RegisterHotKey(Shortcut shortcut)
    {
        if (_registered.Contains(shortcut)) return true;
        if (Handle == IntPtr.Zero) return false;
        var key = shortcut switch
        {
            Shortcut.SendWindow => NativeMethods.VK_F10,
            Shortcut.Scroll => NativeMethods.VK_F11,
            _ => NativeMethods.VK_F9,
        };
        var ok = NativeMethods.RegisterHotKey(
            Handle, (int)shortcut,
            NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT | NativeMethods.MOD_SHIFT | NativeMethods.MOD_NOREPEAT,
            key);
        if (ok) _registered.Add(shortcut);
        return ok;
    }

    public void UnregisterHotKey(Shortcut shortcut)
    {
        if (!_registered.Remove(shortcut)) return;
        if (Handle != IntPtr.Zero) NativeMethods.UnregisterHotKey(Handle, (int)shortcut);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == NativeMethods.WM_HOTKEY && _registered.Contains((Shortcut)m.WParam.ToInt32()))
        {
            HotKeyPressed?.Invoke((Shortcut)m.WParam.ToInt32());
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
        foreach (var shortcut in _registered.ToArray()) UnregisterHotKey(shortcut);
        if (_displayNotification != IntPtr.Zero)
        {
            NativeMethods.UnregisterPowerSettingNotification(_displayNotification);
            _displayNotification = IntPtr.Zero;
        }
        if (Handle != IntPtr.Zero) DestroyHandle();
    }
}
