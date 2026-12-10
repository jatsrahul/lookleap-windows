using System.Drawing.Drawing2D;

namespace LookLeap.App;

/// <summary>How a switch is coloured: on a card in the panel's body, or on the coloured header.</summary>
internal enum SwitchLook
{
    Body,
    Header,
}

/// <summary>Draws the pill and knob of a switch. Shared by the switch control and the header.</summary>
internal static class SwitchPainter
{
    /// <param name="position">0 for off, 1 for on, in between while the knob slides.</param>
    public static void Draw(Graphics g, RectangleF bounds, float position, SwitchLook look, Palette palette, bool enabled = true)
    {
        Painter.Smooth(g);
        Color off, on, knob;
        if (look == SwitchLook.Header)
        {
            // On the coloured header: a translucent white groove that turns solid white when on.
            off = Color.FromArgb(70, Color.White);
            on = Color.FromArgb(235, Color.White);
            knob = Painter.Mix(Color.White, Palette.Teal, position);
        }
        else
        {
            off = palette.Groove;
            on = Palette.Teal;
            knob = Color.White;
        }
        var groove = Painter.Mix(off, on, position);
        if (!enabled) groove = Color.FromArgb(110, groove);
        Painter.FillRounded(g, groove, bounds, bounds.Height / 2f);

        var inset = Math.Max(bounds.Height * 0.12f, 2f);
        var diameter = bounds.Height - 2 * inset;
        var travel = bounds.Width - 2 * inset - diameter;
        var x = bounds.X + inset + travel * Math.Clamp(position, 0f, 1f);
        using var brush = new SolidBrush(knob);
        g.FillEllipse(brush, x, bounds.Y + inset, diameter, diameter);
    }
}

/// <summary>
/// An on/off switch drawn by the app itself, so that it looks the same on
/// Windows 10 and 11. Clicking it (or pressing Space) does not flip it:
/// it reports what the user wants through <see cref="Toggled"/>, and the
/// panel shows the new state once the setting has really changed.
/// </summary>
internal sealed class ToggleSwitch : Control
{
    private bool _checked;
    private float _position;
    private System.Windows.Forms.Timer? _slide;

    /// <summary>The user asked for the switch to be on (true) or off (false).</summary>
    public event Action<bool>? Toggled;

    public Palette Palette { get; set; } = Palette.Light;

    public ToggleSwitch()
    {
        SetStyle(
            ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
            | ControlStyles.ResizeRedraw | ControlStyles.Selectable | ControlStyles.StandardClick, true);
        SetStyle(ControlStyles.StandardDoubleClick, false);
        TabStop = true;
        Cursor = Cursors.Hand;
        AccessibleRole = AccessibleRole.CheckButton;
    }

    /// <summary>What the switch shows. Setting it never raises <see cref="Toggled"/>.</summary>
    public bool Checked
    {
        get => _checked;
        set
        {
            if (_checked == value) return;
            _checked = value;
            AccessibleDescription = value ? "On" : "Off";
            if (IsHandleCreated && Visible) StartSlide();
            else _position = value ? 1f : 0f;
            Invalidate();
        }
    }

    /// <summary>Shows the state at once, without the knob sliding (used when the panel opens).</summary>
    public void SetWithoutSliding(bool value)
    {
        _checked = value;
        _position = value ? 1f : 0f;
        AccessibleDescription = value ? "On" : "Off";
        _slide?.Stop();
        Invalidate();
    }

    private void StartSlide()
    {
        // A short slide of the knob: about a tenth of a second.
        _slide ??= CreateSlideTimer();
        _slide.Start();
    }

    private System.Windows.Forms.Timer CreateSlideTimer()
    {
        var timer = new System.Windows.Forms.Timer { Interval = 15 };
        timer.Tick += (_, _) =>
        {
            var target = _checked ? 1f : 0f;
            _position += Math.Sign(target - _position) * 0.17f;
            if (Math.Abs(target - _position) < 0.17f)
            {
                _position = target;
                timer.Stop();
            }
            Invalidate();
        };
        return timer;
    }

    protected override void OnClick(EventArgs e)
    {
        base.OnClick(e);
        Focus();
        Toggled?.Invoke(!_checked);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode is Keys.Space or Keys.Enter)
        {
            e.Handled = true;
            Toggled?.Invoke(!_checked);
        }
    }

    protected override void OnGotFocus(EventArgs e)
    {
        base.OnGotFocus(e);
        Invalidate();
    }

    protected override void OnLostFocus(EventArgs e)
    {
        base.OnLostFocus(e);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        var bounds = new RectangleF(1, 1, Width - 2, Height - 2);
        SwitchPainter.Draw(g, bounds, _position, SwitchLook.Body, Palette, Enabled);
        if (Focused && ShowFocusCues)
        {
            // A ring for people who steer with the keyboard.
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Painter.StrokeRounded(g, Palette.Text, new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), Height / 2f);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _slide?.Dispose();
            _slide = null;
        }
        base.Dispose(disposing);
    }
}
