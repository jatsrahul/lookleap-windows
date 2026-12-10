using System.Runtime.InteropServices;
using Xunit;
using Xunit.Abstractions;

namespace LookLeap.Vision.Tests;

/// <summary>
/// Looks at what the landmark network is shown and what it answers. When the
/// environment variable LOOKLEAP_VISION_DUMP names a directory, both are also
/// written there as raw 32-bit floats, so that models-src/verify_landmarks_onnx.py
/// can feed the very same input to the original TensorFlow Lite model and compare.
/// </summary>
public sealed class CrossCheckTests(ITestOutputHelper output)
{
    [Fact]
    public void TheNetworkIsShownAWellFramedFace()
    {
        string? dump = Environment.GetEnvironmentVariable("LOOKLEAP_VISION_DUMP");
        if (!string.IsNullOrEmpty(dump)) Directory.CreateDirectory(dump);

        using var analyzer = new FaceAnalyzer();
        foreach (string name in Pictures.All)
        {
            analyzer.Reset();
            Assert.NotNull(analyzer.Analyze(Pictures.Load(name)));
            float[] input = analyzer.Landmarker.LastInput.ToArray();
            float[] points = analyzer.Landmarker.LastRawPoints.ToArray();
            float presence = analyzer.Landmarker.LastRawPresence;

            // Colours are scaled to 0..1 (give or take the last bit of a float), and the picture is not blank.
            Assert.Equal(256 * 256 * 3, input.Length);
            Assert.InRange(input.Min(), 0f, 0.5f);
            Assert.InRange(input.Max(), 0.5f, 1.000001f);
            Assert.True(input.Max() - input.Min() > 0.5f, "the patch has contrast");

            // The face fills the middle two thirds of the patch: that is the framing the
            // network was trained with (landmark bounds x 1.5).
            float minX = float.MaxValue, maxX = float.MinValue, minY = float.MaxValue, maxY = float.MinValue;
            for (int i = 0; i < 468 * 3; i += 3)
            {
                minX = Math.Min(minX, points[i]);
                maxX = Math.Max(maxX, points[i]);
                minY = Math.Min(minY, points[i + 1]);
                maxY = Math.Max(maxY, points[i + 1]);
            }
            float extent = Math.Max(maxX - minX, maxY - minY);
            output.WriteLine($"{name}: landmarks span x {minX:0.0}..{maxX:0.0}, y {minY:0.0}..{maxY:0.0} of the 256-pixel patch");
            Assert.InRange(extent, 256 / 1.5f * 0.9f, 256 / 1.5f * 1.1f);
            Assert.InRange((minX + maxX) / 2, 128 - 13, 128 + 13);
            Assert.InRange((minY + maxY) / 2, 128 - 13, 128 + 13);
            Assert.True(presence > 0, "the raw presence value is on the 'face' side");

            if (!string.IsNullOrEmpty(dump))
            {
                File.WriteAllBytes(Path.Combine(dump, name + ".input.f32"), MemoryMarshal.AsBytes(input.AsSpan()).ToArray());
                File.WriteAllBytes(Path.Combine(dump, name + ".points.f32"), MemoryMarshal.AsBytes(points.AsSpan()).ToArray());
                File.WriteAllBytes(Path.Combine(dump, name + ".presence.f32"), BitConverter.GetBytes(presence));
            }
        }
    }
}
