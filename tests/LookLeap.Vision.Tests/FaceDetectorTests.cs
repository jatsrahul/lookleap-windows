using Microsoft.ML.OnnxRuntime;
using Xunit;
using Xunit.Abstractions;

namespace LookLeap.Vision.Tests;

/// <summary>The detector on its own: are its outputs decoded into the right places?</summary>
public sealed class FaceDetectorTests(ITestOutputHelper output)
{
    [Fact]
    public void TheDetectorPutsBoxAndLandmarksOnTheFace()
    {
        using var options = new SessionOptions { IntraOpNumThreads = 1 };
        using var detector = new FaceDetector(ModelStore.ReadDetector(), options);

        // Roughly where the face is in each picture (centre of the face, pixels of 640 x 480).
        var expected = new Dictionary<string, (float X, float Y)>
        {
            [Pictures.Left] = (300, 180),
            [Pictures.Centre] = (327, 200),
            [Pictures.Right] = (350, 200),
        };

        foreach (string name in Pictures.All)
        {
            Frame frame = Pictures.Load(name);
            Assert.Equal(1, detector.Detect(frame.Bgra, frame.Width, frame.Height, frame.Stride));
            DetectedFace face = detector.Faces[detector.LargestIndex];
            output.WriteLine($"{name}: score {face.Score:0.000}, box {face.X:0},{face.Y:0} {face.Width:0}x{face.Height:0}, " +
                $"eyes {face.RightEyeX:0},{face.RightEyeY:0} and {face.LeftEyeX:0},{face.LeftEyeY:0}, nose {face.NoseX:0},{face.NoseY:0}");

            Assert.InRange(face.Score, FaceDetector.ScoreThreshold, 1f);
            Assert.InRange(face.Width, 100f, 220f);
            Assert.InRange(face.Height, 150f, 300f);
            Assert.InRange(face.X + face.Width / 2, expected[name].X - 30, expected[name].X + 30);
            Assert.InRange(face.Y + face.Height / 2, expected[name].Y - 30, expected[name].Y + 30);

            // The five landmarks: the person's right eye is nearer the left edge of the picture,
            // the nose lies below the eyes, the mouth below the nose, and all are inside the box.
            Assert.True(face.RightEyeX < face.LeftEyeX);
            Assert.True(face.RightMouthX < face.LeftMouthX);
            float eyeY = (face.RightEyeY + face.LeftEyeY) / 2, mouthY = (face.RightMouthY + face.LeftMouthY) / 2;
            Assert.True(eyeY < face.NoseY && face.NoseY < mouthY, "eyes above nose above mouth");
            foreach ((float x, float y) in new[]
            {
                (face.RightEyeX, face.RightEyeY), (face.LeftEyeX, face.LeftEyeY), (face.NoseX, face.NoseY),
                (face.RightMouthX, face.RightMouthY), (face.LeftMouthX, face.LeftMouthY),
            })
            {
                Assert.InRange(x, face.X, face.X + face.Width);
                Assert.InRange(y, face.Y, face.Y + face.Height);
            }
        }

        // Nothing in a blank picture, and nothing left over from the last one.
        Frame grey = Pictures.Flat(640, 480, 128);
        Assert.Equal(0, detector.Detect(grey.Bgra, grey.Width, grey.Height, grey.Stride));
        Assert.True(detector.Faces.IsEmpty);
        Assert.Equal(-1, detector.LargestIndex);
    }

    [Fact]
    public void OverlapIsIntersectionOverUnion()
    {
        Assert.Equal(1f, FaceDetector.Overlap(10, 10, 20, 20, 10, 10, 20, 20), 5);
        Assert.Equal(0f, FaceDetector.Overlap(0, 0, 10, 10, 10, 0, 10, 10), 5);
        Assert.Equal(1f / 3f, FaceDetector.Overlap(0, 0, 10, 10, 5, 0, 10, 10), 5);
        Assert.Equal(0.25f, FaceDetector.Overlap(0, 0, 20, 20, 5, 5, 10, 10), 5);
    }
}
