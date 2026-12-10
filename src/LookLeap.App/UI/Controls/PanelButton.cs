namespace LookLeap.App;

internal enum ButtonLook
{
    /// <summary>An ordinary button: a light tile with a thin border.</summary>
    Plain,
    /// <summary>The one button that matters most right now: teal with white text.</summary>
    Prominent,
    /// <summary>Text only, in the accent colour, like a link.</summary>
    Link,
}

/// <summary>
/// A button drawn by the app itself in one of three looks. It is still a
/// real Windows button underneath, so the keyboard, screen readers and
/// "press Enter" all work as usual.
/// </summary>
internal sealed class PanelButton : Button
{
    private bool _hover;
    private bool _pressed;

    public Palette Palette { get; set; } = Palette.Light;
    public ButtonLook Look { get; set; } = ButtonLook.Plain;
    public float CornerRadius { get; set; } = 6f;

    public PanelButton()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        UseMnemonic = false;
        Cursor = Cursors.Hand;
    }

    /// <summary>The width the button needs for its text, with the look's side padding.</summary>
    public int FittingWidth(int sidePadding) => Painter.TextWidth(Text, Font) + 2 * sidePadding;

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        _hover = true;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hover = false;
        _pressed = false;
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs mevent)
    {
        base.OnMouseDown(mevent);
        if (mevent.Button == MouseButtons.Left) _pressed = true;
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs mevent)
    {
        base.OnMouseUp(mevent);
        _pressed = false;
        Invalidate();
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        base.OnEnabledChanged(e);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs pevent)
    {
        var g = pevent.Graphics;
        g.Clear(BackColor);
        Painter.Smooth(g);
        var bounds = new RectangleF(0.5f, 0.5f, Width - 1, Height - 1);
        Color text;
        switch (Look)
        {
            case ButtonLook.Prominent:
            {
                var fill = !Enabled ? Palette.Groove : _pressed ? Palette.TealPressed : _hover ? Palette.TealHover : Palette.Teal;
                Painter.FillRounded(g, fill, bounds, CornerRadius);
                text = Color.White;
                break;
            }
            case ButtonLook.Link:
                text = !Enabled ? Palette.DisabledText : _pressed ? Palette.TealPressed : Palette.IsDark ? Palette.TealHover : Palette.Teal;
                break;
            default:
            {
                var fill = _pressed ? Palette.ControlPressed : _hover ? Palette.ControlHover : Palette.Control;
                Painter.FillRounded(g, fill, bounds, CornerRadius);
                Painter.StrokeRounded(g, Palette.ControlBorder, bounds, CornerRadius);
                text = Enabled ? Palette.Text : Palette.DisabledText;
                break;
            }
        }
        var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis
            | (Look == ButtonLook.Link ? TextFormatFlags.Left | TextFormatFlags.NoPadding : TextFormatFlags.HorizontalCenter);
        using (var font = Look == ButtonLook.Link && _hover ? new Font(Font, FontStyle.Underline) : null)
        {
            TextRenderer.DrawText(g, Text, font ?? Font, ClientRectangle, text, flags);
        }
        if (Focused && ShowFocusCues)
        {
            Painter.StrokeRounded(g, Look == ButtonLook.Prominent ? Color.White : Palette.Text,
                new RectangleF(2.5f, 2.5f, Width - 5, Height - 5), Math.Max(CornerRadius - 2f, 1f));
        }
    }
}
