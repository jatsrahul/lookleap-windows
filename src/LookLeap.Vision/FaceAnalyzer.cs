using System.Diagnostics;
using Microsoft.ML.OnnxRuntime;

namespace LookLeap.Vision;

/// <summary>
/// Turns one camera frame into the six measurements the engine works with, using
/// two small neural networks that run on the processor inside this process.
/// Nothing is stored and nothing leaves the process: a frame is analysed and
/// dropped. Not thread-safe: use one instance from one thread at a time.
/// </summary>
public sealed class FaceAnalyzer : IDisposable
{
    /// <summary>The detector runs when no face is tracked, and at least on every this-many-th frame.</summary>
    internal const int DetectionInterval = 30;

    /// <summary>Below this presence score the landmark network is not looking at a face.</summary>
    internal const float MinPresence = 0.5f;

    // A tracked patch is looked at a second time, re-centred, when the face turned
    // out to sit this far from where the patch expected it (fractions of the patch
    // side, a size ratio, radians). Small steps cost nothing extra.
    private const float RefineShift = 0.08f;
    private const float RefineGrowth = 1.12f;
    private const float RefineTurn = 0.2f;

    private readonly SessionOptions _options;
    private readonly FaceDetector _detector;
    private readonly FaceLandmarker _landmarker;
    private readonly double[] _features = new double[6];

    private bool _tracking;
    private FacePatch _patch;
    private float _left, _top, _right, _bottom;   // upright box around the tracked face, frame pixels
    private float _presence;
    private int _framesSinceDetection;
    private int _faceCount;
    private int _frameWidth, _frameHeight;
    private bool _disposed;

    /// <summary>Loads the two networks carried inside this assembly and verifies their checksums.</summary>
    /// <exception cref="InvalidDataException">A model is missing or does not have the expected SHA-256.</exception>
    public FaceAnalyzer()
        : this(ModelStore.ReadDetector(), ModelStore.ReadLandmarks())
    {
    }

    /// <summary>Test hook: the same as the public constructor, with the model bytes supplied by the caller.</summary>
    internal FaceAnalyzer(byte[] detectorModel, byte[] landmarkModel)
    {
        ModelStore.Verify(detectorModel, ModelStore.DetectorSha256, "face detector");
        ModelStore.Verify(landmarkModel, ModelStore.LandmarksSha256, "face landmark");

        // The official Windows build of ONNX Runtime reports usage events to the
        // operating system's telemetry channel unless told not to. Nothing about a
        // LookLeap session is anybody else's business, so tell it not to, before any
        // session exists.
        // Newer releases of the runtime also carry an uploader that this variable
        // switches off, provided it is set before the runtime starts. The release
        // pinned here has no uploader (a test checks that), so this line is a second
        // lock on the same door, in case the pin is ever moved.
        Environment.SetEnvironmentVariable("ORT_DISABLE_TELEMETRY", "1");
        OrtEnv.Instance().DisableTelemetryEvents();

        // One thread, on the caller's own: this runs many times a second in a tray
        // app, and a pool of spinning worker threads would cost more than it saves.
        _options = new SessionOptions
        {
            IntraOpNumThreads = 1,
            InterOpNumThreads = 1,
            ExecutionMode = ExecutionMode.ORT_SEQUENTIAL,
            GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
        };
        try
        {
            _detector = new FaceDetector(detectorModel, _options);
            _landmarker = new FaceLandmarker(landmarkModel, _options);
        }
        catch
        {
            _detector?.Dispose();
            _options.Dispose();
            throw;
        }
    }

    /// <summary>How long the last call to <see cref="Analyze"/> took, in milliseconds.</summary>
    public double LastAnalysisMilliseconds { get; private set; }

    /// <summary>How often the detector has run so far (for tests).</summary>
    internal int DetectionPasses { get; private set; }

    /// <summary>How often the landmark network has run so far (for tests).</summary>
    internal int LandmarkPasses { get; private set; }

    /// <summary>Whether a face is being followed from frame to frame (for tests).</summary>
    internal bool IsTracking => _tracking;

    /// <summary>The landmark network with its last input and output (for tests).</summary>
    internal FaceLandmarker Landmarker => _landmarker;

    /// <summary>
    /// Analyses one frame. Returns null when no face is found.
    /// </summary>
    /// <param name="bgra">The pixels: 4 bytes per pixel (blue, green, red, alpha), rows from top to bottom.</param>
    /// <param name="width">Width of the frame in pixels.</param>
    /// <param name="height">Height of the frame in pixels.</param>
    /// <param name="stride">Bytes from the start of one row to the start of the next (at least 4 x width).</param>
    /// <exception cref="ArgumentException">The sizes do not describe the buffer.</exception>
    public FaceMeasurement? Analyze(ReadOnlySpan<byte> bgra, int width, int height, int stride)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (width <= 0 || height <= 0) throw new ArgumentException("The frame must have a positive width and height.");
        if (stride < (long)width * 4) throw new ArgumentException("The stride must be at least four bytes per pixel of width.", nameof(stride));
        if (bgra.Length < (long)stride * (height - 1) + (long)width * 4)
        {
            throw new ArgumentException("The pixel buffer is too small for the given width, height and stride.", nameof(bgra));
        }

