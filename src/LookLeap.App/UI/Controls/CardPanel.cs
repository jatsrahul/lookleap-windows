namespace LookLeap.App;

/// <summary>
/// A card: a rounded tile with a subtle fill that groups related controls.
/// The controls on it are placed by the panel; the card only draws itself.
/// </summary>
internal sealed class CardPanel : Panel
{
    public Palette Palette { get; set; } = Palette.Light;
    public float CornerRadius { get; set; } = 10f;
    /// <summary>The colour around the rounded corners: the window behind the card.</summary>
    public Color Surround { get; set; } = Color.White;

    public CardPanel()
    {
        SetStyle(
            ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
            | ControlStyles.ResizeRedraw, true);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Surround);
        Painter.Smooth(g);
        Painter.FillRounded(g, Palette.Card, new RectangleF(0, 0, Width, Height), CornerRadius);
    }
}

/// <summary>A small filled circle: green, amber, red or grey, in front of a line of text.</summary>
internal sealed class StatusDot : Control
{
    private Color _colour = Palette.Grey;

    public StatusDot()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        SetStyle(ControlStyles.Selectable, false);
        TabStop = false;
    }

    public Color Colour
    {
        get => _colour;
        set
        {
            if (_colour == value) return;
            _colour = value;
            Invalidate();
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        Painter.Smooth(g);
        using var brush = new SolidBrush(_colour);
        g.FillEllipse(brush, 0.5f, 0.5f, Width - 1f, Height - 1f);
    }
}

/// <summary>"More options" with a small arrow that points right when closed and down when open.</summary>
internal sealed class DisclosureRow : Control
{
    private bool _expanded;

    /// <summary>The user asked for the section to be opened (true) or closed (false).</summary>
    public event Action<bool>? Toggled;

    public Palette Palette { get; set; } = Palette.Light;

    public DisclosureRow()
    {
        SetStyle(
            ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
            | ControlStyles.ResizeRedraw | ControlStyles.Selectable | ControlStyles.StandardClick, true);
        SetStyle(ControlStyles.StandardDoubleClick, false);
        TabStop = true;
        Cursor = Cursors.Hand;
        AccessibleRole = AccessibleRole.PushButton;
    }

    public bool Expanded
    {
        get => _expanded;
        set
        {
            if (_expanded == value) return;
            _expanded = value;
            Invalidate();
        }
    }

    protected override void OnClick(EventArgs e)
    {
        base.OnClick(e);
        Focus();
        Toggled?.Invoke(!_expanded);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode is Keys.Space or Keys.Enter)
        {
            e.Handled = true;
            Toggled?.Invoke(!_expanded);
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
        Painter.Smooth(g);
        // The arrow: a small triangle, a third of the row's height.
        var size = Height * 0.34f;
        var cx = size * 0.9f;
        var cy = Height / 2f;
        PointF[] arrow = _expanded
            ? [new(cx - size / 2, cy - size / 3), new(cx + size / 2, cy - size / 3), new(cx, cy + size / 2)]
            : [new(cx - size / 3, cy - size / 2), new(cx + size / 2, cy), new(cx - size / 3, cy + size / 2)];
        using (var brush = new SolidBrush(Palette.SecondaryText))
        {
            g.FillPolygon(brush, arrow);
        }
        var textLeft = (int)Math.Round(size * 2.1f);
        TextRenderer.DrawText(
            g, Text, Font, new Rectangle(textLeft, 0, Width - textLeft, Height), Palette.Text,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine
            | TextFormatFlags.NoPadding);
        if (Focused && ShowFocusCues)
        {
            Painter.StrokeRounded(g, Palette.SecondaryText, new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), 4f);
        }
    }
}

/// <summary>
/// The camera drop-down. A standard Windows list, with one change: turning
/// the mouse wheel over it scrolls the panel instead of silently switching
/// cameras.
/// </summary>
internal sealed class QuietComboBox : ComboBox
{
    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if (DroppedDown)
        {
            base.OnMouseWheel(e);
            return;
        }
        if (e is HandledMouseEventArgs handled) handled.Handled = true;
        // Pass the wheel on to whatever scrolls around this control.
        for (var parent = Parent; parent is not null; parent = parent.Parent)
        {
            if (parent is ScrollableControl { AutoScroll: true } scroller)
            {
                var position = scroller.AutoScrollPosition;
                scroller.AutoScrollPosition = new Point(-position.X, -position.Y - e.Delta);
                break;
            }
        }
    }
}
