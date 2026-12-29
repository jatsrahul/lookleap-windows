using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace LookLeap.App;

/// <summary>The keys the calibration listens to.</summary>
internal enum CalibrationKey
{
    Space,
    Enter,
    R,
    Escape,
}

/// <summary>What one calibration window should currently show.</summary>
internal abstract record CalibrationContent
{
    public sealed record Intro : CalibrationContent;

    /// <summary>
    /// A dot at (U, V) of the window. Settle runs 0...1 while the eyes
    /// settle, then Fill 0...1 while frames are collected.
    /// </summary>
    public sealed record Dot(double U, double V, double Settle, double Fill) : CalibrationContent;

    /// <summary>The dot is on another display.</summary>
    public sealed record Elsewhere(string ScreenName) : CalibrationContent;

    public sealed record Message(string Title, string Body) : CalibrationContent;
}

internal sealed record CalibrationScene(CalibrationContent Content, string Footer);

/// <summary>
/// One calibration window. It covers one display (or one half of the
/// display in the split test layout), sits above everything else and draws
/// whatever scene the controller gives it.
/// </summary>
internal sealed class CalibrationForm : Form
{
    private readonly Scaling _scale;
    private readonly Action<CalibrationKey> _key;
    private readonly Action _closedByUser;
    private readonly Action _clicked;
    private readonly Rectangle _bounds;
    private CalibrationScene _scene = new(new CalibrationContent.Intro(), "");
    private bool _allowClose;

    /// <param name="bounds">The area to cover, in pixels of the virtual desktop.</param>
    public CalibrationForm(Rectangle bounds, Action<CalibrationKey> key, Action closedByUser, Action clicked)
    {
        _clicked = clicked;
        _key = key;
        _closedByUser = closedByUser;
        _bounds = bounds;
        _scale = new Scaling(DisplayProvider.ScaleAt(new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2)));

