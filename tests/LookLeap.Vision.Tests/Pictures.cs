using StbImageSharp;

namespace LookLeap.Vision.Tests;

/// <summary>A camera frame as the library takes it: BGRA, rows from top to bottom.</summary>
internal sealed record Frame(byte[] Bgra, int Width, int Height, int Stride);

/// <summary>The three test pictures, decoded once, and ways to disturb them.</summary>
internal static class Pictures
{
    public const string Left = "face-image-left";
    public const string Centre = "face-centre";
    public const string Right = "face-image-right";
    public static readonly string[] All = [Left, Centre, Right];

    private static readonly Dictionary<string, Frame> Cache = new();

    public static Frame Load(string name)
    {
        lock (Cache)
        {
            if (Cache.TryGetValue(name, out Frame? cached)) return cached;
            string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", name + ".jpg");
            ImageResult image = ImageResult.FromMemory(File.ReadAllBytes(path), ColorComponents.RedGreenBlueAlpha);
            byte[] bgra = (byte[])image.Data.Clone();
            for (int i = 0; i < bgra.Length; i += 4)
            {
                (bgra[i], bgra[i + 2]) = (bgra[i + 2], bgra[i]);
            }
            var frame = new Frame(bgra, image.Width, image.Height, image.Width * 4);
            Cache[name] = frame;
            return frame;
        }
    }

    /// <summary>A frame of one flat colour.</summary>
    public static Frame Flat(int width, int height, byte level)
    {
        byte[] bgra = new byte[width * height * 4];
        Array.Fill(bgra, level);
        for (int i = 3; i < bgra.Length; i += 4) bgra[i] = 255;
        return new Frame(bgra, width, height, width * 4);
    }

    /// <summary>The same picture moved sideways; the column that scrolls in repeats the edge.</summary>
    public static Frame Shifted(Frame source, int pixels)
    {
        byte[] bgra = new byte[source.Bgra.Length];
        for (int y = 0; y < source.Height; y++)
        {
            for (int x = 0; x < source.Width; x++)
            {
                int from = Math.Clamp(x - pixels, 0, source.Width - 1);
                Buffer.BlockCopy(source.Bgra, y * source.Stride + from * 4, bgra, y * source.Stride + x * 4, 4);
            }
        }
        return source with { Bgra = bgra };
    }

    /// <summary>The same picture with every byte changed by up to <paramref name="levels"/> either way, like camera noise.</summary>
    public static Frame Noisy(Frame source, int levels, int seed)
    {
        var random = new Random(seed);
        byte[] bgra = new byte[source.Bgra.Length];
        for (int i = 0; i < bgra.Length; i++)
        {
            bgra[i] = (byte)Math.Clamp(source.Bgra[i] + random.Next(-levels, levels + 1), 0, 255);
        }
        return source with { Bgra = bgra };
    }

    /// <summary>The same picture in a buffer whose rows are longer than the picture is wide.</summary>
    public static Frame Padded(Frame source, int extraBytesPerRow)
    {
        int stride = source.Stride + extraBytesPerRow;
        byte[] bgra = new byte[stride * source.Height];
        Array.Fill(bgra, (byte)0x5A);
        for (int y = 0; y < source.Height; y++)
        {
            Buffer.BlockCopy(source.Bgra, y * source.Stride, bgra, y * stride, source.Width * 4);
        }
        return new Frame(bgra, source.Width, source.Height, stride);
    }

