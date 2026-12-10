using System.Drawing.Drawing2D;

namespace LookLeap.App;

/// <summary>
/// A small designed window for the few moments LookLeap has to say
/// something: the welcome on first run, the camera being blocked, an update
/// on offer. A coloured band with the eye and a title, the text, and one or
/// two buttons. It waits for an answer and returns true for the first button.
/// </summary>
internal sealed class MessageDialog : ScaledForm
{
    private const int DesignWidth = 440;

    private readonly Mood _mood;
    private readonly string _title;
    private readonly TextLabel _body = new();
    private readonly PanelButton _first = new() { Look = ButtonLook.Prominent };
    private readonly PanelButton? _second;
    private Font? _titleFont;
    private Bitmap? _glyph;

    private MessageDialog(Point near, Mood mood, string title, string body, string firstButton, string? secondButton)
        : base(near)
    {
        _mood = mood;
        _title = title;
        Text = AppInfo.Name;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = true;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        DoubleBuffered = true;

        _body.Text = body;
        _body.Colour = Colours.Text;
        _body.BackColor = Colours.Window;
        _first.Text = firstButton;
        _first.Palette = Colours;
        _first.BackColor = Colours.Window;
        _first.DialogResult = DialogResult.OK;
        Controls.AddRange([_body, _first]);
        AcceptButton = _first;
        if (secondButton is not null)
        {
            _second = new PanelButton
            {
                Text = secondButton, Palette = Colours, BackColor = Colours.Window, DialogResult = DialogResult.Cancel,
            };
            Controls.Add(_second);
            CancelButton = _second;
        }
        else
        {
            // Esc closes a window with a single button too.
            CancelButton = _first;
        }
        ApplyLayout();

        var area = Screen.FromPoint(near).WorkingArea;
        Location = new Point(
            area.Left + Math.Max((area.Width - Width) / 2, 0), area.Top + Math.Max((area.Height - Height) / 3, 0));
    }

    private int BandHeight => Metrics.Px(72);

    protected override Size LayoutForScale()
    {
        var s = Metrics;
        int width = s.Px(DesignWidth), pad = s.Px(20);
        _titleFont?.Dispose();
        _titleFont = FontSet.Make("Segoe UI Semibold", 17, s);
        _body.Font = Fonts.Body;
        _first.Font = Fonts.Body;
        if (_second is not null) _second.Font = Fonts.Body;

        var bodyTop = BandHeight + pad;
        var bodyHeight = Painter.WrappedHeight(_body.Text, Fonts.Body, width - 2 * pad);
        _body.Bounds = new Rectangle(pad, bodyTop, width - 2 * pad, bodyHeight);

        var buttonHeight = s.Px(30);
        var buttonTop = bodyTop + bodyHeight + pad;
        var right = width - pad;
        if (_second is not null)
        {
            var secondWidth = Math.Max(_second.FittingWidth(s.Px(16)), s.Px(84));
            _second.Bounds = new Rectangle(right - secondWidth, buttonTop, secondWidth, buttonHeight);
            right = _second.Left - s.Px(8);
        }
        var firstWidth = Math.Max(_first.FittingWidth(s.Px(16)), s.Px(84));
        _first.Bounds = new Rectangle(right - firstWidth, buttonTop, firstWidth, buttonHeight);
        return new Size(width, buttonTop + buttonHeight + pad);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        var s = Metrics;
        Painter.Smooth(g);
        // The band: the same gradient as the panel's header.
        var (from, to) = Palette.Header(_mood);
        var band = new Rectangle(0, 0, ClientSize.Width, BandHeight);
        using (var gradient = new LinearGradientBrush(band, from, to, LinearGradientMode.ForwardDiagonal))
        {
            g.FillRectangle(gradient, -1, -1, band.Width + 2, band.Height + 1);
        }
        float tile = s.F(40), left = s.F(20);
        var tileBounds = new RectangleF(left, (BandHeight - tile) / 2f, tile, tile);
        Painter.FillRounded(g, Color.FromArgb(46, Color.White), tileBounds, s.F(10));
        var glyphSize = s.Px(24);
        if (_glyph is null || _glyph.Width != glyphSize)
        {
            _glyph?.Dispose();
            _glyph = EyeGlyph.Render(glyphSize, _mood, Color.White, Color.White);
        }
        g.DrawImageUnscaled(
            _glyph, (int)Math.Round(tileBounds.X + (tile - glyphSize) / 2f), (int)Math.Round(tileBounds.Y + (tile - glyphSize) / 2f));
        // The title, on one or two lines, centred beside the tile.
        var textLeft = (int)Math.Round(tileBounds.Right + s.F(14));
        var textWidth = ClientSize.Width - textLeft - s.Px(16);
        var titleFont = _titleFont ?? Font;
        var titleHeight = Math.Min(Painter.WrappedHeight(_title, titleFont, textWidth), BandHeight);
        TextRenderer.DrawText(
            g, _title, titleFont, new Rectangle(textLeft, (BandHeight - titleHeight) / 2, textWidth, titleHeight),
            Color.White, Painter.WrapFlags | TextFormatFlags.EndEllipsis);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        TakeFocus();
        _first.Focus();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _glyph?.Dispose();
            _titleFont?.Dispose();
        }
        base.Dispose(disposing);
    }

    /// <summary>
    /// Shows the window in the middle of the display the cursor is on and
    /// waits for the answer. Returns true when the first button was chosen.
    /// </summary>
    public static bool Ask(Mood mood, string title, string body, string firstButton, string? secondButton = null)
    {
        using var dialog = new MessageDialog(Cursor.Position, mood, title, body, firstButton, secondButton);
        _open = dialog;
        try
        {
            return dialog.ShowDialog() == DialogResult.OK;
        }
        finally
        {
            _open = null;
        }
    }

    /// <summary>The window that is waiting for an answer right now, if any.</summary>
    private static MessageDialog? _open;

    /// <summary>
    /// When a window is waiting for an answer, brings it to the front and
    /// returns true. The eye in the tray asks this before it opens the panel,
    /// so that a question is not left hidden behind it.
    /// </summary>
    public static bool BringOpenDialogToFront()
    {
        if (_open is not { IsDisposed: false } dialog) return false;
        dialog.TakeFocus();
        return true;
    }
}
