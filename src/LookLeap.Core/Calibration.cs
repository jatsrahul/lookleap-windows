namespace LookLeap.Core;

/// <summary>One dot the user is asked to look at during calibration.</summary>
/// <param name="U">Normalised position on that screen: (0, 0) top-left, (1, 1) bottom-right.</param>
public sealed record CalibrationPoint(string ScreenID, double U, double V);

public static partial class CalibrationPlan
{
    /// <summary>
    /// Centre first (the easiest dot to find), then the four corners, inset so
    /// the dot is fully visible and so the midpoint between the nearest dots of
    /// two neighbouring screens falls on the bezel between them.
    /// </summary>
    public static readonly IReadOnlyList<(double U, double V)> StandardOffsets =
    [
        (0.5, 0.5), (0.15, 0.2), (0.85, 0.2), (0.85, 0.8), (0.15, 0.8),
    ];

    /// <summary>The dots for a layout. <paramref name="quick"/> uses one dot per screen.</summary>
    public static IReadOnlyList<CalibrationPoint> PointsFor(ScreenLayout layout, bool quick = false)
    {
        var offsets = quick ? StandardOffsets.Take(1).ToArray() : StandardOffsets.ToArray();
        // Left-to-right, then top-to-bottom, so the dots walk across the desk.
        var ordered = layout.Screens.OrderBy(s => s.Frame.X).ThenBy(s => s.Frame.Y);
        var points = new List<CalibrationPoint>();
        foreach (var screen in ordered)
        {
            foreach (var (u, v) in offsets) points.Add(new CalibrationPoint(screen.Id, u, v));
        }
        return points;
    }
}

/// <summary>What the camera measured while the user looked at one calibration dot.</summary>
public sealed class TargetStats : IEquatable<TargetStats>
{
    public TargetStats(
        string screenID, double u, double v, IReadOnlyList<double> mean, IReadOnlyList<double> variance,
        int count, bool learned = false)
    {
        ScreenID = screenID;
        U = u;
        V = v;
        Mean = mean.ToArray();
        Variance = variance.ToArray();
        Count = count;
        Learned = learned;
    }

    public string ScreenID { get; }
    public double U { get; }
    public double V { get; }
    public IReadOnlyList<double> Mean { get; }
    public IReadOnlyList<double> Variance { get; }
    public int Count { get; }

    /// <summary>
    /// False for a dot the user was shown during calibration. True for a dot
    /// the engine added later, when the user carried the cursor to a display
    /// by hand and went on working there (see <see cref="LookLeapEngine"/>).
    /// </summary>
    public bool Learned { get; }

    /// <summary>
    /// Mean and variance of <paramref name="samples"/>, ignoring samples that sit
    /// far from the median (a blink, a glance away, one bad detection).
    /// </summary>
    public static TargetStats? Summarise(CalibrationPoint point, IReadOnlyList<IReadOnlyList<double>> samples)
    {
        if (samples.Count == 0) return null;
        var n = samples[0].Count;
        var kept = samples;
        if (samples.Count >= 8)
        {
            var medians = new double[n];
            var spreads = new double[n];
            for (var i = 0; i < n; i++)
            {
                var column = samples.Select(s => s[i]).ToArray();
                var m = Numbers.Median(column);
                medians[i] = m;
                // 1.4826 x MAD estimates the standard deviation of a normal sample.
                spreads[i] = 1.4826 * Numbers.Median(column.Select(x => Math.Abs(x - m)).ToArray());
            }
            var filtered = samples.Where(s =>
            {
                for (var i = 0; i < n; i++)
                {
                    if (Math.Abs(s[i] - medians[i]) > 4 * spreads[i] + 1e-9) return false;
                }
                return true;
            }).ToArray();
            // Never let the trimming throw away most of the evidence.
            if (filtered.Length >= Math.Max(4, samples.Count / 2)) kept = filtered;
        }
        var mean = new double[n];
        foreach (var s in kept)
        {
            for (var i = 0; i < n; i++) mean[i] += s[i];
        }
        for (var i = 0; i < n; i++) mean[i] /= kept.Count;
        var variance = new double[n];
        if (kept.Count > 1)
        {
            foreach (var s in kept)
            {
                for (var i = 0; i < n; i++) variance[i] += (s[i] - mean[i]) * (s[i] - mean[i]);
            }
            for (var i = 0; i < n; i++) variance[i] /= kept.Count - 1;
        }
        return new TargetStats(point.ScreenID, point.U, point.V, mean, variance, kept.Count);
    }

