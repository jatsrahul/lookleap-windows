using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace LookLeap.App;

/// <summary>
/// Turns the design's measures (given for 100% scaling) into pixels for one
/// display. Every window asks for the scaling of the display it is on, so
/// the app looks the same size next to other apps at 100%, 150% or 200%.
/// </summary>
internal readonly struct Scaling(float factor)
{
    public float Factor { get; } = factor > 0 ? factor : 1f;

    /// <summary>A design measure in whole pixels.</summary>
    public int Px(float design) => (int)Math.Round(design * Factor);

    /// <summary>A design measure in exact pixels, for drawing.</summary>
    public float F(float design) => design * Factor;

    public static Scaling ForDpi(int dpi) => new(dpi / 96f);
}

/// <summary>
/// The fonts of one window, made for its display's scaling: Segoe UI, the
/// typeface of Windows itself. Sizes are the design's, in pixels at 100%.
/// </summary>
internal sealed class FontSet : IDisposable
{
    public Font Title { get; }
    public Font Body { get; }
    public Font BodyStrong { get; }
    public Font CardTitle { get; }
    public Font Caption { get; }
    public Font Mono { get; }

    public FontSet(Scaling scale)
    {
        Title = Make("Segoe UI Semibold", 15, scale);
        Body = Make("Segoe UI", 13, scale);
        BodyStrong = Make("Segoe UI Semibold", 13, scale);
        CardTitle = Make("Segoe UI Semibold", 12, scale);
        Caption = Make("Segoe UI", 12, scale);
        Mono = Make("Consolas", 12.5f, scale);
    }

    public static Font Make(string family, float designPixels, Scaling scale, FontStyle style = FontStyle.Regular) =>
        new(family, Math.Max(scale.F(designPixels), 6f), style, GraphicsUnit.Pixel);

    public void Dispose()
    {
        Title.Dispose();
        Body.Dispose();
        BodyStrong.Dispose();
        CardTitle.Dispose();
        Caption.Dispose();
        Mono.Dispose();
    }
}

/// <summary>Small drawing helpers shared by the app's own controls.</summary>
internal static class Painter
{
    /// <summary>Smooth edges for everything drawn by hand.</summary>
    public static void Smooth(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
    }

    /// <summary>The outline of a rectangle with rounded corners.</summary>
    public static GraphicsPath RoundedRectangle(RectangleF bounds, float radius)
    {
        var path = new GraphicsPath();
        var d = Math.Min(radius * 2, Math.Min(bounds.Width, bounds.Height));
        if (d <= 0.5f)
        {
            path.AddRectangle(bounds);
            return path;
        }
        path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
        path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
        path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    public static void FillRounded(Graphics g, Color color, RectangleF bounds, float radius)
    {
        using var path = RoundedRectangle(bounds, radius);
        using var brush = new SolidBrush(color);
        g.FillPath(brush, path);
    }

    public static void StrokeRounded(Graphics g, Color color, RectangleF bounds, float radius, float width = 1f)
    {
        using var path = RoundedRectangle(bounds, radius);
        using var pen = new Pen(color, width);
        g.DrawPath(pen, path);
    }

    /// <summary>A colour between two others; 0 gives <paramref name="a"/>, 1 gives <paramref name="b"/>.</summary>
    public static Color Mix(Color a, Color b, float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return Color.FromArgb(
            (int)Math.Round(a.A + (b.A - a.A) * t), (int)Math.Round(a.R + (b.R - a.R) * t),
            (int)Math.Round(a.G + (b.G - a.G) * t), (int)Math.Round(a.B + (b.B - a.B) * t));
    }

    /// <summary>The height <paramref name="text"/> needs when wrapped at <paramref name="width"/> pixels.</summary>
    public static int WrappedHeight(string text, Font font, int width)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        var size = TextRenderer.MeasureText(text, font, new Size(Math.Max(width, 1), int.MaxValue), WrapFlags);
        return size.Height;
    }

    public static int TextWidth(string text, Font font) =>
        TextRenderer.MeasureText(text, font, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width;

    public const TextFormatFlags WrapFlags =
        TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.TextBoxControl;
}
