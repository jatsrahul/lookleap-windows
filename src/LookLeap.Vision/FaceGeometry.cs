namespace LookLeap.Vision;

/// <summary>
/// Geometry on the landmarks: where to look next, and the six measurements.
/// Landmark numbers are those of MediaPipe's face mesh. "Right" and "left" are
/// the person's own, so in an unmirrored camera picture the right eye is the one
/// nearer the left edge.
/// </summary>
internal static class FaceGeometry
{
    internal const int RightEyeOuter = 33, LeftEyeOuter = 263;
    internal const int Forehead = 10, Chin = 152, NoseTip = 1;
    internal const int RightIris = 468, LeftIris = 473;

    /// <summary>The sixteen points around the right eye opening (corners and both lids).</summary>
    internal static readonly int[] RightEye = [33, 7, 163, 144, 145, 153, 154, 155, 133, 173, 157, 158, 159, 160, 161, 246];

    /// <summary>The sixteen points around the left eye opening.</summary>
    internal static readonly int[] LeftEye = [263, 249, 390, 373, 374, 380, 381, 382, 362, 398, 384, 385, 386, 387, 388, 466];

    /// <summary>
    /// The patch for a face the detector found: 1.5 times the larger side of its box,
    /// centred on the box and turned so that the eyes lie level.
    /// </summary>
    internal const float DetectionPatchScale = 1.5f;

    /// <summary>
    /// The patch for a face that is being tracked: the landmarks' bounds with a
    /// quarter of their size added on every side, that is 1.5 times their larger
    /// extent. This is what the landmark network was trained with, and the only
    /// value at which looking again at the same picture gives the same answer.
    /// </summary>
    internal const float TrackingPatchScale = 1.5f;

    internal static FacePatch PatchFromDetection(in DetectedFace face)
    {
        float angle = MathF.Atan2(face.LeftEyeY - face.RightEyeY, face.LeftEyeX - face.RightEyeX);
        return new FacePatch(
            face.X + face.Width / 2,
            face.Y + face.Height / 2,
            DetectionPatchScale * Math.Max(face.Width, face.Height),
            angle);
    }

    /// <summary>
    /// The patch to look at next, from the landmarks just found, together with the
    /// upright box around the face in frame pixels.
    /// </summary>
    internal static FacePatch PatchFromLandmarks(ReadOnlySpan<float> points, out float left, out float top, out float right, out float bottom)
    {
        float angle = MathF.Atan2(
            points[3 * LeftEyeOuter + 1] - points[3 * RightEyeOuter + 1],
            points[3 * LeftEyeOuter] - points[3 * RightEyeOuter]);
        float cos = MathF.Cos(angle), sin = MathF.Sin(angle);

        float minU = float.MaxValue, maxU = float.MinValue, minV = float.MaxValue, maxV = float.MinValue;
        left = top = float.MaxValue;
        right = bottom = float.MinValue;
        for (int i = 0; i < FaceLandmarker.FacePointCount * 3; i += 3)
        {
            float x = points[i], y = points[i + 1];
            // u runs along the eye line, v across it.
            float u = x * cos + y * sin, v = y * cos - x * sin;
            if (u < minU) minU = u;
            if (u > maxU) maxU = u;
            if (v < minV) minV = v;
            if (v > maxV) maxV = v;
            if (x < left) left = x;
            if (x > right) right = x;
            if (y < top) top = y;
            if (y > bottom) bottom = y;
        }
        float centreU = (minU + maxU) / 2, centreV = (minV + maxV) / 2;
        return new FacePatch(
            centreU * cos - centreV * sin,
            centreU * sin + centreV * cos,
            TrackingPatchScale * Math.Max(maxU - minU, maxV - minV),
            angle);
    }

    /// <summary>
    /// The six measurements (see <see cref="FaceMeasurement"/>) from landmarks in
    /// frame pixels. Returns false when the face is too small or degenerate to measure.
    /// </summary>
    internal static bool Measure(ReadOnlySpan<float> points, Span<double> features)
    {
        // The line through the eyes, from the centre of the right eye opening to the
        // centre of the left one, and the direction across it.
        Centre(points, RightEye, out double rightX, out double rightY);
        Centre(points, LeftEye, out double leftX, out double leftY);
        double ex = leftX - rightX, ey = leftY - rightY;
        double eyeDistance = Math.Sqrt(ex * ex + ey * ey);
        if (!(eyeDistance > 1)) return false;
        double ax = ex / eyeDistance, ay = ey / eyeDistance;   // along the eyes
        double bx = ay, by = -ax;                              // across them, pointing up the face

        double noseDx = points[3 * NoseTip] - (leftX + rightX) / 2;
        double noseDy = points[3 * NoseTip + 1] - (leftY + rightY) / 2;
        double noseX = (noseDx * ax + noseDy * ay) / eyeDistance;
        double noseY = (noseDx * bx + noseDy * by) / eyeDistance;

        if (!IrisOffset(points, RightEye, RightIris, rightX, rightY, ax, ay, out double rightAlong, out double rightAcross)
            || !IrisOffset(points, LeftEye, LeftIris, leftX, leftY, ax, ay, out double leftAlong, out double leftAcross))
        {
            return false;
        }

        if (!HeadAngles(points, out double yaw, out double pitch)) return false;

        features[0] = yaw;
        features[1] = pitch;
        features[2] = noseX;
        features[3] = noseY;
        features[4] = (rightAlong + leftAlong) / 2;
        features[5] = (rightAcross + leftAcross) / 2;
        for (int i = 0; i < 6; i++)
        {
            if (!double.IsFinite(features[i])) return false;
        }
        return true;
    }