        long started = Stopwatch.GetTimestamp();
        try
        {
            return AnalyzeFrame(bgra, width, height, stride);
        }
        finally
        {
            LastAnalysisMilliseconds = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        }
    }

    /// <summary>
    /// Forgets the tracked face, so that the next frame starts with the detector.
    /// Call it when the camera changes or after a long gap between frames.
    /// </summary>
    public void Reset()
    {
        _tracking = false;
        _framesSinceDetection = 0;
        _faceCount = 0;
    }

    private FaceMeasurement? AnalyzeFrame(ReadOnlySpan<byte> bgra, int width, int height, int stride)
    {
        if (width != _frameWidth || height != _frameHeight)
        {
            // A different picture size means a different camera or mode: start afresh.
            _tracking = false;
            _frameWidth = width;
            _frameHeight = height;
        }

        bool detected = false;
        if (_tracking && _framesSinceDetection >= DetectionInterval - 1)
        {
            // The regular check: is there still a face, and is the tracked one the right one?
            detected = true;
            if (Detect(bgra, width, height, stride) == 0)
            {
                _tracking = false;
                return null;
            }
            if (!TrackedFaceIsStillTheOne()) _tracking = false;
        }

        if (_tracking)
        {
            if (Follow(bgra, width, height, stride, _patch, alwaysRefine: false))
            {
                if (!detected) _framesSinceDetection++;
                return Measure(width, height);
            }
            _tracking = false;   // lost it: fall through and look for it again in this same frame
        }

        if (!detected && Detect(bgra, width, height, stride) == 0) return null;

        // The person at the desk is the largest face in view.
        FacePatch found = FaceGeometry.PatchFromDetection(_detector.Faces[_detector.LargestIndex]);
        if (!Follow(bgra, width, height, stride, found, alwaysRefine: true)) return null;
        _tracking = true;
        return Measure(width, height);
    }

    private int Detect(ReadOnlySpan<byte> bgra, int width, int height, int stride)
    {
        _faceCount = _detector.Detect(bgra, width, height, stride);
        _framesSinceDetection = 0;
        DetectionPasses++;
        return _faceCount;
    }

    /// <summary>
    /// After a detector pass: true when the tracked face is one the detector also
    /// found, and it is (nearly) the largest. "Nearly" keeps two faces of similar
    /// size from taking turns.
    /// </summary>
    private bool TrackedFaceIsStillTheOne()
    {
        ReadOnlySpan<DetectedFace> faces = _detector.Faces;
        float largest = faces[_detector.LargestIndex].Area;
        foreach (ref readonly DetectedFace face in faces)
        {
            float overlap = FaceDetector.Overlap(face.X, face.Y, face.Width, face.Height, _left, _top, _right - _left, _bottom - _top);
            if (overlap >= 0.3f && face.Area >= 0.6f * largest) return true;
        }
        return false;
    }

    /// <summary>
    /// Runs the landmark network on a patch. When the face sits well away from where
    /// the patch expected it (always the case for a patch that came from the
    /// detector, whose boxes are looser than the landmarks'), the patch is re-centred
    /// on the landmarks and looked at once more, so that the answer does not depend
    /// on how the face was found. On success the landmarks, the presence score and
    /// the patch for the next frame are in place.
    /// </summary>
    private bool Follow(ReadOnlySpan<byte> bgra, int width, int height, int stride, FacePatch patch, bool alwaysRefine)
    {
        if (!Look(bgra, width, height, stride, patch, out FacePatch next)) return false;
        if (alwaysRefine || MovedFar(patch, next))
        {
            if (!Look(bgra, width, height, stride, next, out next)) return false;
        }
        _patch = next;
        return true;
    }

    private bool Look(ReadOnlySpan<byte> bgra, int width, int height, int stride, FacePatch patch, out FacePatch next)
    {
        next = default;
        if (!Usable(patch, width, height)) return false;
        _presence = _landmarker.Run(bgra, width, height, stride, patch);
        LandmarkPasses++;
        if (!(_presence >= MinPresence)) return false;
        next = FaceGeometry.PatchFromLandmarks(_landmarker.Points, out _left, out _top, out _right, out _bottom);
        return Usable(next, width, height);
    }

    /// <summary>A patch is usable when it is finite, not tiny, not absurdly large, and centred inside the frame.</summary>
    private static bool Usable(in FacePatch patch, int width, int height)
    {
        return float.IsFinite(patch.CentreX) && float.IsFinite(patch.CentreY) && float.IsFinite(patch.Angle)
            && patch.Side >= 16f && patch.Side <= 4f * Math.Max(width, height)
            && patch.CentreX >= 0 && patch.CentreX <= width && patch.CentreY >= 0 && patch.CentreY <= height;
    }

    private static bool MovedFar(in FacePatch used, in FacePatch found)
    {
        float dx = found.CentreX - used.CentreX, dy = found.CentreY - used.CentreY;
        float limit = RefineShift * used.Side;
        if (dx * dx + dy * dy > limit * limit) return true;
        float growth = found.Side / used.Side;
        if (growth > RefineGrowth || growth < 1f / RefineGrowth) return true;
        float turn = MathF.Abs(MathF.IEEERemainder(found.Angle - used.Angle, 2 * MathF.PI));
        return turn > RefineTurn;
    }

    private FaceMeasurement? Measure(int width, int height)
    {
        if (!FaceGeometry.Measure(_landmarker.Points, _features))
        {
            _tracking = false;
            return null;
        }
        float left = Math.Clamp(_left, 0f, width), right = Math.Clamp(_right, 0f, width);
        float top = Math.Clamp(_top, 0f, height), bottom = Math.Clamp(_bottom, 0f, height);
        return new FaceMeasurement(
            (double[])_features.Clone(),
            _presence,
            _faceCount,
            left / width,
            top / height,
            (right - left) / width,
            (bottom - top) / height)
        {
            EyeOpenness = FaceGeometry.EyeOpenness(_landmarker.Points),
        };
    }

    /// <summary>Releases the two networks.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _landmarker.Dispose();
        _detector.Dispose();
        _options.Dispose();
    }
}
