namespace LookLeap.App;

/// <summary>
/// The eye in the tray next to the clock and the control panel that opens
/// above it. A left or a right click on the eye opens the panel; another
/// click, Esc or a click anywhere else closes it.
///
/// The coordinator calls <see cref="Refresh"/> whenever anything changes, so
/// the icon, its tooltip and an open panel follow live.
/// </summary>
internal sealed class TrayController : IDisposable
{
    private readonly AppCoordinator _app;
    private readonly NotifyIcon _icon;
    private readonly Dictionary<(Mood Mood, bool Light), Icon> _icons = [];
    private PanelForm? _panel;
    private Mood? _shownMood;
    private bool _shownLight;
    private string _shownTip = "";
    /// <summary>
    /// When the panel last closed, to tell "the click that closed it" from
    /// "a click to open it": a click on the eye while the panel is open
    /// first closes it as "a click elsewhere".
    /// </summary>
    private double _closedAt = double.NegativeInfinity;
    private double _openedAt = double.NegativeInfinity;

    public TrayController(AppCoordinator app)
    {
        _app = app;
        _icon = new NotifyIcon { Visible = false };
        _icon.MouseClick += (_, _) => EyeClicked();
        Refresh();
        _icon.Visible = true;
    }

    /// <summary>Updates the icon and, while the panel is open, what the panel shows. Cheap.</summary>
    public void Refresh()
    {
        var mood = _app.Mood;
        var light = Palette.TaskbarIsLight();
        if (_shownMood != mood || _shownLight != light)
        {
            _shownMood = mood;
            _shownLight = light;
            _icon.Icon = IconFor(mood, light);
        }
        // Windows shows at most 127 characters of a tray tooltip.
        var tip = $"{AppInfo.Name}: {_app.StatusLine}";
        if (tip.Length > 127) tip = tip[..126] + "…";
        if (tip != _shownTip)
        {
            _shownTip = tip;
            _icon.Text = tip;
        }
        if (_panel is { IsDisposed: false } panel) panel.Display(_app.CurrentPanelState());
    }

    private Icon IconFor(Mood mood, bool light)
    {
        if (!_icons.TryGetValue((mood, light), out var icon))
        {
            // As large as the tray draws its icons on the primary display.
            var size = Math.Max(SystemInformation.SmallIconSize.Width, 16);
            icon = EyeGlyph.TrayIcon(mood, size, light);
            _icons[(mood, light)] = icon;
        }
        return icon;
    }

    private void EyeClicked()
    {
        // A question that is waiting for an answer comes first.
        if (MessageDialog.BringOpenDialogToFront()) return;
        if (IsPanelShown)
        {
            // The second click of a double-click must not close what the first one opened.
            if (AppInfo.Now - _openedAt > 0.5) ClosePanel();
        }
        else if (AppInfo.Now - _closedAt > 0.3)
        {
            ShowPanel();
        }
    }

    public bool IsPanelShown => _panel is { IsDisposed: false, Visible: true };

    /// <summary>The open panel, for the automated run's pictures.</summary>
    public PanelForm? Panel => IsPanelShown ? _panel : null;

    /// <param name="pinned">Keep the panel open when another window takes the focus (developer switches only).</param>
    public void ShowPanel(bool pinned = false)
    {
        if (IsPanelShown) return;
        var (work, top, left) = TrayArea();
        var panel = new PanelForm(_app, work, top, left, pinned);
        panel.FormClosed += (_, _) =>
        {
            _closedAt = AppInfo.Now;
            // A window that was shown and is then closed releases itself.
            if (ReferenceEquals(_panel, panel)) _panel = null;
        };
        _panel = panel;
        _openedAt = AppInfo.Now;
        panel.Open(_app.CurrentPanelState());
    }

    public void ClosePanel()
    {
        if (_panel is { IsDisposed: false } panel) panel.Close();
    }

    /// <summary>
    /// The free part of the display that holds the taskbar, and which edge of
    /// it the taskbar is on. The tray sits at the end of the taskbar, so the
    /// panel goes into the corner nearest to it.
    /// </summary>
    private static (Rectangle Work, bool Top, bool Left) TrayArea()
    {
        var screen = Screen.PrimaryScreen ?? Screen.AllScreens[0];
        try
        {
            var taskbar = NativeMethods.FindWindow("Shell_TrayWnd", null);
            if (taskbar != IntPtr.Zero && NativeMethods.GetWindowRect(taskbar, out var r) && r.Right > r.Left && r.Bottom > r.Top)
            {
                screen = Screen.FromRectangle(Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom));
            }
        }
        catch (Exception)
        {
            // The primary display, then.
        }
        var bounds = screen.Bounds;
        var work = screen.WorkingArea;
        var top = work.Top > bounds.Top && work.Bottom >= bounds.Bottom;
        var left = work.Left > bounds.Left && work.Right >= bounds.Right;
        return (work, top, left);
    }

    public void Dispose()
    {
        ClosePanel();
        // Hidden first, or a dead icon lingers in the tray until the mouse passes over it.
        _icon.Visible = false;
        _icon.Dispose();
        foreach (var icon in _icons.Values) icon.Dispose();
        _icons.Clear();
    }
}