    /// <summary>The picture at half its size (each pixel the mean of four).</summary>
    public static Frame Halved(Frame source)
    {
        int width = source.Width / 2, height = source.Height / 2;
        byte[] bgra = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                for (int c = 0; c < 4; c++)
                {
                    int a = (2 * y) * source.Stride + (2 * x) * 4 + c;
                    int b = a + source.Stride;
                    bgra[(y * width + x) * 4 + c] = (byte)((source.Bgra[a] + source.Bgra[a + 4] + source.Bgra[b] + source.Bgra[b + 4] + 2) / 4);
                }
            }
        }
        return new Frame(bgra, width, height, width * 4);
    }

    /// <summary>The picture as a mirror would show it.</summary>
    public static Frame Mirrored(Frame source)
    {
        byte[] bgra = new byte[source.Bgra.Length];
        for (int y = 0; y < source.Height; y++)
        {
            for (int x = 0; x < source.Width; x++)
            {
                Buffer.BlockCopy(source.Bgra, y * source.Stride + (source.Width - 1 - x) * 4, bgra, y * source.Stride + x * 4, 4);
            }
        }
        return source with { Bgra = bgra };
    }

    /// <summary>The picture at twice its size (every pixel becomes four).</summary>
    public static Frame Doubled(Frame source)
    {
        int width = source.Width * 2, height = source.Height * 2;
        byte[] bgra = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                Buffer.BlockCopy(source.Bgra, (y / 2) * source.Stride + (x / 2) * 4, bgra, (y * width + x) * 4, 4);
            }
        }
        return new Frame(bgra, width, height, width * 4);
    }

    /// <summary>
    /// The picture turned clockwise about its centre, as if the camera (or the head) were tilted.
    /// Corners that turn into view repeat the edge.
    /// </summary>
    public static Frame Turned(Frame source, double degrees)
    {
        double angle = degrees * Math.PI / 180, cos = Math.Cos(angle), sin = Math.Sin(angle);
        double cx = (source.Width - 1) / 2.0, cy = (source.Height - 1) / 2.0;
        byte[] bgra = new byte[source.Bgra.Length];
        for (int y = 0; y < source.Height; y++)
        {
            for (int x = 0; x < source.Width; x++)
            {
                // Where this pixel comes from: turn back by the angle.
                double dx = x - cx, dy = y - cy;
                double sx = Math.Clamp(cx + cos * dx + sin * dy, 0, source.Width - 1);
                double sy = Math.Clamp(cy - sin * dx + cos * dy, 0, source.Height - 1);
                int x0 = (int)sx, y0 = (int)sy;
                int x1 = Math.Min(x0 + 1, source.Width - 1), y1 = Math.Min(y0 + 1, source.Height - 1);
                double fx = sx - x0, fy = sy - y0;
                for (int c = 0; c < 4; c++)
                {
                    double top = source.Bgra[y0 * source.Stride + x0 * 4 + c] * (1 - fx) + source.Bgra[y0 * source.Stride + x1 * 4 + c] * fx;
                    double bottom = source.Bgra[y1 * source.Stride + x0 * 4 + c] * (1 - fx) + source.Bgra[y1 * source.Stride + x1 * 4 + c] * fx;
                    bgra[y * source.Stride + x * 4 + c] = (byte)Math.Round(top * (1 - fy) + bottom * fy);
                }
            }
        }
        return source with { Bgra = bgra };
    }

    /// <summary>The picture at another size, each new pixel the mean of the old pixels it covers.</summary>
    public static Frame Scaled(Frame source, double factor)
    {
        int width = Math.Max(1, (int)Math.Round(source.Width * factor)), height = Math.Max(1, (int)Math.Round(source.Height * factor));
        byte[] bgra = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        {
            int top = y * source.Height / height, bottom = Math.Max(top + 1, (y + 1) * source.Height / height);
            for (int x = 0; x < width; x++)
            {
                int left = x * source.Width / width, right = Math.Max(left + 1, (x + 1) * source.Width / width);
                for (int c = 0; c < 4; c++)
                {
                    int sum = 0;
                    for (int sy = top; sy < bottom; sy++)
                    {
                        for (int sx = left; sx < right; sx++) sum += source.Bgra[sy * source.Stride + sx * 4 + c];
                    }
                    bgra[(y * width + x) * 4 + c] = (byte)(sum / ((bottom - top) * (right - left)));
                }
            }
        }
        return new Frame(bgra, width, height, width * 4);
    }

    /// <summary>A copy of <paramref name="background"/> with <paramref name="picture"/> laid on top at (left, top).</summary>
    public static Frame Paste(Frame background, Frame picture, int left, int top)
    {
        byte[] bgra = (byte[])background.Bgra.Clone();
        for (int y = 0; y < picture.Height; y++)
        {
            int targetY = top + y;
            if (targetY < 0 || targetY >= background.Height) continue;
            int count = Math.Min(picture.Width, background.Width - left);
            if (count <= 0) continue;
            Buffer.BlockCopy(picture.Bgra, y * picture.Stride, bgra, targetY * background.Stride + left * 4, count * 4);
        }
        return background with { Bgra = bgra };
    }

    public static FaceMeasurement? Analyze(this FaceAnalyzer analyzer, Frame frame)
    {
        return analyzer.Analyze(frame.Bgra, frame.Width, frame.Height, frame.Stride);
    }

    public static string Describe(string name, FaceMeasurement m)
    {
        return FormattableString.Invariant(
            $"VISION {name} yaw={m.Features[0]:+0.000;-0.000} pitch={m.Features[1]:+0.000;-0.000} noseX={m.Features[2]:+0.000;-0.000} noseY={m.Features[3]:+0.000;-0.000} eyeX={m.Features[4]:+0.000;-0.000} eyeY={m.Features[5]:+0.000;-0.000} quality={m.Quality:0.00}");
    }
}
