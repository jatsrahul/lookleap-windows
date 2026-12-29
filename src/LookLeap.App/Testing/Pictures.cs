using System.Drawing.Imaging;
using System.Reflection;
using System.Runtime.InteropServices;

namespace LookLeap.App;

/// <summary>A picture the way the camera delivers it: BGRA, rows from top to bottom, no padding.</summary>
internal sealed record PixelFrame(byte[] Bgra, int Width, int Height)
{
    public int Stride => Width * 4;
}

/// <summary>
/// Reads pictures into raw pixels: the frames of recorded footage, and the
/// small sample face the self-test analyses. Windows' own picture decoder
/// does the reading.
/// </summary>
internal static class Pictures
{
    private static (string Path, PixelFrame Frame)? _latest;

    /// <summary>
    /// The pixels of a picture file, or null when it cannot be read. The
    /// latest one is kept: the blink footage shows every picture several
    /// times, and reading it anew each time would make the footage run late.
    /// </summary>
    public static PixelFrame? Load(string path)
    {
        if (_latest is { } kept && kept.Path == path) return kept.Frame;
        var frame = Read(path);
        if (frame is not null) _latest = (path, frame);
        return frame;
    }

    private static PixelFrame? Read(string path)
    {
        try
        {
            using var picture = new Bitmap(path);
            return FromBitmap(picture);
        }
        catch (Exception)
        {
            return null;
        }
    }

    public static PixelFrame FromBitmap(Bitmap picture)
    {
        int width = picture.Width, height = picture.Height;
        var pixels = new byte[width * height * 4];
        // Asking for this format makes Windows convert whatever the file holds to BGRA.
        var data = picture.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
        try
        {
            for (var y = 0; y < height; y++)
            {
                Marshal.Copy(data.Scan0 + y * data.Stride, pixels, y * width * 4, width * 4);
            }
        }
        finally
        {
            picture.UnlockBits(data);
        }
        return new PixelFrame(pixels, width, height);
    }

    /// <summary>A picture made from raw pixels, for showing in a window. The caller owns it.</summary>
    public static Bitmap ToBitmap(PixelFrame frame)
    {
        var picture = new Bitmap(frame.Width, frame.Height, PixelFormat.Format32bppRgb);
        var data = picture.LockBits(new Rectangle(0, 0, frame.Width, frame.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
        try
        {
            for (var y = 0; y < frame.Height; y++)
            {
                Marshal.Copy(frame.Bgra, y * frame.Stride, data.Scan0 + y * data.Stride, frame.Width * 4);
            }
        }
        finally
        {
            picture.UnlockBits(data);
        }
        return picture;
    }

    /// <summary>
    /// A small synthetic picture of a face looking straight at the camera (it
    /// is computer-generated, not a photograph of a person), carried inside
    /// the program. The self-test runs the whole vision path on it, so face
    /// analysis can be checked and timed on any PC without a camera.
    /// </summary>
    public static PixelFrame? SampleFace()
    {
        try
        {
            using var stream = Assembly.GetExecutingAssembly()
                .GetManifestResourceStream("LookLeap.App.Assets.sample-face.jpg");
            if (stream is null) return null;
            using var picture = new Bitmap(stream);
            return FromBitmap(picture);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>A frame of one flat grey, the size a camera delivers: nothing in it may be taken for a face.</summary>
    public static PixelFrame Blank(int width = 640, int height = 480)
    {
        var pixels = new byte[width * height * 4];
        for (var i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = 128;       // blue
            pixels[i + 1] = 120;   // green
            pixels[i + 2] = 115;   // red
            pixels[i + 3] = 255;
        }
        return new PixelFrame(pixels, width, height);
    }
}