    public bool Equals(TargetStats? other) =>
        other is not null && ScreenID == other.ScreenID && U == other.U && V == other.V
        && Numbers.SameValues(Mean, other.Mean) && Numbers.SameValues(Variance, other.Variance)
        && Count == other.Count && Learned == other.Learned;

    public override bool Equals(object? obj) => Equals(obj as TargetStats);
    public override int GetHashCode() => HashCode.Combine(ScreenID, U, V, Numbers.Hash(Mean), Count, Learned);
}

/// <summary>Gathers camera samples dot by dot while the calibration screen is shown.</summary>
public sealed class CalibrationRecorder
{
    private readonly List<List<double[]>> samples;

    /// <summary>Fewer usable frames than this for a dot means the dot has to be repeated.</summary>
    public const int MinimumSamplesPerPoint = 6;

    public CalibrationRecorder(IEnumerable<CalibrationPoint> points)
    {
        Points = points.ToArray();
        samples = Points.Select(_ => new List<double[]>()).ToList();
    }

    public IReadOnlyList<CalibrationPoint> Points { get; }

    /// <summary>For every dot, the frames recorded for it; every frame is one value per feature.</summary>
    public IReadOnlyList<IReadOnlyList<IReadOnlyList<double>>> Samples => samples;

    public void Add(FaceSample sample, int toPoint)
    {
        if (toPoint < 0 || toPoint >= Points.Count || !sample.IsFinite) return;
        samples[toPoint].Add(sample.Features.ToArray());
    }

    public void Clear(int point)
    {
        if (point < 0 || point >= Points.Count) return;
        samples[point].Clear();
    }

    public int CountForPoint(int index) => index >= 0 && index < Points.Count ? samples[index].Count : 0;

    public bool HasEnoughForPoint(int index) => CountForPoint(index) >= MinimumSamplesPerPoint;

    /// <summary>True once every dot has enough samples.</summary>
    public bool IsComplete
    {
        get
        {
            for (var i = 0; i < Points.Count; i++)
            {
                if (!HasEnoughForPoint(i)) return false;
            }
            return true;
        }
    }
}

public enum CalibrationGrade
{
    Excellent,
    Good,
    Fair,
    Poor,
}

public static class CalibrationGrades
{
    public static CalibrationGrade ForAccuracy(double accuracy)
    {
        if (accuracy >= 0.97) return CalibrationGrade.Excellent;
        if (accuracy >= 0.90) return CalibrationGrade.Good;
        if (accuracy >= 0.75) return CalibrationGrade.Fair;
        return CalibrationGrade.Poor;
    }
}

/// <summary>
/// How well the calibration separates the screens, measured on camera frames
/// that were held back while the model was fitted.
/// </summary>
public sealed class CalibrationQuality : IEquatable<CalibrationQuality>
{
    public CalibrationQuality(double accuracy, IReadOnlyDictionary<string, double> perScreen, string featureSet)
        : this(accuracy, perScreen, CalibrationGrades.ForAccuracy(accuracy), featureSet)
    {
    }

    /// <summary>Used when a saved quality is read back: the grade is taken as it was saved.</summary>
    internal CalibrationQuality(
        double accuracy, IReadOnlyDictionary<string, double> perScreen, CalibrationGrade grade, string featureSet)
    {
        Accuracy = accuracy;
        PerScreen = new Dictionary<string, double>(perScreen);
        Grade = grade;
        FeatureSet = featureSet;
    }

    public double Accuracy { get; }
    public IReadOnlyDictionary<string, double> PerScreen { get; }
    public CalibrationGrade Grade { get; }
    public string FeatureSet { get; }

