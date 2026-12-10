using Microsoft.ML.OnnxRuntime;

namespace LookLeap.Vision;

/// <summary>One face found by the detector, in pixels of the full frame.</summary>
internal struct DetectedFace
{
    public float X, Y, Width, Height, Score;

    // YuNet's five landmarks, in its order. "Right" and "left" are the person's own.
    public float RightEyeX, RightEyeY, LeftEyeX, LeftEyeY, NoseX, NoseY;
    public float RightMouthX, RightMouthY, LeftMouthX, LeftMouthY;

    public readonly float Area => Width * Height;
}

/// <summary>
/// Finds faces with YuNet (OpenCV Zoo, face_detection_yunet_2023mar) on a reduced
/// copy of the frame. Used to find the face in the first place and, now and then,
/// to check that the tracked face is still the right one.
/// </summary>
internal sealed class FaceDetector : IDisposable
{
    /// <summary>The longest side of the reduced copy the network sees.</summary>
    internal const int LongSide = 320;

    /// <summary>A candidate must score at least this much (faces score 0.85 and up, clutter below 0.3).</summary>
    internal const float ScoreThreshold = 0.7f;

    /// <summary>Two boxes that overlap by more than this (intersection over union) are the same face.</summary>
    internal const float OverlapThreshold = 0.3f;

    private const int MaxCandidates = 256;
    private static readonly int[] Strides = [8, 16, 32];
    private static readonly string[] InputNames = ["input"];
    private static readonly string[] OutputNames =
    [
        "cls_8", "cls_16", "cls_32", "obj_8", "obj_16", "obj_32",
        "bbox_8", "bbox_16", "bbox_32", "kps_8", "kps_16", "kps_32",
    ];

    private readonly InferenceSession _session;
    private readonly RunOptions _runOptions = new();

    // Everything below is sized for one frame size and rebuilt only when that changes.
    private int _frameWidth, _frameHeight;
    private int _contentWidth, _contentHeight, _netWidth, _netHeight;
    private float[] _input = [];
    private int[] _columnStart = [], _rowStart = [], _rowSums = [];
    private readonly float[][] _outputs = new float[OutputNames.Length][];
    private readonly OrtValue?[] _outputValues = new OrtValue?[OutputNames.Length];
    private readonly OrtValue?[] _inputValues = new OrtValue?[1];

    private readonly DetectedFace[] _candidates = new DetectedFace[MaxCandidates];
    private readonly DetectedFace[] _faces = new DetectedFace[MaxCandidates];
    private int _faceCount;

    internal FaceDetector(byte[] model, SessionOptions options)
    {
        _session = new InferenceSession(model, options);
    }

    /// <summary>The faces found by the last call to <see cref="Detect"/>, best score first.</summary>
    internal ReadOnlySpan<DetectedFace> Faces => _faces.AsSpan(0, _faceCount);

    /// <summary>Index into <see cref="Faces"/> of the face with the largest box, or -1.</summary>
    internal int LargestIndex
    {
        get
        {
            int best = -1;
            for (int i = 0; i < _faceCount; i++)
            {
                if (best < 0 || _faces[i].Area > _faces[best].Area) best = i;
            }
            return best;
        }
    }

    /// <summary>Runs the detector on a frame and returns the number of faces found.</summary>
    internal int Detect(ReadOnlySpan<byte> bgra, int width, int height, int stride)
    {
        Prepare(width, height);
        Reduce(bgra, stride);
        _session.Run(_runOptions, InputNames, _inputValues!, OutputNames, _outputValues!);
        int candidates = Decode();
        _faceCount = Suppress(candidates);
        return _faceCount;
    }

