namespace LookLeap.Vision;

/// <summary>
/// Decides whether a camera frame differs enough from the last analysed frame
/// to be worth analysing again.
///
/// Someone reading or typing sits almost still, and running face analysis on
/// a picture that has not changed only spends battery. The gate compares a
/// coarse brightness grid over the whole picture, plus a finer grid over the
/// face, with the last analysed frame. It errs towards analysing: any doubt,
/// a frame too small to judge or an old reference means "changed".
///
/// This is the Windows port of the Mac FrameGate, with the same grids and the
/// same thresholds. Frames are BGRA with rows from top to bottom, and the face
/// box is given as in <see cref="FaceMeasurement"/>: fractions of the frame's
/// width and height, measured from the top-left corner. Not thread-safe.
/// </summary>
public sealed class FrameGate
{
    /// <summary>The last analysis is never reused for longer than this many seconds.</summary>
    internal const double MaxAge = 1.0;

    private const int CoarseColumns = 24;
    private const int CoarseRows = 18;
    private const int FaceGrid = 16;

    // Reference grids of the remembered frame, and scratch grids for the frame
    // being judged. Allocated once; the gate runs on every camera frame.
    private readonly byte[] _coarse = new byte[CoarseColumns * CoarseRows];
    private readonly byte[] _face = new byte[FaceGrid * FaceGrid];
    private readonly byte[] _coarseNow = new byte[CoarseColumns * CoarseRows];
    private readonly byte[] _faceNow = new byte[FaceGrid * FaceGrid];

    private bool _hasReference;
    private bool _hasFace;
    private (float X, float Y, float Width, float Height)? _faceBox;
    private double _analysedAt = double.NegativeInfinity;

    /// <summary>Forgets the remembered frame: the next frame counts as changed.</summary>
    public void Reset()
    {
        _hasReference = false;
        _hasFace = false;
        _faceBox = null;
        _analysedAt = double.NegativeInfinity;
    }

    /// <summary>Remembers a frame as the one that was just analysed.</summary>
    /// <param name="bgra">The pixels: 4 bytes per pixel (blue, green, red, alpha), rows from top to bottom.</param>
    /// <param name="width">Width of the frame in pixels.</param>
    /// <param name="height">Height of the frame in pixels.</param>
    /// <param name="stride">Bytes from the start of one row to the start of the next.</param>
    /// <param name="faceBox">
    /// The face's box as fractions of the frame's width and height from the top-left corner
    /// (the Box values of <see cref="FaceMeasurement"/>), or null when no face was found.
    /// </param>
    /// <param name="time">When the frame was taken, in seconds on any steady clock.</param>
    public void Remember(ReadOnlySpan<byte> bgra, int width, int height, int stride,
        (float X, float Y, float Width, float Height)? faceBox, double time)
    {
        if (!Grids(bgra, width, height, stride, faceBox, _coarse, _face, out bool hasFace))
        {
            Reset();
            return;
        }
        _hasReference = true;
        _hasFace = hasFace;
        _faceBox = faceBox;
        _analysedAt = time;
    }

    /// <summary>True when the frame shows the same scene as the remembered frame.</summary>
    /// <param name="bgra">The pixels: 4 bytes per pixel (blue, green, red, alpha), rows from top to bottom.</param>
    /// <param name="width">Width of the frame in pixels.</param>
    /// <param name="height">Height of the frame in pixels.</param>
    /// <param name="stride">Bytes from the start of one row to the start of the next.</param>
    /// <param name="time">When the frame was taken, on the same clock as for <see cref="Remember"/>.</param>
    public bool IsUnchanged(ReadOnlySpan<byte> bgra, int width, int height, int stride, double time)
    {
        if (!_hasReference || !(time - _analysedAt <= MaxAge)) return false;
        if (!Grids(bgra, width, height, stride, _faceBox, _coarseNow, _faceNow, out bool hasFace) || hasFace != _hasFace)
        {
            return false;
        }
        if (Differs(_coarseNow, _coarse, meanLimit: 1.5, bigStep: 10, bigCountLimit: _coarse.Length / 50))
        {
            return false;
        }
        if (_hasFace && Differs(_faceNow, _face, meanLimit: 1.5, bigStep: 8, bigCountLimit: 2))
        {
            return false;
        }
        return true;
    }

    /// <summary>
    /// True when the two grids differ by more than camera noise: either the
    /// average change is above <paramref name="meanLimit"/> grey levels, or more than
    /// <paramref name="bigCountLimit"/> cells changed by more than <paramref name="bigStep"/> levels.
    /// </summary>
    internal static bool Differs(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b, double meanLimit, int bigStep, int bigCountLimit)
    {
        if (a.Length != b.Length || a.IsEmpty) return true;
        int total = 0;
        int big = 0;
        for (int i = 0; i < a.Length; i++)
        {
            int d = Math.Abs(a[i] - b[i]);
            total += d;
            if (d > bigStep) big++;
        }
        return (double)total / a.Length > meanLimit || big > bigCountLimit;
    }

    /// <summary>
    /// Brightness grids of a frame. Returns false for a frame this code cannot judge
    /// (too small, or a buffer that does not match its stated size).
    /// </summary>
    private static bool Grids(ReadOnlySpan<byte> bgra, int width, int height, int stride,
        (float X, float Y, float Width, float Height)? faceBox, Span<byte> coarse, Span<byte> face, out bool hasFace)
    {
        hasFace = false;
        if (width < 64 || height < 48 || stride < (long)width * 4
            || bgra.Length < (long)stride * (height - 1) + (long)width * 4)
        {
            return false;
        }

        for (int row = 0; row < CoarseRows; row++)
        {
            for (int column = 0; column < CoarseColumns; column++)
            {
                coarse[row * CoarseColumns + column] = Block(bgra, width, height, stride,
                    (2 * column + 1) * width / (2 * CoarseColumns),
                    (2 * row + 1) * height / (2 * CoarseRows));
            }
        }

        if (faceBox is { Width: > 0.02f, Height: > 0.02f } box)
        {
            double left = (double)box.X * width;
            double top = (double)box.Y * height;
            double w = (double)box.Width * width;
            double h = (double)box.Height * height;
            if (double.IsFinite(left + top + w + h))
            {
                for (int row = 0; row < FaceGrid; row++)
                {
                    for (int column = 0; column < FaceGrid; column++)
                    {
                        int x = (int)Math.Clamp(left + (column + 0.5) * w / FaceGrid, 0, width - 1);
                        int y = (int)Math.Clamp(top + (row + 0.5) * h / FaceGrid, 0, height - 1);
                        face[row * FaceGrid + column] = Block(bgra, width, height, stride, x, y);
                    }
                }
                hasFace = true;
            }
        }
        return true;
    }

    /// <summary>
    /// Mean green value (it stands in for brightness) of a small block around
    /// (cx, cy), so that single-pixel noise averages out.
    /// </summary>
    private static byte Block(ReadOnlySpan<byte> bgra, int width, int height, int stride, int cx, int cy)
    {
        int sum = 0;
        int count = 0;
        for (int y = cy - 3; y <= cy + 3; y += 2)
        {
            if (y < 0 || y >= height) continue;
            int row = y * stride + 1;
            for (int x = cx - 3; x <= cx + 3; x += 2)
            {
                if (x < 0 || x >= width) continue;
                sum += bgra[row + x * 4];
                count++;
            }
        }
        return count > 0 ? (byte)(sum / count) : (byte)0;
    }
}