    /// <summary>
    /// Head turn (yaw) and tilt (pitch) in radians from the three-dimensional landmarks.
    /// The head's own axes are built from four points at its rim: the outer eye
    /// corners give the left-right axis, forehead and chin the up-down axis (made
    /// square to the first), and their cross product is the axis the face points
    /// along. Yaw and pitch are read from that last axis.
    /// </summary>
    internal static bool HeadAngles(ReadOnlySpan<float> points, out double yaw, out double pitch)
    {
        yaw = pitch = 0;
        // Frame axes: x to the right, y down, z away from the camera.
        double sx = points[3 * LeftEyeOuter] - points[3 * RightEyeOuter];
        double sy = points[3 * LeftEyeOuter + 1] - points[3 * RightEyeOuter + 1];
        double sz = points[3 * LeftEyeOuter + 2] - points[3 * RightEyeOuter + 2];
        double sideLength = Math.Sqrt(sx * sx + sy * sy + sz * sz);
        if (!(sideLength > 1e-6)) return false;
        sx /= sideLength;
        sy /= sideLength;
        sz /= sideLength;

        double dx = points[3 * Chin] - points[3 * Forehead];
        double dy = points[3 * Chin + 1] - points[3 * Forehead + 1];
        double dz = points[3 * Chin + 2] - points[3 * Forehead + 2];
        double along = dx * sx + dy * sy + dz * sz;
        dx -= along * sx;
        dy -= along * sy;
        dz -= along * sz;
        double downLength = Math.Sqrt(dx * dx + dy * dy + dz * dz);
        if (!(downLength > 1e-6)) return false;
        dx /= downLength;
        dy /= downLength;
        dz /= downLength;

        // side x down points from the face into the head; the face looks the other way.
        double fx = -(sy * dz - sz * dy);
        double fy = -(sz * dx - sx * dz);
        double fz = -(sx * dy - sy * dx);

        yaw = Math.Atan2(fx, -fz);
        pitch = Math.Asin(Math.Clamp(-fy, -1.0, 1.0));
        return true;
    }

    // The six points of each eye that the usual "eye aspect ratio" is taken from:
    // the two corners, and two pairs of points facing each other on the lids.
    private static readonly int[] RightEyeRatio = [33, 133, 160, 144, 158, 153];
    private static readonly int[] LeftEyeRatio = [362, 263, 385, 380, 387, 373];

    /// <summary>
    /// How open the eyes are: the height of each eye opening divided by its width,
    /// averaged over both eyes. About 0.25 to 0.35 for open eyes and below about 0.15
    /// for closed ones; the exact values differ from person to person, which is why
    /// the engine compares the value with the same person's recent values and not
    /// with a fixed number. Distances are taken in three dimensions so that turning
    /// the head, which narrows the far eye in the picture, changes the value little.
    /// Null when an eye is too small in the picture to measure.
    /// </summary>
    internal static double? EyeOpenness(ReadOnlySpan<float> points)
    {
        double right = OpeningRatio(points, RightEyeRatio);
        double left = OpeningRatio(points, LeftEyeRatio);
        if (!double.IsFinite(right) || !double.IsFinite(left)) return null;
        return (right + left) / 2;
    }

    private static double OpeningRatio(ReadOnlySpan<float> points, int[] eye)
    {
        double width = Distance(points, eye[0], eye[1]);
        // Narrower than two pixels: the lids cannot be told apart.
        if (!(width > 2.0)) return double.NaN;
        double height = (Distance(points, eye[2], eye[3]) + Distance(points, eye[4], eye[5])) / 2;
        return height / width;
    }

    private static double Distance(ReadOnlySpan<float> points, int a, int b)
    {
        double dx = points[3 * a] - points[3 * b];
        double dy = points[3 * a + 1] - points[3 * b + 1];
        double dz = points[3 * a + 2] - points[3 * b + 2];
        return Math.Sqrt(dx * dx + dy * dy + dz * dz);
    }

    private static void Centre(ReadOnlySpan<float> points, int[] indices, out double x, out double y)
    {
        double sumX = 0, sumY = 0;
        foreach (int i in indices)
        {
            sumX += points[3 * i];
            sumY += points[3 * i + 1];
        }
        x = sumX / indices.Length;
        y = sumY / indices.Length;
    }

    /// <summary>
    /// Where the iris sits inside its eye opening: its offset from the centre of the
    /// opening along and across the eye line, in units of the opening's width.
    /// </summary>
    private static bool IrisOffset(ReadOnlySpan<float> points, int[] eye, int iris, double centreX, double centreY,
        double ax, double ay, out double along, out double across)
    {
        double low = double.MaxValue, high = double.MinValue;
        foreach (int i in eye)
        {
            double position = points[3 * i] * ax + points[3 * i + 1] * ay;
            if (position < low) low = position;
            if (position > high) high = position;
        }
        double width = high - low;
        along = across = 0;
        if (!(width > 0.5)) return false;
        double dx = points[3 * iris] - centreX, dy = points[3 * iris + 1] - centreY;
        along = (dx * ax + dy * ay) / width;
        across = (dx * ay - dy * ax) / width;
        return true;
    }
}