    /// <summary>Sizes the buffers for a frame size: the reduced copy, and the network's outputs.</summary>
    private void Prepare(int width, int height)
    {
        if (width == _frameWidth && height == _frameHeight) return;
        ReleaseValues();

        // Never enlarge: a frame that is already small goes in as it is.
        double scale = Math.Min(1.0, (double)LongSide / Math.Max(width, height));
        _contentWidth = Math.Clamp((int)Math.Round(width * scale), 1, width);
        _contentHeight = Math.Clamp((int)Math.Round(height * scale), 1, height);
        // YuNet halves its input five times, so both sides must be multiples of 32.
        // The copy keeps its proportions; the remainder at the right and bottom stays black.
        _netWidth = (_contentWidth + 31) / 32 * 32;
        _netHeight = (_contentHeight + 31) / 32 * 32;

        _input = new float[3 * _netWidth * _netHeight];
        _columnStart = new int[_contentWidth + 1];
        _rowStart = new int[_contentHeight + 1];
        _rowSums = new int[3 * _contentWidth];
        for (int x = 0; x <= _contentWidth; x++) _columnStart[x] = (int)((long)x * width / _contentWidth);
        for (int y = 0; y <= _contentHeight; y++) _rowStart[y] = (int)((long)y * height / _contentHeight);

        _inputValues[0] = OrtValue.CreateTensorValueFromMemory(_input, [1, 3, _netHeight, _netWidth]);
        for (int i = 0; i < OutputNames.Length; i++)
        {
            int cells = _netWidth / Strides[i % 3] * (_netHeight / Strides[i % 3]);
            int perCell = (i / 3) switch { 0 or 1 => 1, 2 => 4, _ => 10 };
            _outputs[i] = new float[cells * perCell];
            _outputValues[i] = OrtValue.CreateTensorValueFromMemory(_outputs[i], [1, cells, perCell]);
        }
        _frameWidth = width;
        _frameHeight = height;
    }

    /// <summary>
    /// Writes the reduced copy into the network's input: blue, green and red planes
    /// with values 0 to 255, which is what YuNet was trained on. Each reduced pixel
    /// is the average of the block of frame pixels it stands for.
    /// </summary>
    private void Reduce(ReadOnlySpan<byte> bgra, int stride)
    {
        int plane = _netWidth * _netHeight;
        Span<float> blue = _input.AsSpan(0, plane);
        Span<float> green = _input.AsSpan(plane, plane);
        Span<float> red = _input.AsSpan(2 * plane, plane);
        Span<int> sums = _rowSums;
        int rowBytes = _frameWidth * 4;

        for (int y = 0; y < _contentHeight; y++)
        {
            int top = _rowStart[y], bottom = _rowStart[y + 1];
            sums.Clear();
            for (int sourceY = top; sourceY < bottom; sourceY++)
            {
                ReadOnlySpan<byte> row = bgra.Slice(sourceY * stride, rowBytes);
                for (int x = 0; x < _contentWidth; x++)
                {
                    int b = 0, g = 0, r = 0;
                    int end = _columnStart[x + 1] * 4;
                    for (int o = _columnStart[x] * 4; o < end; o += 4)
                    {
                        b += row[o];
                        g += row[o + 1];
                        r += row[o + 2];
                    }
                    sums[3 * x] += b;
                    sums[3 * x + 1] += g;
                    sums[3 * x + 2] += r;
                }
            }
            int target = y * _netWidth;
            int rows = bottom - top;
            for (int x = 0; x < _contentWidth; x++)
            {
                float scale = 1f / (rows * (_columnStart[x + 1] - _columnStart[x]));
                blue[target + x] = sums[3 * x] * scale;
                green[target + x] = sums[3 * x + 1] * scale;
                red[target + x] = sums[3 * x + 2] * scale;
            }
        }
    }

