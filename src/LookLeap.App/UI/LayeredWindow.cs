using System.Drawing.Imaging;

namespace LookLeap.App;

/// <summary>Drawing for the small see-through windows: the ring after a jump and the pill.</summary>
internal static class LayeredWindow
{
    /// <summary>Puts a picture with transparency on screen as the window's whole content.</summary>
    public static bool Present(IntPtr window, Bitmap picture, Point topLeft, byte opacity)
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
                window, screenDc, ref position, ref size, memoryDc, ref source, 0, ref blend, NativeMethods.ULW_ALPHA);
        }
        finally
        {
            if (previous != IntPtr.Zero) NativeMethods.SelectObject(memoryDc, previous);
            if (bitmap != IntPtr.Zero) NativeMethods.DeleteObject(bitmap);
            NativeMethods.DeleteDC(memoryDc);
            NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
        }
    }
}
