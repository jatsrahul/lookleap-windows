using System.Reflection;
using System.Security.Cryptography;

namespace LookLeap.Vision;

/// <summary>
/// The two neural networks, carried inside this assembly as embedded resources.
/// Nothing is read from disk and nothing is downloaded: the bytes are taken from
/// the assembly, checked against the SHA-256 values below, and only then used.
/// See models-src/README.md for where the files came from.
/// </summary>
internal static class ModelStore
{
    /// <summary>YuNet face detector (OpenCV Zoo, MIT), input size made symbolic.</summary>
    internal const string DetectorSha256 = "21642bd2e3f563a5ff4245f72ff8411c590e764ed8a301b9a9f8111ef551348d";

    /// <summary>MediaPipe FaceMesh V2 landmark network (Apache-2.0) converted to ONNX, all parts joined.</summary>
    internal const string LandmarksSha256 = "6ae18e373f00d3950f4bac6dfc530a3e7e04905921ce00b9f833e8542be5cbb8";

    internal const string DetectorResource = "LookLeap.Vision.Models.face_detection_yunet_2023mar_dynamic.onnx";
    internal const string LandmarksResourcePrefix = "LookLeap.Vision.Models.face_landmarks.onnx.part";

    /// <summary>The largest size one stored part of the landmark network may have.</summary>
    internal const int MaxPartBytes = 600_000;

    internal static byte[] ReadDetector()
    {
        return ReadResource(DetectorResource)
            ?? throw new InvalidDataException("The face detector model is missing from the LookLeap.Vision assembly.");
    }

    /// <summary>Joins part00, part01, ... of the landmark network in order.</summary>
    internal static byte[] ReadLandmarks()
    {
        var parts = new List<byte[]>();
        long total = 0;
        for (int index = 0; ; index++)
        {
            byte[]? part = ReadResource(LandmarksResourcePrefix + index.ToString("00"));
            if (part is null) break;
            parts.Add(part);
            total += part.Length;
        }
        if (parts.Count == 0)
        {
            throw new InvalidDataException("The face landmark model is missing from the LookLeap.Vision assembly.");
        }
        byte[] joined = new byte[total];
        int offset = 0;
        foreach (byte[] part in parts)
        {
            part.CopyTo(joined, offset);
            offset += part.Length;
        }
        return joined;
    }

    /// <summary>Sizes of the stored parts of the landmark network, in order.</summary>
    internal static IReadOnlyList<int> LandmarkPartSizes()
    {
        var sizes = new List<int>();
        for (int index = 0; ; index++)
        {
            using Stream? stream = Open(LandmarksResourcePrefix + index.ToString("00"));
            if (stream is null) break;
            sizes.Add(checked((int)stream.Length));
        }
        return sizes;
    }

    /// <summary>Throws unless <paramref name="model"/> has exactly the expected SHA-256.</summary>
    internal static void Verify(ReadOnlySpan<byte> model, string expectedSha256, string name)
    {
        Span<byte> hash = stackalloc byte[SHA256.HashSizeInBytes];
        SHA256.HashData(model, hash);
        string actual = Convert.ToHexString(hash);
        if (!string.Equals(actual, expectedSha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException(
                $"The {name} model failed its integrity check (SHA-256 {actual.ToLowerInvariant()}, expected {expectedSha256}). " +
                "LookLeap will not run a model it cannot vouch for.");
        }
    }

    private static byte[]? ReadResource(string name)
    {
        using Stream? stream = Open(name);
        if (stream is null) return null;
        byte[] bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }

    private static Stream? Open(string name)
    {
        return typeof(ModelStore).GetTypeInfo().Assembly.GetManifestResourceStream(name);
    }
}
