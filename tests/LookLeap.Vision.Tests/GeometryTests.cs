using Xunit;

namespace LookLeap.Vision.Tests;

/// <summary>
/// The six measurements on a synthetic head that can be turned by exact amounts,
/// which three photographs cannot do. The head is a handful of points of
/// MediaPipe's canonical face model (Apache-2.0, from the geometry metadata in
/// the face_landmarker.task bundle), in centimetres, already in picture axes:
/// x to the right, y down, z away from the camera.
/// </summary>
public sealed class GeometryTests
{
    private const int Yaw = 0, Pitch = 1, NoseX = 2, NoseY = 3, EyeX = 4, EyeY = 5;

    private static readonly (int Index, float X, float Y, float Z)[] Canonical =
    [
        (33, -4.4459f, -2.6640f, -3.1734f),
        (7, -4.2531f, -2.5776f, -3.2797f),
        (163, -4.0184f, -2.4837f, -3.4409f),
        (144, -3.6701f, -2.3602f, -3.6352f),
        (145, -3.1772f, -2.2943f, -3.7757f),
        (153, -2.7240f, -2.3158f, -3.7772f),
        (154, -2.2885f, -2.3989f, -3.6976f),
        (155, -1.9983f, -2.4965f, -3.6891f),
        (133, -1.8564f, -2.5852f, -3.7579f),
        (173, -1.9983f, -2.7438f, -3.7440f),
        (157, -2.2885f, -2.8865f, -3.7750f),
        (158, -2.7240f, -2.9618f, -3.8718f),
        (159, -3.1772f, -2.9641f, -3.8770f),
        (160, -3.6701f, -2.9277f, -3.7243f),
        (161, -4.0184f, -2.8574f, -3.4830f),
        (246, -4.2531f, -2.7723f, -3.3153f),
        (263, 4.4459f, -2.6640f, -3.1734f),
        (249, 4.2531f, -2.5776f, -3.2797f),
        (390, 4.0184f, -2.4837f, -3.4409f),
        (373, 3.6701f, -2.3602f, -3.6352f),
        (374, 3.1772f, -2.2943f, -3.7757f),
        (380, 2.7240f, -2.3158f, -3.7772f),
        (381, 2.2885f, -2.3989f, -3.6976f),
        (382, 1.9983f, -2.4965f, -3.6891f),
        (362, 1.8564f, -2.5852f, -3.7579f),
        (398, 1.9983f, -2.7438f, -3.7440f),
        (384, 2.2885f, -2.8865f, -3.7750f),
        (385, 2.7240f, -2.9618f, -3.8718f),
        (386, 3.1772f, -2.9641f, -3.8770f),
        (387, 3.6701f, -2.9277f, -3.7243f),
        (388, 4.0184f, -2.8574f, -3.4830f),
        (466, 4.2531f, -2.7723f, -3.3153f),
        (1, 0.0000f, 1.1269f, -7.4756f),
        (10, 0.0000f, -8.2618f, -4.4815f),
        (152, 0.0000f, 9.4034f, -4.2645f),
    ];

