namespace LookLeap.Vision;

/// <summary>What one camera frame says about the face in front of it.</summary>
/// <param name="Features">
/// Exactly six values, in this order:
/// <list type="number">
/// <item>yaw: head turn in radians, about zero when facing the camera, negative when the head is
/// turned towards the left edge of the picture, positive towards the right edge;</item>
/// <item>pitch: head tilt in radians, positive when the face points upwards;</item>
/// <item>noseX: the nose tip's offset from the midpoint between the eyes, measured along the line
/// through the eyes and divided by the distance between the eyes (negative towards the left edge
/// of the picture);</item>
/// <item>noseY: the same offset measured across that line (negative when the nose tip lies below
/// the eyes, so it is negative for an upright face);</item>
/// <item>eyeX: the irises' offset from the centre of each eye opening along the eye line, divided
/// by the width of the eye and averaged over both eyes (negative towards the left edge of the
/// picture);</item>
/// <item>eyeY: the same offset across the eye line (positive when the irises sit above the
/// centre of the opening).</item>
/// </list>
/// </param>
/// <param name="Quality">How sure the landmark network is that the crop holds a face, 0 to 1.</param>
/// <param name="FaceCount">Number of faces the detector found the last time it ran.</param>
/// <param name="BoxX">Left edge of the face, as a fraction of the frame width (0 = left edge of the frame).</param>
/// <param name="BoxY">Top edge of the face, as a fraction of the frame height (0 = top row of the frame).</param>
/// <param name="BoxWidth">Width of the face as a fraction of the frame width.</param>
/// <param name="BoxHeight">Height of the face as a fraction of the frame height.</param>
public readonly record struct FaceMeasurement(
    double[] Features,
    double Quality,
    int FaceCount,
    float BoxX,
    float BoxY,
    float BoxWidth,
    float BoxHeight)
{
    /// <summary>
    /// How open the eyes are: eye height divided by eye width, averaged over both
    /// eyes (about 0.3 open, below about 0.15 closed; it differs between people).
    /// Null when it could not be measured. Not one of the six features: it is used
    /// only to notice blinks.
    /// </summary>
    public double? EyeOpenness { get; init; }
}
