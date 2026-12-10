using Microsoft.ML.OnnxRuntime;

namespace LookLeap.Vision;

/// <summary>
/// The square patch of the frame the landmark network looks at: centre and side in
/// frame pixels, and the angle (radians, clockwise on screen) by which the patch is
/// turned so that the eyes lie level inside it.
/// </summary>
internal readonly record struct FacePatch(float CentreX, float CentreY, float Side, float Angle);

/// <summary>
/// Runs MediaPipe's FaceMesh V2 landmark network on a patch of the frame and
/// reports 478 three-dimensional landmarks in frame pixels plus a face-presence
/// score.
/// </summary>
internal sealed class FaceLandmarker : IDisposable
{
    internal const int InputSize = 256;
    internal const int PointCount = 478;

    /// <summary>The first 468 landmarks lie on the face; the last ten are the irises.</summary>
    internal const int FacePointCount = 468;

    private static readonly string[] InputNames = ["input_12"];
    private static readonly string[] OutputNames = ["Identity", "Identity_1"];

    private readonly InferenceSession _session;
    private readonly RunOptions _runOptions = new();
    private readonly float[] _input = new float[InputSize * InputSize * 3];
    private readonly float[] _rawPoints = new float[PointCount * 3];
    private readonly float[] _rawPresence = new float[1];
    private readonly float[] _points = new float[PointCount * 3];
    private readonly OrtValue[] _inputValues;
    private readonly OrtValue[] _outputValues;

    internal FaceLandmarker(byte[] model, SessionOptions options)
    {
        _session = new InferenceSession(model, options);
        _inputValues = [OrtValue.CreateTensorValueFromMemory(_input, [1, InputSize, InputSize, 3])];
        _outputValues =
        [
            OrtValue.CreateTensorValueFromMemory(_rawPoints, [1, 1, 1, PointCount * 3]),
            OrtValue.CreateTensorValueFromMemory(_rawPresence, [1, 1, 1, 1]),
        ];
    }

    /// <summary>
    /// Landmarks of the last run as x, y, z triples. x and y are frame pixels; z is
    /// depth on the same scale, smaller meaning nearer to the camera.
    /// </summary>
    internal ReadOnlySpan<float> Points => _points;

    /// <summary>What the network was shown on its last run: 256 x 256 pixels, red-green-blue, 0 to 1.</summary>
    internal ReadOnlySpan<float> LastInput => _input;

    /// <summary>The network's own landmark output of the last run, in pixels of its 256 x 256 input.</summary>
    internal ReadOnlySpan<float> LastRawPoints => _rawPoints;

    /// <summary>The network's presence output of the last run, before it is squashed to 0..1.</summary>
    internal float LastRawPresence => _rawPresence[0];

    /// <summary>
    /// Looks at one patch of the frame. Returns the presence score (0 to 1) and leaves
    /// the landmarks in <see cref="Points"/>.
    /// </summary>
    internal float Run(ReadOnlySpan<byte> bgra, int width, int height, int stride, in FacePatch patch)
    {
        Resample(bgra, width, height, stride, patch, _input);
        _session.Run(_runOptions, InputNames, _inputValues, OutputNames, _outputValues);

        // Back from the patch to the frame: undo the scaling, the turn and the shift.
        float cos = MathF.Cos(patch.Angle), sin = MathF.Sin(patch.Angle);
        float scale = patch.Side / InputSize;
        float half = InputSize / 2f;
        for (int i = 0; i < _rawPoints.Length; i += 3)
        {
            float u = (_rawPoints[i] - half) * scale;
            float v = (_rawPoints[i + 1] - half) * scale;
            _points[i] = patch.CentreX + cos * u - sin * v;
            _points[i + 1] = patch.CentreY + sin * u + cos * v;
            _points[i + 2] = _rawPoints[i + 2] * scale;
        }

        float presence = 1f / (1f + MathF.Exp(-_rawPresence[0]));
        return float.IsFinite(presence) ? presence : 0f;
    }