        Text = "LookLeap calibration";
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        Bounds = bounds;
        ShowInTaskbar = false;
        TopMost = true;
        KeyPreview = true;
        // Nearly black and a touch see-through, so the desk behind is dimmed, not hidden.
        BackColor = Color.FromArgb(18, 18, 18);
        Opacity = 0.96;
        DoubleBuffered = true;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true);
        if (ScaledForm.AppIcon is { } icon) Icon = icon;
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        // Exactly the display (or the half) it was made for, whatever happened on the way to the screen.
        if (Bounds != _bounds) Bounds = _bounds;
    }

    public CalibrationScene Scene
    {
        get => _scene;
        set
        {
            if (_scene == value) return;
            _scene = value;
            Invalidate();
        }
    }

    /// <summary>Closes the window for good (the user closing it only cancels the calibration).</summary>
    public void CloseForGood()
    {
        _allowClose = true;
        Close();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_allowClose)
        {
            // Alt+F4 on one of the windows cancels the whole calibration; the controller closes them all.
            e.Cancel = true;
            BeginInvoke(_closedByUser);
        }
        base.OnFormClosing(e);
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        // Posted: the click may close this very window.
        if (e.Button == MouseButtons.Left) BeginInvoke(_clicked);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        CalibrationKey? key = keyData switch
        {
            Keys.Space => CalibrationKey.Space,
            Keys.Enter => CalibrationKey.Enter,
            Keys.R => CalibrationKey.R,
            Keys.Escape => CalibrationKey.Escape,
            _ => null,
        };
        if (key is { } pressed)
        {
            _key(pressed);
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void WndProc(ref Message m)
    {
        // The window covers exactly its display; Windows' suggestion to resize it for another scaling is not wanted.
        if (m.Msg == NativeMethods.WM_DPICHANGED)
        {
            m.Result = IntPtr.Zero;
            return;
        }
        base.WndProc(ref m);
    }

    private Font MakeFont(float designPixels, bool strong = false) =>
        FontSet.Make(strong ? "Segoe UI Semibold" : "Segoe UI", designPixels, _scale);

    private static Color White(double opacity) => Color.FromArgb((int)Math.Round(255 * opacity), Color.White);

    /// <summary>Draws text centred in a column of the given width, starting at <paramref name="top"/>; returns its height.</summary>
    private static float DrawCentred(Graphics g, string text, Font font, Color colour, float left, float top, float width)
    {
        using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Near };
        var height = g.MeasureString(text, font, (int)Math.Ceiling(width), format).Height;
        using var brush = new SolidBrush(colour);
        g.DrawString(text, font, brush, new RectangleF(left, top, width, height + 2), format);
        return height;
    }

    private void DrawTitleAndBody(Graphics g, string title, string body)
    {
        var s = _scale;
        var width = Math.Min(ClientSize.Width - s.F(120), s.F(760));
        if (width < s.F(160)) width = Math.Max(ClientSize.Width - s.F(24), 1);
        var left = (ClientSize.Width - width) / 2f;
        using var titleFont = MakeFont(34, strong: true);
        using var bodyFont = MakeFont(19);
        using var format = new StringFormat { Alignment = StringAlignment.Center };
        var titleHeight = g.MeasureString(title, titleFont, (int)Math.Ceiling(width), format).Height;
        var bodyHeight = g.MeasureString(body, bodyFont, (int)Math.Ceiling(width), format).Height;
        var gap = s.F(24);
        var top = Math.Max((ClientSize.Height - (titleHeight + gap + bodyHeight)) / 2f, s.F(12));
        DrawCentred(g, title, titleFont, Color.White, left, top, width);
        DrawCentred(g, body, bodyFont, White(0.85), left, top + titleHeight + gap, width);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var s = _scale;
        g.Clear(BackColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

        switch (_scene.Content)
        {
            case CalibrationContent.Intro:
                DrawTitleAndBody(
                    g, "Teach LookLeap your screens",
                    "Sit the way you normally work. A dot will appear on each display in turn.\n"
                    + "Look at each dot the way you naturally would: turn your head as much as you "
                    + "usually do, no more and no less.\n\n"
                    + PanelText.CalibrationTiming + "\n\n"
                    + "Press Space to start.  Esc cancels.");
                break;

            case CalibrationContent.Message message:
                DrawTitleAndBody(g, message.Title, message.Body);
                break;

            case CalibrationContent.Elsewhere elsewhere:
            {
                using var font = MakeFont(22);
                DrawCentred(
                    g, $"Look at the dot on {elsewhere.ScreenName}", font, White(0.45),
                    s.F(40), ClientSize.Height / 2f - s.F(16), Math.Max(ClientSize.Width - s.F(80), 1));
                break;
            }

            case CalibrationContent.Dot dot:
            {
                var centre = new PointF((float)(ClientSize.Width * dot.U), (float)(ClientSize.Height * dot.V));
                // A ring that closes in on the dot while the eyes settle.
                var ringRadius = s.F(70) - s.F(46) * (float)Math.Clamp(dot.Settle, 0, 1);
                using (var ring = new Pen(White(0.35), s.F(3)))
                {
                    g.DrawEllipse(ring, centre.X - ringRadius, centre.Y - ringRadius, ringRadius * 2, ringRadius * 2);
                }
                // An arc that fills, clockwise from the top, while frames are collected.
                // Windows' drawing library refuses an arc that is too short to
                // have a shape (seen on the first run on a real Windows machine:
                // "An object could not be created ..." from this very call, when
                // the first frame had just been collected). Below two degrees
                // nothing would be visible anyway, so the arc starts from there.
                var sweep = 360f * (float)Math.Clamp(dot.Fill, 0, 1);
                if (sweep >= 2f)
                {
                    var arcRadius = s.F(24);
                    using var arc = new Pen(Color.FromArgb(0x22, 0xB8, 0xCF), s.F(5)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                    g.DrawArc(arc, centre.X - arcRadius, centre.Y - arcRadius, arcRadius * 2, arcRadius * 2, -90f, sweep);
                }
                var dotRadius = s.F(11);
                g.FillEllipse(Brushes.White, centre.X - dotRadius, centre.Y - dotRadius, dotRadius * 2, dotRadius * 2);
                var pupil = s.F(3);
                g.FillEllipse(Brushes.Black, centre.X - pupil, centre.Y - pupil, pupil * 2, pupil * 2);
                break;
            }
        }

        if (_scene.Footer.Length > 0)
        {
            using var font = MakeFont(15);
            DrawCentred(
                g, _scene.Footer, font, White(0.6),
                s.F(40), ClientSize.Height - s.F(56), Math.Max(ClientSize.Width - s.F(80), 1));
        }
    }
}