    /// <summary>
    /// Landmarks of the head turned by <paramref name="yaw"/> towards the right edge of the picture and
    /// tilted up by <paramref name="pitch"/>, rolled by <paramref name="roll"/> (clockwise on screen), drawn
    /// <paramref name="scale"/> pixels to the centimetre, with the irises moved inside the eye openings by
    /// the given fractions of a centimetre (towards the right edge, and upwards).
    /// </summary>
    private static float[] Head(double yaw = 0, double pitch = 0, double roll = 0, double scale = 12, double irisRight = 0, double irisUp = 0)
    {
        float[] points = new float[FaceLandmarker.PointCount * 3];
        void Put(int index, double x, double y, double z)
        {
            // Tilt up, then turn sideways, then roll in the picture plane.
            double y1 = y * Math.Cos(pitch) + z * Math.Sin(pitch), z1 = -y * Math.Sin(pitch) + z * Math.Cos(pitch);
            double x2 = x * Math.Cos(yaw) - z1 * Math.Sin(yaw), z2 = x * Math.Sin(yaw) + z1 * Math.Cos(yaw);
            double x3 = x2 * Math.Cos(roll) - y1 * Math.Sin(roll), y3 = x2 * Math.Sin(roll) + y1 * Math.Cos(roll);
            points[3 * index] = (float)(320 + scale * x3);
            points[3 * index + 1] = (float)(240 + scale * y3);
            points[3 * index + 2] = (float)(scale * z2);
        }

        foreach ((int index, float x, float y, float z) in Canonical) Put(index, x, y, z);
        foreach ((int[] eye, int iris) in new[] { (FaceGeometry.RightEye, FaceGeometry.RightIris), (FaceGeometry.LeftEye, FaceGeometry.LeftIris) })
        {
            double cx = 0, cy = 0, cz = 0;
            foreach (int i in eye)
            {
                (int _, float x, float y, float z) = Canonical.First(p => p.Index == i);
                cx += x / eye.Length;
                cy += y / eye.Length;
                cz += z / eye.Length;
            }
            Put(iris, cx + irisRight, cy - irisUp, cz);
        }
        return points;
    }

    private static double[] Measure(float[] points)
    {
        double[] features = new double[6];
        Assert.True(FaceGeometry.Measure(points, features));
        return features;
    }

    private static double Degrees(double value) => value * Math.PI / 180;

    [Fact]
    public void AHeadFacingTheCameraMeasuresZeroSideways()
    {
        double[] f = Measure(Head());
        Assert.Equal(0, f[Yaw], 4);
        Assert.Equal(0, f[NoseX], 4);
        Assert.Equal(0, f[EyeX], 4);
        Assert.Equal(0, f[EyeY], 4);
        Assert.InRange(f[Pitch], -0.03, 0.03);      // forehead and chin of the model are not exactly plumb
        Assert.InRange(f[NoseY], -0.7, -0.5);       // the nose tip lies below the eye line, by 0.6 of the eye distance
    }

    [Fact]
    public void YawAndNoseXFollowAHeadTurningSideways()
    {
        double lastYaw = double.MinValue, lastNose = double.MinValue;
        for (int degrees = -60; degrees <= 60; degrees += 5)
        {
            double[] f = Measure(Head(yaw: Degrees(degrees)));
            Assert.Equal(Degrees(degrees), f[Yaw], 3);                   // the angle itself, exactly
            Assert.True(f[Yaw] > lastYaw && f[NoseX] > lastNose, $"not rising at {degrees} degrees");
            Assert.Equal(Math.Sign(degrees), Math.Sign(Math.Round(f[NoseX], 4)));
            Assert.InRange(f[Pitch], -0.03, 0.03);                       // a pure turn is not a tilt
            lastYaw = f[Yaw];
            lastNose = f[NoseX];
        }
        // Turned towards the right edge of the picture is positive, as documented.
        Assert.True(Measure(Head(yaw: Degrees(30)))[Yaw] > 0);
        Assert.True(Measure(Head(yaw: Degrees(30)))[NoseX] > 0);
    }

    [Fact]
    public void PitchAndNoseYFollowAHeadTiltingUpAndDown()
    {
        double level = Measure(Head())[Pitch];
        double lastPitch = double.MinValue, lastNose = double.MinValue;
        for (int degrees = -40; degrees <= 40; degrees += 5)
        {
            double[] f = Measure(Head(pitch: Degrees(degrees)));
            Assert.Equal(Degrees(degrees) + level, f[Pitch], 3);
            Assert.True(f[Pitch] > lastPitch && f[NoseY] > lastNose, $"not rising at {degrees} degrees");
            Assert.Equal(0, f[Yaw], 4);                                  // a pure tilt is not a turn
            Assert.Equal(0, f[NoseX], 4);
            lastPitch = f[Pitch];
            lastNose = f[NoseY];
        }
        // Facing upwards is positive, as documented.
        Assert.True(Measure(Head(pitch: Degrees(20)))[Pitch] > 0);
    }