    public bool Equals(CalibrationQuality? other) =>
        other is not null && Accuracy == other.Accuracy && Grade == other.Grade && FeatureSet == other.FeatureSet
        && PerScreen.Count == other.PerScreen.Count
        && PerScreen.All(pair => other.PerScreen.TryGetValue(pair.Key, out var value) && value == pair.Value);

    public override bool Equals(object? obj) => Equals(obj as CalibrationQuality);
    public override int GetHashCode() => HashCode.Combine(Accuracy, Grade, FeatureSet, PerScreen.Count);
}

/// <summary>A saved calibration. It is valid for one display arrangement and one camera.</summary>
public sealed partial record CalibrationProfile
{
    public CalibrationProfile(
        string layoutSignature, string cameraID, DateTimeOffset createdAt, GazeModel model, CalibrationQuality quality)
    {
        Version = 1;
        LayoutSignature = layoutSignature;
        CameraID = cameraID;
        CreatedAt = createdAt;
        Model = model;
        Quality = quality;
    }

    public int Version { get; init; }
    public string LayoutSignature { get; init; }
    public string CameraID { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public GazeModel Model { get; init; }
    public CalibrationQuality Quality { get; init; }

    /// <summary>
    /// What the engine has learned from the mouse since this calibration was
    /// made (see <see cref="LookLeapEngine"/>): by how much the camera's
    /// measurements have moved, one value per <see cref="GazeFeature"/>,
    /// because the user now sits differently. The engine takes it off the
    /// measurements before it asks the model which display they belong to.
    /// Null when nothing was learned, which is how every calibration starts,
    /// and the key is then left out of the file: profiles saved before this
    /// existed read as null.
    /// </summary>
    public IReadOnlyList<double>? LearnedShift { get; init; }

    /// <summary>Two profiles are equal when their values are, the learned shift number for number.</summary>
    public bool Equals(CalibrationProfile? other) =>
        other is not null && Version == other.Version && LayoutSignature == other.LayoutSignature
        && CameraID == other.CameraID && CreatedAt == other.CreatedAt && Model.Equals(other.Model)
        && Quality.Equals(other.Quality)
        && (LearnedShift is null
            ? other.LearnedShift is null
            : other.LearnedShift is not null && Numbers.SameValues(LearnedShift, other.LearnedShift));

    public override int GetHashCode() => HashCode.Combine(Version, LayoutSignature, CameraID, CreatedAt, Model, Quality);

    /// <summary>The key under which a profile is stored.</summary>
    public static string KeyFor(string layoutSignature, string cameraID) => $"{cameraID}#{layoutSignature}";

    public string Key => KeyFor(LayoutSignature, CameraID);
}

public enum CalibrationErrorKind
{
    NeedsTwoScreens,
    NotEnoughSamples,
    ScreensLookTheSame,
}

/// <summary>Why a calibration could not be turned into a model.</summary>
/// <param name="PointIndex">For <see cref="CalibrationErrorKind.NotEnoughSamples"/>: the dot that has to be repeated.</param>
public sealed record CalibrationError(CalibrationErrorKind Kind, int PointIndex = 0)
{
    public static readonly CalibrationError NeedsTwoScreens = new(CalibrationErrorKind.NeedsTwoScreens);
    public static readonly CalibrationError ScreensLookTheSame = new(CalibrationErrorKind.ScreensLookTheSame);
    public static CalibrationError NotEnoughSamples(int pointIndex) => new(CalibrationErrorKind.NotEnoughSamples, pointIndex);

    public string Description => Kind switch
    {
        CalibrationErrorKind.NeedsTwoScreens => "Calibration needs at least two displays.",
        CalibrationErrorKind.NotEnoughSamples =>
            $"The camera could not see your face clearly for dot {PointIndex + 1}.",
        _ => "The camera saw no difference between looking at one display and another. "
            + "Check that the camera can see your whole face, then try again.",
    };

    public override string ToString() => Description;
}
