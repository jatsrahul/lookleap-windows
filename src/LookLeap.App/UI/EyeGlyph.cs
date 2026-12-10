using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace LookLeap.App;

/// <summary>
/// The eye, drawn in code: open while following, crossed out while resting or
/// off, with a warning badge when something needs attention. The same
/// drawing serves the tray icon and the tile in the panel's header, so no
/// picture files are needed for it.
/// </summary>
internal static class EyeGlyph
{
    /// <summary>
    /// Draws the eye for <paramref name="mood"/> into a square picture of
    /// <paramref name="size"/> pixels with a transparent background.
    /// </summary>
    /// <param name="ink">The colour of the eye.</param>
    /// <param name="badge">The colour of the warning badge.</param>
    public static Bitmap Render(int size, Mood mood, Color ink, Color badge)
    {
        var picture = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(picture);
        Painter.Smooth(g);
        g.Clear(Color.Transparent);
        // The shapes below are laid out on a 24 x 24 grid.
        g.ScaleTransform(size / 24f, size / 24f);

        using var pen = new Pen(ink, 1.9f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        using var fill = new SolidBrush(ink);

        // The almond outline: an upper and a lower lid meeting in two corners.
        using (var lids = new GraphicsPath())
        {
            lids.AddBezier(2.2f, 12f, 6.2f, 5.2f, 17.8f, 5.2f, 21.8f, 12f);
            lids.AddBezier(21.8f, 12f, 17.8f, 18.8f, 6.2f, 18.8f, 2.2f, 12f);
            lids.CloseFigure();
            g.DrawPath(pen, lids);
        }
        // The iris.
        g.FillEllipse(fill, 12f - 3.3f, 12f - 3.3f, 6.6f, 6.6f);

        if (mood == Mood.Resting)
        {
            // A stroke through the eye, with a thin gap beside it so the two do not run together.
            Erase(g, eraser => g.DrawLine(eraser, 5.9f, 3.4f, 21.3f, 19.6f), 1.7f);
            g.DrawLine(pen, 4.2f, 4.2f, 19.8f, 19.8f);
        }
        else if (mood == Mood.Attention)
        {
            // A warning triangle over the lower right corner, with an exclamation mark cut out of it.
            PointF[] triangle = [new(18f, 11.6f), new(23.6f, 21.6f), new(12.4f, 21.6f)];
            Erase(g, eraser => g.DrawPolygon(eraser, triangle), 3.6f);
            using (var badgeBrush = new SolidBrush(badge))
            using (var badgePen = new Pen(badge, 1.4f) { LineJoin = LineJoin.Round })
            {
                g.FillPolygon(badgeBrush, triangle);
                g.DrawPolygon(badgePen, triangle);
            }
            Erase(g, eraser => g.DrawLine(eraser, 18f, 15.2f, 18f, 18.3f), 1.5f);
            Erase(g, eraser => g.DrawLine(eraser, 18f, 20.1f, 18f, 20.2f), 1.5f);
        }
        return picture;
    }

    /// <summary>Draws with a pen that removes what is underneath instead of covering it.</summary>
    private static void Erase(Graphics g, Action<Pen> draw, float width)
    {
        var mode = g.CompositingMode;
        g.CompositingMode = CompositingMode.SourceCopy;
        using (var eraser = new Pen(Color.Transparent, width) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
        {
            draw(eraser);
        }
        g.CompositingMode = mode;
    }

    /// <summary>
    /// The eye as a tray icon: light on a dark taskbar, dark on a light one,
    /// with an amber badge either way. The caller owns the icon.
    /// </summary>
    public static Icon TrayIcon(Mood mood, int size, bool lightTaskbar)
    {
        var ink = lightTaskbar ? Color.FromArgb(0x1E, 0x29, 0x3B) : Color.White;
        using var picture = Render(size, mood, ink, Color.FromArgb(0xF5, 0x9E, 0x0B));
        var handle = picture.GetHicon();
        try
        {
            // A copy that owns its own handle; the first one is released right here.
            using var borrowed = Icon.FromHandle(handle);
            return (Icon)borrowed.Clone();
        }
        finally
        {
            NativeMethods.DestroyIcon(handle);
        }
    }
}
