namespace LookLeap.App;

/// <summary>
/// A row of choices of which exactly one is selected (Instant | Fast |
/// Balanced | Relaxed), drawn by the app itself. Like the switch, it only
/// reports the user's wish; the panel shows the new choice once the setting
/// has changed.
/// </summary>
internal sealed class SegmentedControl : Control
{
    private string[] _items = [];
    private int _selected = -1;
    private int _hover = -1;

    /// <summary>The user picked the choice with this index.</summary>
    public event Action<int>? Picked;

    public Palette Palette { get; set; } = Palette.Light;
    /// <summary>The font of the selected choice; the others use <see cref="Control.Font"/>.</summary>
    public Font? SelectedFont { get; set; }
    public float CornerRadius { get; set; } = 7f;

    public SegmentedControl()
    {
        SetStyle(
            ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
            | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        TabStop = true;
        AccessibleRole = AccessibleRole.Grouping;
    }

    public string[] Items
    {
        get => _items;
        set
        {
            _items = value;
            Invalidate();
        }
    }

    /// <summary>What the control shows. Setting it never raises <see cref="Picked"/>.</summary>
    public int SelectedIndex
    {
        get => _selected;
        set
        {
            if (_selected == value) return;
            _selected = value;
            AccessibleDescription = value >= 0 && value < _items.Length ? _items[value] : "";
            Invalidate();
        }
    }

    private RectangleF SegmentBounds(int index)
    {
        if (_items.Length == 0) return RectangleF.Empty;
        var inset = Math.Max(2f, Height * 0.08f);
        var width = (Width - 2 * inset) / _items.Length;
        return new RectangleF(inset + index * width, inset, width, Height - 2 * inset);
    }

    private int IndexAt(Point point)
    {
        for (var index = 0; index < _items.Length; index++)
        {
            if (SegmentBounds(index).Contains(point)) return index;
        }
        return -1;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var over = IndexAt(e.Location);
        if (over != _hover)
        {
            _hover = over;
            Invalidate();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hover != -1)
        {
            _hover = -1;
            Invalidate();
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        Focus();
        var index = IndexAt(e.Location);
        if (index >= 0 && index != _selected) Picked?.Invoke(index);
    }

    // The arrow keys move the choice; without this they would move the focus instead.
    protected override bool IsInputKey(Keys keyData) =>
        (keyData & Keys.KeyCode) is Keys.Left or Keys.Right || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        var step = e.KeyCode switch { Keys.Left => -1, Keys.Right => 1, _ => 0 };
        if (step == 0 || _items.Length == 0) return;
        var wanted = Math.Clamp(_selected + step, 0, _items.Length - 1);
        if (wanted != _selected) Picked?.Invoke(wanted);
        e.Handled = true;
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
        var all = new RectangleF(0, 0, Width, Height);
        var groove = Palette.IsDark ? Painter.Mix(Palette.Card, Color.Black, 0.25f) : Painter.Mix(Palette.Card, Palette.Groove, 0.55f);
        Painter.FillRounded(g, groove, all, CornerRadius);

        for (var index = 0; index < _items.Length; index++)
        {
            var bounds = SegmentBounds(index);
            var selected = index == _selected;
            if (selected)
            {
                // The chosen part stands out as a raised tile.
                Painter.FillRounded(g, Palette.Control, bounds, Math.Max(CornerRadius - 2f, 2f));
                Painter.StrokeRounded(g, Color.FromArgb(40, 0, 0, 0), bounds, Math.Max(CornerRadius - 2f, 2f));
            }
            else if (index == _hover)
            {
                Painter.FillRounded(g, Color.FromArgb(Palette.IsDark ? 30 : 110, Palette.Control), bounds, Math.Max(CornerRadius - 2f, 2f));
            }
            var font = selected && SelectedFont is not null ? SelectedFont : Font;
            var colour = selected ? (Palette.IsDark ? Palette.Text : Palette.Teal) : Palette.SecondaryText;
            TextRenderer.DrawText(
                g, _items[index], font, Rectangle.Round(bounds), colour,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix
                | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
        }
        if (Focused && ShowFocusCues)
        {
            Painter.StrokeRounded(g, Palette.Text, new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), CornerRadius);
        }
    }
}