    /// <summary>
    /// Turns the network's twelve outputs into boxes in frame pixels. For each of the
    /// three grids (cells of 8, 16 and 32 pixels) every cell proposes one face:
    /// score = sqrt(class score x objectness), centre = (cell + offset) x cell size,
    /// size = exp(value) x cell size, and five landmarks = (cell + offset) x cell size.
    /// </summary>
    private int Decode()
    {
        float toFrameX = (float)_frameWidth / _contentWidth;
        float toFrameY = (float)_frameHeight / _contentHeight;
        int count = 0;

        for (int level = 0; level < Strides.Length; level++)
        {
            int cell = Strides[level];
            int columns = _netWidth / cell, rows = _netHeight / cell;
            ReadOnlySpan<float> classScore = _outputs[level];
            ReadOnlySpan<float> objectness = _outputs[3 + level];
            ReadOnlySpan<float> box = _outputs[6 + level];
            ReadOnlySpan<float> points = _outputs[9 + level];

            for (int i = 0; i < rows * columns; i++)
            {
                float product = Math.Clamp(classScore[i], 0f, 1f) * Math.Clamp(objectness[i], 0f, 1f);
                if (!(product >= ScoreThreshold * ScoreThreshold)) continue;
                float score = MathF.Sqrt(product);
                int row = i / columns, column = i % columns;

                float centreX = (column + box[4 * i]) * cell;
                float centreY = (row + box[4 * i + 1]) * cell;
                float width = MathF.Exp(box[4 * i + 2]) * cell;
                float height = MathF.Exp(box[4 * i + 3]) * cell;
                if (!float.IsFinite(centreX + centreY + width + height) || width <= 0 || height <= 0) continue;

                ReadOnlySpan<float> p = points.Slice(10 * i, 10);
                var face = new DetectedFace
                {
                    Score = score,
                    X = (centreX - width / 2) * toFrameX,
                    Y = (centreY - height / 2) * toFrameY,
                    Width = width * toFrameX,
                    Height = height * toFrameY,
                    RightEyeX = (column + p[0]) * cell * toFrameX,
                    RightEyeY = (row + p[1]) * cell * toFrameY,
                    LeftEyeX = (column + p[2]) * cell * toFrameX,
                    LeftEyeY = (row + p[3]) * cell * toFrameY,
                    NoseX = (column + p[4]) * cell * toFrameX,
                    NoseY = (row + p[5]) * cell * toFrameY,
                    RightMouthX = (column + p[6]) * cell * toFrameX,
                    RightMouthY = (row + p[7]) * cell * toFrameY,
                    LeftMouthX = (column + p[8]) * cell * toFrameX,
                    LeftMouthY = (row + p[9]) * cell * toFrameY,
                };

                // Keep the candidates sorted, best score first. If there are more than
                // fit (never seen in practice) the weakest fall off the end.
                int slot = Math.Min(count, MaxCandidates - 1);
                if (count == MaxCandidates && _candidates[slot].Score >= score) continue;
                while (slot > 0 && _candidates[slot - 1].Score < score)
                {
                    _candidates[slot] = _candidates[slot - 1];
                    slot--;
                }
                _candidates[slot] = face;
                if (count < MaxCandidates) count++;
            }
        }
        return count;
    }

    /// <summary>Non-maximum suppression: of boxes that overlap, only the best-scoring one stays.</summary>
    private int Suppress(int candidates)
    {
        int kept = 0;
        for (int i = 0; i < candidates; i++)
        {
            ref readonly DetectedFace candidate = ref _candidates[i];
            bool duplicate = false;
            for (int k = 0; k < kept && !duplicate; k++)
            {
                duplicate = Overlap(candidate.X, candidate.Y, candidate.Width, candidate.Height,
                    _faces[k].X, _faces[k].Y, _faces[k].Width, _faces[k].Height) > OverlapThreshold;
            }
            if (!duplicate) _faces[kept++] = candidate;
        }
        return kept;
    }

    /// <summary>Intersection over union of two boxes given as left, top, width, height.</summary>
    internal static float Overlap(float ax, float ay, float aw, float ah, float bx, float by, float bw, float bh)
    {
        float w = Math.Min(ax + aw, bx + bw) - Math.Max(ax, bx);
        float h = Math.Min(ay + ah, by + bh) - Math.Max(ay, by);
        if (w <= 0 || h <= 0) return 0;
        float shared = w * h;
        float union = aw * ah + bw * bh - shared;
        return union > 0 ? shared / union : 0;
    }

    private void ReleaseValues()
    {
        _inputValues[0]?.Dispose();
        _inputValues[0] = null;
        for (int i = 0; i < _outputValues.Length; i++)
        {
            _outputValues[i]?.Dispose();
            _outputValues[i] = null;
        }
        _frameWidth = _frameHeight = 0;
    }

    public void Dispose()
    {
        ReleaseValues();
        _runOptions.Dispose();
        _session.Dispose();
    }
}
