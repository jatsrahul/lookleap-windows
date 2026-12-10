using System.Drawing.Drawing2D;

namespace LookLeap.App;

/// <summary>
/// The panel's header: a diagonal gradient that shows the state at a glance
/// (teal to indigo while following, slate while resting or off, amber to
/// rust when something needs attention), the eye on a rounded tile, the
/// app's name with the status line under it, and the large on/off switch.
/// </summary>
internal sealed class HeaderView : Control
{
    private Mood _mood = Mood.Resting;
    private string _status = "";
    private bool _on;
    private Bitmap? _glyph;
    private Mood _glyphMood;
    private int _glyphSize;
    private bool _pressedOnSwitch;

    /// <summary>The user asked for tracking to be on (true) or off (false).</summary>
    public event Action<bool>? Toggled;

    public Scaling Metrics { get; set; } = new(1f);
    public Font? TitleFont { get; set; }
    public Font? StatusFont { get; set; }
    public Palette Palette { get; set; } = Palette.Light;

    public HeaderView()
    {
        SetStyle(
            ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
            | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        TabStop = true;
        AccessibleRole = AccessibleRole.CheckButton;
        AccessibleName = "LookLeap on or off";
    }

    public void Display(Mood mood, string status, bool on)
    {
        if (_mood == mood && _status == status && _on == on) return;
        _mood = mood;
        _status = status;
        _on = on;
        AccessibleDescription = (on ? "On. " : "Off. ") + status;
        Invalidate();
    }

    /// <summary>Where the large switch sits: against the right edge, vertically centred.</summary>
    private RectangleF SwitchBounds
    {
        get
        {
            float width = Metrics.F(48), height = Metrics.F(27);
            return new RectangleF(Width - Metrics.F(16) - width, (Height - height) / 2f, width, height);
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        Cursor = SwitchBounds.Contains(e.Location) ? Cursors.Hand : Cursors.Default;
    }

    /// <summary>The switch with a little slack around it, which makes it easy to hit.</summary>
    private bool OnSwitch(Point point)
    {
        var target = SwitchBounds;
        target.Inflate(Metrics.F(8), Metrics.F(8));
        return target.Contains(point);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        _pressedOnSwitch = e.Button == MouseButtons.Left && OnSwitch(e.Location);
        if (_pressedOnSwitch) Focus();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        // Like any button: it acts when the mouse button is let go on it.
        var clicked = _pressedOnSwitch && e.Button == MouseButtons.Left && OnSwitch(e.Location);
        _pressedOnSwitch = false;
        if (clicked) Toggled?.Invoke(!_on);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Space)
        {
            e.Handled = true;
            Toggled?.Invoke(!_on);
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
        if (Width <= 0 || Height <= 0) return;
        Painter.Smooth(g);

        var (from, to) = Palette.Header(_mood);
        using (var gradient = new LinearGradientBrush(
            new Rectangle(0, 0, Width, Height), from, to, LinearGradientMode.ForwardDiagonal))
        {
            // One pixel more all round, so the brush's seam never shows at an edge.
            g.FillRectangle(gradient, -1, -1, Width + 2, Height + 2);
        }

        // The eye on its tile: white at 18% on the gradient.
        float padding = Metrics.F(16), tile = Metrics.F(40);
        var tileBounds = new RectangleF(padding, (Height - tile) / 2f, tile, tile);
        Painter.FillRounded(g, Color.FromArgb(46, Color.White), tileBounds, Metrics.F(10));
        var glyphSize = Metrics.Px(24);
        if (_glyph is null || _glyphMood != _mood || _glyphSize != glyphSize)
        {
            _glyph?.Dispose();
            _glyph = EyeGlyph.Render(glyphSize, _mood, Color.White, Color.White);
            _glyphMood = _mood;
            _glyphSize = glyphSize;
        }
        g.DrawImageUnscaled(
            _glyph, (int)Math.Round(tileBounds.X + (tile - glyphSize) / 2f), (int)Math.Round(tileBounds.Y + (tile - glyphSize) / 2f));

        // The name, and under it the status line on at most two lines.
        var switchBounds = SwitchBounds;
        var textLeft = (int)Math.Round(tileBounds.Right + Metrics.F(12));
        var textWidth = (int)Math.Round(switchBounds.Left - Metrics.F(12)) - textLeft;
        var title = TitleFont ?? Font;
        var status = StatusFont ?? Font;
        var titleHeight = TextRenderer.MeasureText("LookLeap", title, Size.Empty, TextFormatFlags.NoPadding).Height;
        var lineHeight = TextRenderer.MeasureText("Ag", status, Size.Empty, TextFormatFlags.NoPadding).Height;
        var statusHeight = Math.Min(Painter.WrappedHeight(_status, status, textWidth), 2 * lineHeight);
        var gap = Metrics.Px(2);
        var top = (Height - (titleHeight + gap + statusHeight)) / 2;
        TextRenderer.DrawText(
            g, "LookLeap", title, new Rectangle(textLeft, top, textWidth, titleHeight), Color.White,
            TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
        TextRenderer.DrawText(
            g, _status, status, new Rectangle(textLeft, top + titleHeight + gap, textWidth, statusHeight),
            // White at 85% over the gradient; this kind of text cannot be translucent itself.
            Painter.Mix(Painter.Mix(from, to, 0.5f), Color.White, 0.85f), Painter.WrapFlags | TextFormatFlags.EndEllipsis);

        SwitchPainter.Draw(g, switchBounds, _on ? 1f : 0f, SwitchLook.Header, Palette);
        if (Focused && ShowFocusCues)
        {
            var ring = switchBounds;
            ring.Inflate(Metrics.F(3), Metrics.F(3));
            Painter.StrokeRounded(g, Color.White, ring, ring.Height / 2f, Metrics.F(1.5f));
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _glyph?.Dispose();
            _glyph = null;
        }
        base.Dispose(disposing);
    }
}
