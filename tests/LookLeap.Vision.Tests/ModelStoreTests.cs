using System.Security.Cryptography;
using Xunit;

namespace LookLeap.Vision.Tests;

public sealed class ModelStoreTests
{
    [Fact]
    public void TheEmbeddedModelsHaveTheExpectedChecksums()
    {
        byte[] detector = ModelStore.ReadDetector();
        byte[] landmarks = ModelStore.ReadLandmarks();
        Assert.Equal(ModelStore.DetectorSha256, Convert.ToHexString(SHA256.HashData(detector)).ToLowerInvariant());
        Assert.Equal(ModelStore.LandmarksSha256, Convert.ToHexString(SHA256.HashData(landmarks)).ToLowerInvariant());
        ModelStore.Verify(detector, ModelStore.DetectorSha256, "face detector");
        ModelStore.Verify(landmarks, ModelStore.LandmarksSha256, "face landmark");
    }

    [Fact]
    public void TheLandmarkModelIsStoredInPartsOfAtMost600Kilobytes()
    {
        IReadOnlyList<int> sizes = ModelStore.LandmarkPartSizes();
        Assert.True(sizes.Count >= 2, "the landmark model is larger than one part");
        Assert.All(sizes, size => Assert.InRange(size, 1, ModelStore.MaxPartBytes));
        Assert.Equal(600_000, ModelStore.MaxPartBytes);
        Assert.Equal(sizes.Sum(), ModelStore.ReadLandmarks().Length);
        Assert.True(ModelStore.ReadDetector().Length < 700_000);
    }

    [Fact]
    public void ACorruptedByteIsRejected()
    {
        byte[] detector = ModelStore.ReadDetector();
        byte[] landmarks = ModelStore.ReadLandmarks();

        byte[] damaged = (byte[])landmarks.Clone();
        damaged[damaged.Length / 2] ^= 0x01;
        Assert.Throws<InvalidDataException>(() => ModelStore.Verify(damaged, ModelStore.LandmarksSha256, "face landmark"));
        // The analyzer itself refuses to start with it ...
        var refused = Assert.Throws<InvalidDataException>(() => new FaceAnalyzer(detector, damaged));
        Assert.Contains("integrity", refused.Message);

        byte[] damagedDetector = (byte[])detector.Clone();
        damagedDetector[^1] ^= 0x80;
        Assert.Throws<InvalidDataException>(() => new FaceAnalyzer(damagedDetector, landmarks));

        // ... as it does with a model that lost its tail or with the two swapped.
        Assert.Throws<InvalidDataException>(() => new FaceAnalyzer(detector, landmarks[..^1]));
        Assert.Throws<InvalidDataException>(() => new FaceAnalyzer(landmarks, detector));

        // The untouched bytes are accepted.
        using var analyzer = new FaceAnalyzer(detector, landmarks);
        Assert.NotNull(analyzer.Analyze(Pictures.Load(Pictures.Centre)));
    }

    [Fact]
    public void NoModelFileLiesNextToTheLibrary()
    {
        // The networks travel inside LookLeap.Vision.dll; nothing is read from disk at run time.
        // (Matched by hand: on Windows a "*.onnx*" pattern would also catch Microsoft.ML.OnnxRuntime.dll.)
        string[] loose = Directory
            .GetFiles(AppContext.BaseDirectory, "*", SearchOption.AllDirectories)
            .Where(path =>
            {
                string name = Path.GetFileName(path);
                return name.EndsWith(".onnx", StringComparison.OrdinalIgnoreCase)
                    || name.Contains(".onnx.part", StringComparison.OrdinalIgnoreCase)
                    || name.EndsWith(".tflite", StringComparison.OrdinalIgnoreCase)
                    || name.EndsWith(".task", StringComparison.OrdinalIgnoreCase);
            })
            .ToArray();
        Assert.Empty(loose);
    }
}

public sealed class InferenceRuntimeTests
{
    // Marks of the telemetry client that official ONNX Runtime binaries carry from
    // version 1.29.0 on: its upload address, and the switch that turns it off.
    private static readonly string[] UploaderMarks = ["events.data.microsoft.com", "OneCollector", "ORT_DISABLE_TELEMETRY"];

    /// <summary>
    /// LookLeap promises that nothing leaves the process. ONNX Runtime 1.29.0 and
    /// later would break that promise behind our back (see models-src/README.md),
    /// so the package is pinned, and this test fails if a native runtime that can
    /// upload telemetry ever lands next to the library, on any platform.
    /// </summary>
    [Fact]
    public void TheInferenceRuntimeCannotUploadTelemetry()
    {
        string[] binaries = Directory
            .GetFiles(AppContext.BaseDirectory, "*", SearchOption.AllDirectories)
            .Where(path => Path.GetFileName(path).Contains("onnxruntime", StringComparison.OrdinalIgnoreCase))
            .Where(path => Path.GetExtension(path).ToLowerInvariant() is ".dll" or ".so" or ".dylib")
            // The managed wrapper is not the native runtime.
            .Where(path => !Path.GetFileName(path).StartsWith("Microsoft.ML.", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        Assert.NotEmpty(binaries);

        foreach (string path in binaries)
        {
            byte[] bytes = File.ReadAllBytes(path);
            foreach (string mark in UploaderMarks)
            {
                Assert.True(bytes.AsSpan().IndexOf(System.Text.Encoding.ASCII.GetBytes(mark)) < 0, $"{path} contains \"{mark}\"");
                Assert.True(bytes.AsSpan().IndexOf(System.Text.Encoding.Unicode.GetBytes(mark)) < 0, $"{path} contains \"{mark}\" (wide)");
            }
        }
    }
}