    /// <summary>
    /// Fills <paramref name="target"/> (256 x 256 pixels, red-green-blue, 0 to 1) with
    /// the turned square patch of the frame, bilinearly interpolated. Parts of the
    /// patch that lie outside the frame repeat the frame's edge. When the patch is
    /// much larger than 256 pixels, several samples are averaged for each output
    /// pixel so that fine detail does not turn into noise.
    /// </summary>
    internal static void Resample(ReadOnlySpan<byte> bgra, int width, int height, int stride, in FacePatch patch, Span<float> target)
    {
        float step = patch.Side / InputSize;
        float cos = MathF.Cos(patch.Angle), sin = MathF.Sin(patch.Angle);
        float alongX = cos * step, alongY = sin * step;     // one output pixel to the right
        float downX = -sin * step, downY = cos * step;      // one output pixel down
        float first = (0.5f - InputSize / 2f) * step;       // centre of output pixel 0, measured from the patch centre
        // The frame position of output pixel (0, 0), in pixel-index coordinates
        // (the centre of frame pixel 0 is at 0, hence the half pixel).
        float originX = patch.CentreX + cos * first - sin * first - 0.5f;
        float originY = patch.CentreY + sin * first + cos * first - 0.5f;
        float maxX = width - 1, maxY = height - 1;
        int samples = step <= 2f ? 1 : step <= 4f ? 2 : 3;
        const float toUnit = 1f / 255f;

        int o = 0;
        for (int j = 0; j < InputSize; j++)
        {
            float rowX = originX + j * downX, rowY = originY + j * downY;
            for (int i = 0; i < InputSize; i++)
            {
                float x = rowX + i * alongX, y = rowY + i * alongY;
                float red = 0, green = 0, blue = 0;
                if (samples == 1)
                {
                    Bilinear(bgra, stride, maxX, maxY, x, y, ref blue, ref green, ref red);
                    target[o] = red * toUnit;
                    target[o + 1] = green * toUnit;
                    target[o + 2] = blue * toUnit;
                }
                else
                {
                    for (int b = 0; b < samples; b++)
                    {
                        float fb = (b + 0.5f) / samples - 0.5f;
                        for (int a = 0; a < samples; a++)
                        {
                            float fa = (a + 0.5f) / samples - 0.5f;
                            Bilinear(bgra, stride, maxX, maxY,
                                x + fa * alongX + fb * downX, y + fa * alongY + fb * downY,
                                ref blue, ref green, ref red);
                        }
                    }
                    float scale = toUnit / (samples * samples);
                    target[o] = red * scale;
                    target[o + 1] = green * scale;
                    target[o + 2] = blue * scale;
                }
                o += 3;
            }
        }
    }

    /// <summary>Adds the bilinearly interpolated colour at (x, y) to the three sums.</summary>
    private static void Bilinear(ReadOnlySpan<byte> bgra, int stride, float maxX, float maxY, float x, float y,
        ref float blue, ref float green, ref float red)
    {
        x = Math.Clamp(x, 0f, maxX);
        y = Math.Clamp(y, 0f, maxY);
        int x0 = (int)x, y0 = (int)y;
        float fx = x - x0, fy = y - y0;
        int x1 = x0 < (int)maxX ? x0 + 1 : x0;
        int y1 = y0 < (int)maxY ? y0 + 1 : y0;
        int a = y0 * stride + x0 * 4, b = y0 * stride + x1 * 4;
        int c = y1 * stride + x0 * 4, d = y1 * stride + x1 * 4;
        blue += Blend(bgra[a], bgra[b], bgra[c], bgra[d], fx, fy);
        green += Blend(bgra[a + 1], bgra[b + 1], bgra[c + 1], bgra[d + 1], fx, fy);
        red += Blend(bgra[a + 2], bgra[b + 2], bgra[c + 2], bgra[d + 2], fx, fy);
    }

    /// <summary>Blends the four pixels around a point: along the upper and the lower row, then between the rows.</summary>
    private static float Blend(float upperLeft, float upperRight, float lowerLeft, float lowerRight, float fx, float fy)
    {
        float upper = upperLeft + (upperRight - upperLeft) * fx;
        float lower = lowerLeft + (lowerRight - lowerLeft) * fx;
        return upper + (lower - upper) * fy;
    }

    public void Dispose()
    {
        foreach (OrtValue value in _inputValues) value.Dispose();
        foreach (OrtValue value in _outputValues) value.Dispose();
        _runOptions.Dispose();
        _session.Dispose();
    }
}
