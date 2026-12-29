namespace LookLeap.Core;

/// <summary>
/// The measurements taken from one camera frame. The order of the values is
/// the order of <see cref="FaceSample.Features"/>.
/// </summary>
public enum GazeFeature
{
    /// <summary>Head rotation left/right as reported by the face detector, in radians.</summary>
    Yaw = 0,
    /// <summary>Head rotation up/down as reported by the face detector, in radians.</summary>
    Pitch = 1,
    /// <summary>
    /// Horizontal offset of the nose tip from the midpoint between the eyes,
    /// divided by the distance between the eyes. Changes with head yaw and is
    /// computed from landmarks only, so it does not depend on the detector's
    /// own pose estimate.
    /// </summary>
    NoseX = 2,
    /// <summary>
    /// Vertical offset of the nose tip from the midpoint between the eyes,
    /// divided by the distance between the eyes. Changes with head pitch.
    /// </summary>
    NoseY = 3,
    /// <summary>
    /// Horizontal position of the pupils inside the eye openings, averaged over
    /// both eyes and divided by eye width. Changes when only the eyes move.
    /// </summary>
    EyeX = 4,
    /// <summary>Vertical position of the pupils inside the eye openings.</summary>
    EyeY = 5,
}

public static class GazeFeatures
{
    public static readonly IReadOnlyList<GazeFeature> AllCases =
    [
        GazeFeature.Yaw, GazeFeature.Pitch, GazeFeature.NoseX, GazeFeature.NoseY, GazeFeature.EyeX, GazeFeature.EyeY,
    ];

    public const int Count = 6;
}

/// <summary>What the vision layer learned from one frame.</summary>
public sealed class FaceSample : IEquatable<FaceSample>
{
    /// <param name="time">Monotonic time of the frame, in seconds.</param>
    /// <param name="features">One value per <see cref="GazeFeature"/>, in that order.</param>
    /// <param name="quality">0...1, how much the detector trusts this face.</param>
    /// <param name="faceCount">Number of faces in the frame. The sample describes the largest one.</param>
    /// <param name="eyeOpenness">See <see cref="EyeOpenness"/>.</param>
    public FaceSample(
        double time, IReadOnlyList<double> features, double quality = 1, int faceCount = 1,
        double? eyeOpenness = null)
    {
        if (features.Count != GazeFeatures.Count)
        {
            throw new ArgumentException("features must have one value per GazeFeature", nameof(features));
        }
        Time = time;
        Features = features.ToArray();
        Quality = quality;
        FaceCount = faceCount;
        EyeOpenness = eyeOpenness;
    }

    public double Time { get; }
    public IReadOnlyList<double> Features { get; }
    public double Quality { get; }
    public int FaceCount { get; }
    /// <summary>
    /// How open the eyes are: the height of the eye opening divided by its
    /// width, averaged over both eyes. Null when the analyzer cannot tell
    /// (glare on glasses, an eye out of view). It is not one of the six
    /// features and plays no part in deciding which display is faced; only
    /// the blink detection of <see cref="LookLeapAssistant"/> reads it.
    /// </summary>
    public double? EyeOpenness { get; }

    public double this[GazeFeature f] => Features[(int)f];

    /// <summary>True when every value is a usable number.</summary>
    public bool IsFinite => Features.All(double.IsFinite);

    public bool Equals(FaceSample? other) =>
        other is not null && Time == other.Time && Numbers.SameValues(Features, other.Features)
        && Quality == other.Quality && FaceCount == other.FaceCount && EyeOpenness == other.EyeOpenness;

    public override bool Equals(object? obj) => Equals(obj as FaceSample);
    public override int GetHashCode() => HashCode.Combine(Time, Numbers.Hash(Features), Quality, FaceCount);
}
