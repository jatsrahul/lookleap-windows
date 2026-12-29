using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using LookLeap.Core;

namespace LookLeap.App;

/// <summary>
/// A small dark pill near the cursor with one line of text: "scrolling" while
/// scroll mode is on, or why a window could not be sent. Built like the ring
/// that marks a jump: the window lets every click through and never takes
/// the focus.
/// </summary>
internal sealed class Pill : IDisposable
{
    /// <summary>A bare window: nothing of Windows Forms' own behaviour is wanted here.</summary>
    private sealed class PillWindow : NativeWindow
    {
        public PillWindow()
        {
            CreateHandle(new CreateParams
            {
                Caption = "LookLeap pill",
                Style = NativeMethods.WS_POPUP,
                ExStyle = NativeMethods.WS_EX_LAYERED | NativeMethods.WS_EX_TRANSPARENT | NativeMethods.WS_EX_TOPMOST
                    | NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE,
                X = 0, Y = 0, Width = 1, Height = 1,
            });
        }
    }

    private readonly System.Windows.Forms.Timer _timeout = new();
    private PillWindow? _window;
    private Bitmap? _picture;
    private string _drawn = "";
    private float _drawnScale;
    private Point _shownAt;
    private bool _showing;
    private bool _disposed;

    public Pill()
    {
        _timeout.Tick += (_, _) => Hide();
    }

    public bool IsShowing => _showing;

    /// <summary>A copy of what the pill shows right now, for the automated run's picture; null while hidden.</summary>
    public Bitmap? Picture() => _showing && _picture is not null ? new Bitmap(_picture) : null;

    /// <summary>Shows the text near the cursor and takes it away again after <paramref name="seconds"/>.</summary>
    public void Flash(string text, ScreenPoint cursor, ScreenLayout layout, double seconds = 2)
    {
        Show(text, cursor, layout);
        _timeout.Stop();
        _timeout.Interval = Math.Max((int)Math.Round(seconds * 1000), 1);
        if (_showing) _timeout.Start();
    }

    /// <summary>Shows the text near the cursor, or moves it there when it is showing.</summary>
    public void Show(string text, ScreenPoint cursor, ScreenLayout layout)
    {
        if (_disposed) return;
        try
        {
            _window ??= new PillWindow();
            var at = new Point((int)Math.Round(cursor.X), (int)Math.Round(cursor.Y));
            var scale = DisplayProvider.ScaleAt(at);
            if (_picture is null || text != _drawn || scale != _drawnScale)
            {
                _picture?.Dispose();
                _picture = null;
                _picture = Draw(text, scale);
                _drawn = text;
                _drawnScale = scale;
            }
            else if (_showing && at == _shownAt)
            {
                return;
            }
            var corner = PillPlacement.Corner(
                cursor, _picture.Width, _picture.Height, layout.ScreenContaining(cursor)?.Frame,
                PillPlacement.Offset * scale);
            if (!LayeredWindow.Present(_window.Handle, _picture, new Point((int)corner.X, (int)corner.Y), 255))
            {
                Hide();
                return;
            }
            _shownAt = at;
            if (!_showing)
            {
                NativeMethods.ShowWindow(_window.Handle, NativeMethods.SW_SHOWNOACTIVATE);
                _showing = true;
            }
        }
        catch (Exception)
        {
            // The pill only tells; scrolling must never fail because of it.
            Hide();
        }
    }

    public void Hide()
    {
        _timeout.Stop();
        if (_showing && _window is not null) NativeMethods.ShowWindow(_window.Handle, NativeMethods.SW_HIDE);
        _showing = false;
    }

    private static Bitmap Draw(string text, float scale)
    {
        using var font = new Font("Segoe UI Semibold", 12 * scale, GraphicsUnit.Pixel);
        float width;
        using (var probe = new Bitmap(1, 1))
        using (var g = Graphics.FromImage(probe))
        {
            width = g.MeasureString(text, font, int.MaxValue, StringFormat.GenericTypographic).Width;
        }
        var size = new Size((int)Math.Ceiling(width + 28 * scale), (int)Math.Round(26 * scale));
        var picture = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(picture))
        {
            g.Clear(Color.Transparent);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            var bounds = new RectangleF(1, 1, size.Width - 2, size.Height - 2);
            using var shape = Painter.RoundedRectangle(bounds, bounds.Height / 2);
            using var fill = new SolidBrush(Color.FromArgb(230, 18, 18, 18));
            g.FillPath(fill, shape);
            using var pen = new Pen(Color.FromArgb(0x22, 0xB8, 0xCF), 1.5f * scale);
            g.DrawPath(pen, shape);
            using var format = (StringFormat)StringFormat.GenericTypographic.Clone();
            format.Alignment = StringAlignment.Center;
            format.LineAlignment = StringAlignment.Center;
            g.DrawString(text, font, Brushes.White, new RectangleF(0, 0, size.Width, size.Height), format);
        }
        return picture;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _timeout.Stop();
        _timeout.Dispose();
        _window?.DestroyHandle();
        _window = null;
        _picture?.Dispose();
        _picture = null;
    }
}
