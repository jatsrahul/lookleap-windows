using System.Drawing.Imaging;

namespace LookLeap.App;

/// <summary>
/// Takes pictures of the app's own windows. A window is asked to draw
/// itself into a bitmap, so nothing else on the screen is ever captured.
/// </summary>
internal static class Snapshot
{
    /// <summary>A picture of <paramref name="control"/> with everything on it, or null when it has no size.</summary>
    public static Bitmap? Of(Control control)
    {
        if (control.IsDisposed || control.Width < 1 || control.Height < 1) return null;
        var picture = new Bitmap(control.Width, control.Height, PixelFormat.Format24bppRgb);
        try
        {
            control.DrawToBitmap(picture, new Rectangle(0, 0, control.Width, control.Height));
            return picture;
        }
        catch (Exception)
        {
            picture.Dispose();
            throw;
        }
    }

    public static void SavePng(Bitmap picture, string path) => picture.Save(path, ImageFormat.Png);
}
