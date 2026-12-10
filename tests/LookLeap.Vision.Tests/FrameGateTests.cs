using Xunit;

namespace LookLeap.Vision.Tests;

public sealed class FrameGateTests
{
    // Where the face is in face-centre.jpg, as fractions of the frame from the top-left corner.
    private static readonly (float X, float Y, float Width, float Height) FaceBox = (0.33f, 0.2f, 0.34f, 0.5f);

    private static void Remember(FrameGate gate, Frame frame, (float, float, float, float)? box, double time)
    {
        gate.Remember(frame.Bgra, frame.Width, frame.Height, frame.Stride, box, time);
    }

    private static bool IsUnchanged(FrameGate gate, Frame frame, double time)
    {
        return gate.IsUnchanged(frame.Bgra, frame.Width, frame.Height, frame.Stride, time);
    }

    [Fact]
    public void TheSameSceneIsNotAnalysedTwice()
    {
        var gate = new FrameGate();
        Frame centre = Pictures.Load(Pictures.Centre);
        Remember(gate, centre, FaceBox, 10);
        Assert.True(IsUnchanged(gate, centre, 10.1));
        for (int seed = 1; seed <= 5; seed++)
        {
            Assert.True(IsUnchanged(gate, Pictures.Noisy(centre, 3, seed), 10.2), "camera noise is not movement");
        }
    }

    [Fact]
    public void AnyRealMovementIsAnalysed()
    {
        var gate = new FrameGate();
        Frame centre = Pictures.Load(Pictures.Centre);
        Remember(gate, centre, FaceBox, 10);
        Assert.False(IsUnchanged(gate, Pictures.Load(Pictures.Left), 10.1), "a head turn");
        Assert.False(IsUnchanged(gate, Pictures.Shifted(centre, 6), 10.1), "a small shift of the head");
        Assert.False(IsUnchanged(gate, Pictures.Shifted(centre, -6), 10.1), "a small shift the other way");
        Assert.True(IsUnchanged(gate, centre, 10.1), "judging a frame does not change what is remembered");
    }

    [Fact]
    public void TheGateWorksWithTheBoxTheAnalyzerReports()
    {
        using var analyzer = new FaceAnalyzer();
        Frame centre = Pictures.Load(Pictures.Centre);
        FaceMeasurement m = analyzer.Analyze(centre)!.Value;
        var gate = new FrameGate();
        Remember(gate, centre, (m.BoxX, m.BoxY, m.BoxWidth, m.BoxHeight), 5);
        Assert.True(IsUnchanged(gate, Pictures.Noisy(centre, 3, 42), 5.5));
        Assert.False(IsUnchanged(gate, Pictures.Shifted(centre, 6), 5.5));
        Assert.False(IsUnchanged(gate, Pictures.Load(Pictures.Right), 5.5));
    }

    /// <summary>
    /// A small change on the face (a blink, a glance) is too little for the coarse grid
    /// over the whole picture; the finer grid over the face is there to catch it.
    /// </summary>
    [Fact]
    public void TheFaceIsWatchedMoreCloselyThanTheRest()
    {
        Frame centre = Pictures.Load(Pictures.Centre);
        // Brighten a 34 x 34 pixel square in the middle of the face.
        byte[] changed = (byte[])centre.Bgra.Clone();
        for (int y = 180; y < 214; y++)
        {
            for (int x = 310; x < 344; x++)
            {
                for (int c = 0; c < 3; c++)
                {
                    int i = y * centre.Stride + x * 4 + c;
                    changed[i] = (byte)Math.Min(255, changed[i] + 40);
                }
            }
        }
        Frame glance = centre with { Bgra = changed };

        var withFace = new FrameGate();
        Remember(withFace, centre, FaceBox, 10);
        Assert.False(IsUnchanged(withFace, glance, 10.1), "a change on the face is movement");

        var withoutFace = new FrameGate();
        Remember(withoutFace, centre, null, 10);
        Assert.True(IsUnchanged(withoutFace, glance, 10.1), "the same change is below the coarse grid's notice");

        // A box too small to be a face is ignored, as on the Mac.
        var tinyBox = new FrameGate();
        Remember(tinyBox, centre, (0.5f, 0.4f, 0.01f, 0.01f), 10);
        Assert.True(IsUnchanged(tinyBox, glance, 10.1));
    }

    [Fact]
    public void AnOldReferenceIsNotTrusted()
    {
        var gate = new FrameGate();
        Frame centre = Pictures.Load(Pictures.Centre);
        Assert.False(IsUnchanged(gate, centre, 1), "nothing remembered yet");
        Remember(gate, centre, null, 10);
        Assert.True(IsUnchanged(gate, centre, 10.9));
        Assert.False(IsUnchanged(gate, centre, 11.2), "older than a second");
        Assert.False(IsUnchanged(gate, centre, double.NaN), "no time, no trust");
        gate.Reset();
        Assert.False(IsUnchanged(gate, centre, 11.3));
    }

    [Fact]
    public void AFrameItCannotJudgeCountsAsChanged()
    {
        var gate = new FrameGate();
        Frame centre = Pictures.Load(Pictures.Centre);
        Frame tiny = Pictures.Flat(32, 24, 128);
        Remember(gate, centre, FaceBox, 10);
        Assert.False(IsUnchanged(gate, tiny, 10.1), "too small to judge");
        Assert.False(gate.IsUnchanged(centre.Bgra.AsSpan(0, 1000), centre.Width, centre.Height, centre.Stride, 10.1), "a short buffer");
        Assert.True(IsUnchanged(gate, centre, 10.1));

        // Remembering a frame it cannot read forgets the old one rather than keeping a stale reference.
        Remember(gate, tiny, null, 10.2);
        Assert.False(IsUnchanged(gate, centre, 10.3));

        // Rows longer than the picture is wide are read correctly.
        Remember(gate, centre, FaceBox, 20);
        Assert.True(IsUnchanged(gate, Pictures.Padded(centre, 12), 20.1));
    }

    [Fact]
    public void GridComparison()
    {
        byte[] a = Enumerable.Repeat((byte)100, 200).ToArray();
        byte[] b = (byte[])a.Clone();
        Assert.False(FrameGate.Differs(a, b, meanLimit: 1.5, bigStep: 8, bigCountLimit: 2));
        b[0] = 160; b[1] = 160; b[2] = 160;
        Assert.True(FrameGate.Differs(a, b, meanLimit: 1.5, bigStep: 8, bigCountLimit: 2), "three cells changed a lot");
        byte[] brighter = Enumerable.Repeat((byte)103, 200).ToArray();
        Assert.True(FrameGate.Differs(a, brighter, meanLimit: 1.5, bigStep: 8, bigCountLimit: 2), "the whole picture changed");
        Assert.True(FrameGate.Differs(a, new byte[] { 1, 2, 3 }, meanLimit: 1.5, bigStep: 8, bigCountLimit: 2), "different sizes");
    }
}