    [Fact]
    public void EyeValuesFollowTheIrises()
    {
        double lastX = double.MinValue, lastY = double.MinValue;
        for (int step = -5; step <= 5; step++)
        {
            double[] sideways = Measure(Head(irisRight: step * 0.1));
            double[] upDown = Measure(Head(irisUp: step * 0.05));
            Assert.True(sideways[EyeX] > lastX && upDown[EyeY] > lastY, $"not rising at step {step}");
            Assert.Equal(0, sideways[EyeY], 4);
            Assert.Equal(0, upDown[EyeX], 4);
            Assert.Equal(Math.Sign(step), Math.Sign(Math.Round(sideways[EyeX], 4)));
            Assert.Equal(Math.Sign(step), Math.Sign(Math.Round(upDown[EyeY], 4)));
            lastX = sideways[EyeX];
            lastY = upDown[EyeY];
        }
        // In units of the eye's width: the model's eye opening is about 2.6 cm wide.
        Assert.InRange(Measure(Head(irisRight: 0.26))[EyeX], 0.08, 0.12);
        // The head's turn does not leak into the eye values while the irises stay centred.
        Assert.InRange(Measure(Head(yaw: Degrees(25)))[EyeX], -0.02, 0.02);
    }

    [Fact]
    public void NoseAndEyeValuesDoNotDependOnSizeOrOnATiltedCamera()
    {
        double[] plain = Measure(Head(yaw: Degrees(20), pitch: Degrees(-10), irisRight: 0.2, irisUp: 0.05));
        double[] large = Measure(Head(yaw: Degrees(20), pitch: Degrees(-10), irisRight: 0.2, irisUp: 0.05, scale: 40));
        double[] rolled = Measure(Head(yaw: Degrees(20), pitch: Degrees(-10), irisRight: 0.2, irisUp: 0.05, roll: Degrees(30)));
        for (int i = 0; i < 6; i++) Assert.Equal(plain[i], large[i], 4);
        foreach (int i in new[] { NoseX, NoseY, EyeX, EyeY }) Assert.Equal(plain[i], rolled[i], 4);
    }

    [Fact]
    public void AFaceTooSmallToMeasureIsRefused()
    {
        double[] features = new double[6];
        Assert.False(FaceGeometry.Measure(Head(scale: 0.05), features));
        Assert.False(FaceGeometry.Measure(new float[FaceLandmarker.PointCount * 3], features));
    }

    [Fact]
    public void ThePatchForTheNextFrameSurroundsTheLandmarks()
    {
        // Give every face landmark a place: the 35 known points, the rest at the middle of the head.
        float[] points = Head(roll: Degrees(15));
        var known = Canonical.Select(p => p.Index).ToHashSet();
        float midX = Canonical.Average(p => points[3 * p.Index]), midY = Canonical.Average(p => points[3 * p.Index + 1]);
        for (int i = 0; i < FaceLandmarker.FacePointCount; i++)
        {
            if (known.Contains(i)) continue;
            points[3 * i] = midX;
            points[3 * i + 1] = midY;
        }

        FacePatch patch = FaceGeometry.PatchFromLandmarks(points, out float left, out float top, out float right, out float bottom);
        Assert.Equal(Degrees(15), patch.Angle, 3);                       // turned to level the eyes
        Assert.InRange(patch.CentreX, left, right);
        Assert.InRange(patch.CentreY, top, bottom);
        // Forehead to chin of the model is 17.7 cm at 12 pixels a centimetre; the patch is 1.5 times that.
        Assert.InRange(patch.Side, 1.5f * 17.6f * 12, 1.5f * 17.8f * 12);
        foreach ((int index, float _, float _, float _) in Canonical)
        {
            Assert.InRange(points[3 * index], left, right);
            Assert.InRange(points[3 * index + 1], top, bottom);
        }
    }
}
