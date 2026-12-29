using System.Drawing.Drawing2D;

namespace LookLeap.App;

/// <summary>
/// A small window that shows what the camera sees and what LookLeap makes of
/// it. For checking the camera angle and for troubleshooting. Nothing in it
/// is recorded.
/// </summary>
internal sealed class LivePreviewForm : ScaledForm
{
    private const int DesignWidth = 480;
    private const int PictureHeight = 360;
    private const int TextHeight = 262;

    /// <summary>The camera picture, drawn to fit with black bars where its shape differs.</summary>
    private sealed class PictureArea : Control
    {
        private Bitmap? _picture;

        public PictureArea()
        {
            SetStyle(
                ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.ResizeRedraw, true);
            BackColor = Color.Black;
        }

        /// <summary>Shows <paramref name="picture"/> and takes charge of it.</summary>
        public void Display(Bitmap picture)
        {
            var old = _picture;
            _picture = picture;
            old?.Dispose();
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Color.Black);
            if (_picture is not { Width: > 0, Height: > 0 } picture) return;
            var scale = Math.Min((float)Width / picture.Width, (float)Height / picture.Height);
            float width = picture.Width * scale, height = picture.Height * scale;
            g.InterpolationMode = InterpolationMode.Bilinear;
            g.DrawImage(picture, (Width - width) / 2f, (Height - height) / 2f, width, height);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _picture?.Dispose();
                _picture = null;
            }
            base.Dispose(disposing);
        }
    }

    private readonly PictureArea _picture = new();
    private readonly TextLabel _lines = new();

    public LivePreviewForm(Point near) : base(near)
    {
        Text = "LookLeap Live Preview";
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.Manual;
        _lines.Colour = Colours.Text;
        _lines.BackColor = Colours.Window;
        Controls.AddRange([_picture, _lines]);
        ApplyLayout();

        // In the middle of the display it opens on.
        var area = Screen.FromPoint(near).WorkingArea;
        Location = new Point(
            area.Left + Math.Max((area.Width - Width) / 2, 0), area.Top + Math.Max((area.Height - Height) / 2, 0));
    }

    protected override Size LayoutForScale()
    {
        var s = Metrics;
        var width = s.Px(DesignWidth);
        _picture.Bounds = new Rectangle(0, 0, width, s.Px(PictureHeight));
        _lines.Font = Fonts.Mono;
        _lines.Bounds = new Rectangle(s.Px(16), s.Px(PictureHeight + 12), width - s.Px(32), s.Px(TextHeight - 24));
        return new Size(width, s.Px(PictureHeight + TextHeight));
    }

    /// <summary>Shows the newest camera picture. The window takes charge of it.</summary>
    public void ShowPicture(Bitmap picture)
    {
        if (IsDisposed)
        {
            picture.Dispose();
            return;
        }
        _picture.Display(picture);
    }

    /// <summary>Shows the lines of numbers under the picture.</summary>
    public void ShowLines(IEnumerable<string> lines)
    {
        if (!IsDisposed) _lines.Text = string.Join("\n", lines);
    }

    /// <summary>The whole content, for the automated run's picture.</summary>
    public Control Content => this;

    public void Open()
    {
        Show();
        TakeFocus();
    }
}
