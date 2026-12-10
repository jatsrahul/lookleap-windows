namespace LookLeap.App;

/// <summary>
/// A piece of text. It is drawn with exactly the rules the panel uses to
/// measure it, so text that was given room for two lines never needs three.
/// </summary>
internal sealed class TextLabel : Control
{
    private Color _colour = Color.Black;

    public TextLabel()
    {
        SetStyle(
            ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
            | ControlStyles.ResizeRedraw, true);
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

    /// <summary>One line, cut short with "…" when it does not fit; otherwise the text wraps.</summary>
    public bool SingleLine { get; set; }
    /// <summary>For a single line: against the right edge instead of the left.</summary>
    public bool AlignRight { get; set; }

    protected override void OnTextChanged(EventArgs e)
    {
        base.OnTextChanged(e);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        if (string.IsNullOrEmpty(Text)) return;
        var flags = SingleLine
            ? TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding
              | TextFormatFlags.EndEllipsis | (AlignRight ? TextFormatFlags.Right : TextFormatFlags.Left)
            : Painter.WrapFlags | TextFormatFlags.EndEllipsis;
        TextRenderer.DrawText(g, Text, Font, ClientRectangle, _colour, flags);
    }
}
