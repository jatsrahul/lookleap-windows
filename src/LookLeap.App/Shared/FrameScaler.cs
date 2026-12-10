namespace LookLeap.App;

/// <summary>
/// Makes a large camera picture small before it is analysed. A face at arm's
/// length is found just as well in a picture 640 pixels wide as in a 4K one,
/// at a fraction of the cost, and in shared mode the camera's own picture
/// size cannot be chosen (the app that opened it first decides).
/// </summary>
internal static class FrameScaler
{
    /// <summary>Frames wider than this are scaled down to this width.</summary>
    public const int MaxWidth = 640;

    /// <summary>The size a frame is analysed at: unchanged up to 640 wide, otherwise 640 wide with the same shape.</summary>
    public static (int Width, int Height) TargetSize(int width, int height)
    {
        if (width <= MaxWidth || width <= 0 || height <= 0) return (width, height);
        var scaledHeight = (int)Math.Round((double)height * MaxWidth / width);
        return (MaxWidth, Math.Max(scaledHeight, 1));
    }

    /// <summary>
    /// Writes a smaller copy of a BGRA frame into <paramref name="target"/>
    /// (4 bytes per pixel, rows of exactly targetWidth x 4 bytes). Every
    /// target pixel is the average of a small grid of source pixels spread
    /// over the area it stands for, which keeps edges from flickering between
    /// frames the way picking single pixels would.
    /// </summary>
    public static void Scale(
        ReadOnlySpan<byte> source, int width, int height, int stride,
        Span<byte> target, int targetWidth, int targetHeight)
    {
        if (targetWidth <= 0 || targetHeight <= 0) return;
        // At most 3 x 3 samples per pixel: enough to smooth, cheap enough for every frame.
        var samples = Math.Clamp((int)Math.Round((double)width / targetWidth), 1, 3);
        var count = samples * samples;
        Span<int> columns = stackalloc int[3];

        for (var y = 0; y < targetHeight; y++)
        {
            var targetRow = y * targetWidth * 4;
            for (var x = 0; x < targetWidth; x++)
            {
                for (var i = 0; i < samples; i++)
                {
                    var sx = (int)(((long)(x * samples + i) * 2 + 1) * width / ((long)targetWidth * samples * 2));
                    columns[i] = Math.Min(sx, width - 1) * 4;
                }
                int blue = 0, green = 0, red = 0;
                for (var j = 0; j < samples; j++)
                {
                    var sy = (int)(((long)(y * samples + j) * 2 + 1) * height / ((long)targetHeight * samples * 2));
                    var sourceRow = Math.Min(sy, height - 1) * stride;
                    for (var i = 0; i < samples; i++)
                    {
                        var at = sourceRow + columns[i];
                        blue += source[at];
                        green += source[at + 1];
                        red += source[at + 2];
                    }
                }
                var into = targetRow + x * 4;
                target[into] = (byte)(blue / count);
                target[into + 1] = (byte)(green / count);
                target[into + 2] = (byte)(red / count);
                target[into + 3] = 255;
            }
        }
    }
}
