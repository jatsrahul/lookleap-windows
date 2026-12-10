using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using LookLeap.Core;

namespace LookLeap.App;

/// <summary>
/// A ring that closes in on the cursor for about a third of a second after
/// a jump, so the eye finds it at once. The window lets every click through
/// to whatever is underneath and never takes the focus.
/// </summary>
internal sealed class JumpRing : IDisposable
{
    /// <summary>How long the ring is on screen, in seconds.</summary>
    private const double Duration = 0.36;
    /// <summary>The window's edge and the ring's widest radius, at 100% scaling.</summary>
    private const float DesignSize = 140f;
    private const float DesignRadius = 56f;

    /// <summary>A bare window: nothing of Windows Forms' own behaviour is wanted here.</summary>
    private sealed class RingWindow : NativeWindow
    {
        public RingWindow()
        {
            CreateHandle(new CreateParams
            {
                Caption = "LookLeap ring",
                Style = NativeMethods.WS_POPUP,
                // Layered: drawn with real transparency. Transparent: the mouse goes through it.
                // No-activate and tool window: it never takes the focus and is not listed anywhere.
                ExStyle = NativeMethods.WS_EX_LAYERED | NativeMethods.WS_EX_TRANSPARENT | NativeMethods.WS_EX_TOPMOST
                    | NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE,
                X = 0, Y = 0, Width = 1, Height = 1,
            });
        }
    }

    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 15 };
    private RingWindow? _window;
    private double _startedAt;
    private Point _centre;
    private float _scale = 1f;
    private bool _showing;
    private bool _disposed;

    public JumpRing()
    {
        _timer.Tick += (_, _) => Step();
    }

    /// <summary>Starts the ring around <paramref name="point"/> (pixels of the virtual desktop).</summary>
    public void Flash(ScreenPoint point)
    {
        if (_disposed) return;
        try
        {
            _window ??= new RingWindow();
            _centre = new Point((int)Math.Round(point.X), (int)Math.Round(point.Y));
            _scale = DisplayProvider.ScaleAt(_centre);
            _startedAt = AppInfo.Now;
            if (!Draw(0))
            {
                Hide();
                return;
            }
            if (!_showing)
            {
                NativeMethods.ShowWindow(_window.Handle, NativeMethods.SW_SHOWNOACTIVATE);
                _showing = true;
            }
            _timer.Start();
        }
        catch (Exception)
        {
            // The ring is decoration; a jump must never fail because of it.
            Hide();
        }
    }

    private void Step()
    {
        var progress = (AppInfo.Now - _startedAt) / Duration;
        if (progress >= 1 || !Draw(progress)) Hide();
    }

    private void Hide()
    {
        _timer.Stop();
        if (_showing && _window is not null) NativeMethods.ShowWindow(_window.Handle, NativeMethods.SW_HIDE);
        _showing = false;
    }

    /// <summary>
    /// Draws the ring for <paramref name="progress"/> (0 at the start, 1 at the
    /// end): it shrinks to a quarter of its size and fades, quickly at first.
    /// </summary>
    private bool Draw(double progress)
    {
        if (_window is null) return false;
        var eased = 1 - Math.Pow(1 - Math.Clamp(progress, 0, 1), 2);
        var size = Math.Max((int)Math.Round(DesignSize * _scale), 8);
        var radius = DesignRadius * _scale * (float)(1 - 0.75 * eased);
        var opacity = (byte)Math.Round(242 * (1 - eased));

        using var picture = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(picture))
        {
            g.Clear(Color.Transparent);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            using var pen = new Pen(Color.FromArgb(0x22, 0xB8, 0xCF), 4f * _scale);
            g.DrawEllipse(pen, size / 2f - radius, size / 2f - radius, radius * 2, radius * 2);
        }
        return Present(picture, new Point(_centre.X - size / 2, _centre.Y - size / 2), opacity);
    }

    /// <summary>Puts a picture with transparency on screen as the window's whole content.</summary>
    private bool Present(Bitmap picture, Point topLeft, byte opacity)
    {
        var screenDc = NativeMethods.GetDC(IntPtr.Zero);
        var memoryDc = NativeMethods.CreateCompatibleDC(screenDc);
        var bitmap = IntPtr.Zero;
        var previous = IntPtr.Zero;
        try
        {
            // A Windows bitmap that keeps the picture's transparency.
            bitmap = picture.GetHbitmap(Color.FromArgb(0));
            previous = NativeMethods.SelectObject(memoryDc, bitmap);
            var size = new NativeMethods.SIZE { Width = picture.Width, Height = picture.Height };
            var position = new NativeMethods.POINT { X = topLeft.X, Y = topLeft.Y };
            var source = new NativeMethods.POINT { X = 0, Y = 0 };
            var blend = new NativeMethods.BLENDFUNCTION
            {
                BlendOp = NativeMethods.AC_SRC_OVER,
                BlendFlags = 0,
                SourceConstantAlpha = opacity,
                AlphaFormat = NativeMethods.AC_SRC_ALPHA,
            };
            return NativeMethods.UpdateLayeredWindow(
                _window!.Handle, screenDc, ref position, ref size, memoryDc, ref source, 0, ref blend, NativeMethods.ULW_ALPHA);
        }
        finally
        {
            if (previous != IntPtr.Zero) NativeMethods.SelectObject(memoryDc, previous);
            if (bitmap != IntPtr.Zero) NativeMethods.DeleteObject(bitmap);
            NativeMethods.DeleteDC(memoryDc);
            NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _timer.Stop();
        _timer.Dispose();
        _window?.DestroyHandle();
        _window = null;
    }
}
