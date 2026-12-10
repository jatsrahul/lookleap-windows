using System.Diagnostics;
using Xunit;
using Xunit.Abstractions;

namespace LookLeap.Vision.Tests;

// These tests run the two networks on still pictures. They cannot see through a
// camera; a person in front of a real camera is tested by hand.

/// <summary>One analyzer for the whole class: loading the networks takes a moment.</summary>
public sealed class AnalyzerFixture : IDisposable
{
    public FaceAnalyzer Analyzer { get; } = new();

    public void Dispose() => Analyzer.Dispose();
}

public sealed class FaceAnalyzerTests : IClassFixture<AnalyzerFixture>
{
    private const int Yaw = 0, Pitch = 1, NoseX = 2, NoseY = 3, EyeX = 4, EyeY = 5;

    private readonly FaceAnalyzer _analyzer;
    private readonly ITestOutputHelper _output;

    public FaceAnalyzerTests(AnalyzerFixture fixture, ITestOutputHelper output)
    {
        _analyzer = fixture.Analyzer;
        _analyzer.Reset();
        _output = output;
    }

    /// <summary>Looks at a picture as if it were the first frame from a camera.</summary>
    private FaceMeasurement Measure(string name)
    {
        _analyzer.Reset();
        FaceMeasurement? found = _analyzer.Analyze(Pictures.Load(name));
        Assert.True(found.HasValue, $"no face found in {name}");
        Report.Line(_output, Pictures.Describe(name, found.Value));
        return found.Value;
    }

    [Fact]
    public void FindsTheFaceInEveryPicture()
    {
        foreach (string name in Pictures.All)
        {
            FaceMeasurement m = Measure(name);
            Assert.Equal(6, m.Features.Length);
            Assert.All(m.Features, value => Assert.True(double.IsFinite(value), name));
            Assert.Equal(1, m.FaceCount);
            Assert.True(m.Quality > 0.5 && m.Quality <= 1.0, $"{name}: quality {m.Quality}");

            // The face is somewhere in the middle of each picture and fills a good part of it.
            Assert.InRange(m.BoxWidth, 0.15f, 0.6f);
            Assert.InRange(m.BoxHeight, 0.2f, 0.8f);
            Assert.InRange(m.BoxX + m.BoxWidth / 2, 0.3f, 0.7f);
            Assert.InRange(m.BoxY + m.BoxHeight / 2, 0.2f, 0.6f);
            Assert.True(m.BoxX >= 0 && m.BoxY >= 0 && m.BoxX + m.BoxWidth <= 1 && m.BoxY + m.BoxHeight <= 1, name);
        }
    }

    [Fact]
    public void AnAllGreyFrameHasNoFace()
    {
        Assert.Null(_analyzer.Analyze(Pictures.Flat(640, 480, 128)));
        Assert.False(_analyzer.IsTracking);
    }

    /// <summary>
    /// The head angle must be a continuous value that follows the turn, not a
    /// constant or a coarse step.
    /// </summary>
    [Fact]
    public void YawFollowsTheHeadTurn()
    {
        FaceMeasurement left = Measure(Pictures.Left);
        FaceMeasurement centre = Measure(Pictures.Centre);
        FaceMeasurement right = Measure(Pictures.Right);
        double toLeft = left.Features[Yaw] - centre.Features[Yaw];
        double toRight = right.Features[Yaw] - centre.Features[Yaw];
        Assert.True(toLeft * toRight < 0, "left and right must lie on opposite sides of straight ahead");
        Assert.True(Math.Abs(left.Features[Yaw] - right.Features[Yaw]) > 0.5, "about 80 degrees of turn between the two");
        Assert.True(Math.Abs(centre.Features[Yaw]) < 0.25, "the straight-ahead face is roughly straight ahead");
    }

    /// <summary>
    /// The landmark measurement of head turn must move one way for a head turned
    /// to one side and the other way for the other side.
    /// </summary>
    [Fact]
    public void NoseOffsetFollowsTheHeadTurn()
    {
        FaceMeasurement left = Measure(Pictures.Left);
        FaceMeasurement centre = Measure(Pictures.Centre);
        FaceMeasurement right = Measure(Pictures.Right);
        double toLeft = left.Features[NoseX] - centre.Features[NoseX];
        double toRight = right.Features[NoseX] - centre.Features[NoseX];
        Assert.True(toLeft * toRight < 0, "left and right must lie on opposite sides of straight ahead");
        Assert.True(Math.Abs(left.Features[NoseX] - right.Features[NoseX]) > 0.15);
    }

    /// <summary>The remaining values are in the range an upright face can produce.</summary>
    [Fact]
    public void TheOtherValuesArePlausible()
    {
        foreach (string name in Pictures.All)
        {
            FaceMeasurement m = Measure(name);
            Assert.InRange(m.Features[Pitch], -0.6, 0.6);
            Assert.InRange(m.Features[NoseY], -1.3, -0.4);   // the nose tip lies below the eyes
            Assert.InRange(m.Features[EyeX], -0.5, 0.5);     // an iris stays inside its eye
            Assert.InRange(m.Features[EyeY], -0.5, 0.5);
        }
    }

    /// <summary>
    /// Between detector passes the analyzer follows the face from the landmarks.
    /// When the face is suddenly somewhere else it must still give the right answer.
    /// </summary>
    [Fact]
    public void TrackingRecoversWhenTheFaceJumps()
    {
        var fresh = new Dictionary<string, FaceMeasurement>();
        foreach (string name in Pictures.All) fresh[name] = Measure(name);

        _analyzer.Reset();
        int step = 0;
        foreach (string name in new[] { Pictures.Centre, Pictures.Centre, Pictures.Left, Pictures.Left, Pictures.Right, Pictures.Right })
        {
            step++;
            FaceMeasurement? found = _analyzer.Analyze(Pictures.Load(name));
            Assert.True(found.HasValue, $"step {step}: lost the face in {name}");
            FaceMeasurement m = found.Value;
            Report.Line(_output, Pictures.Describe($"sequence-{step}-{name}", m));
            Assert.Equal(1, m.FaceCount);
            Assert.True(m.Quality > 0.5, $"step {step}: quality {m.Quality}");
            Assert.True(_analyzer.IsTracking);
            Assert.InRange(m.Features[Yaw], fresh[name].Features[Yaw] - 0.08, fresh[name].Features[Yaw] + 0.08);
            Assert.InRange(m.Features[Pitch], fresh[name].Features[Pitch] - 0.08, fresh[name].Features[Pitch] + 0.08);
            Assert.InRange(m.Features[NoseX], fresh[name].Features[NoseX] - 0.08, fresh[name].Features[NoseX] + 0.08);
            Assert.InRange(m.Features[NoseY], fresh[name].Features[NoseY] - 0.08, fresh[name].Features[NoseY] + 0.08);
            Assert.InRange(m.BoxX, fresh[name].BoxX - 0.03f, fresh[name].BoxX + 0.03f);
            Assert.InRange(m.BoxWidth, fresh[name].BoxWidth - 0.03f, fresh[name].BoxWidth + 0.03f);
        }
    }

    [Fact]
    public void TheDetectorRunsOnlyOnTheFirstAndEveryThirtiethFrame()
    {
        Frame centre = Pictures.Load(Pictures.Centre);
        int detectorBefore = _analyzer.DetectionPasses, landmarksBefore = _analyzer.LandmarkPasses;
        double lowest = double.MaxValue, highest = double.MinValue;
        for (int frame = 1; frame <= 61; frame++)
        {
            FaceMeasurement? m = _analyzer.Analyze(centre);
            Assert.True(m.HasValue, $"frame {frame}");
            Assert.Equal(1, m.Value.FaceCount);
            lowest = Math.Min(lowest, m.Value.Features[Yaw]);
            highest = Math.Max(highest, m.Value.Features[Yaw]);
            int expected = frame < 31 ? 1 : frame < 61 ? 2 : 3;
            Assert.Equal(expected, _analyzer.DetectionPasses - detectorBefore);
        }
        // Two looks on the first frame (found, then re-centred), one on each frame after.
        Assert.Equal(62, _analyzer.LandmarkPasses - landmarksBefore);
        // A still picture gives a still answer, also across the detector's check.
        Report.Line(_output, FormattableString.Invariant($"VISION yaw range over 61 frames of a still picture={highest - lowest:0.0000}"));
        Assert.True(highest - lowest < 0.02, $"yaw wandered by {highest - lowest:0.000} on a still picture");
    }

    /// <summary>
    /// Two people in view: the larger face is the person at the desk. A face that is
    /// being followed is kept until the detector's regular check finds a clearly
    /// larger one.
    /// </summary>
    [Fact]
    public void TheLargestFaceWinsAtTheRegularCheck()
    {
        Frame alone = Pictures.Paste(Pictures.Flat(640, 480, 128), Pictures.Scaled(Pictures.Load(Pictures.Centre), 0.35), 0, 150);
        Frame joined = Pictures.Paste(alone, Pictures.Scaled(Pictures.Load(Pictures.Left), 0.62), 240, 90);

        // Frame 1: one small face, on the left of the picture.
        FaceMeasurement? first = _analyzer.Analyze(alone);
        Assert.True(first.HasValue);
        Assert.Equal(1, first.Value.FaceCount);
        Assert.InRange(first.Value.BoxX + first.Value.BoxWidth / 2, 0.1f, 0.3f);
        Assert.InRange(first.Value.Features[Yaw], -0.25, 0.25);

        // Frames 2 to 30: a second, larger face has appeared, but nobody has looked for it yet.
        for (int frame = 2; frame <= 30; frame++)
        {
            FaceMeasurement? m = _analyzer.Analyze(joined);
            Assert.True(m.HasValue, $"frame {frame}");
            Assert.Equal(1, m.Value.FaceCount);
            Assert.InRange(m.Value.BoxX + m.Value.BoxWidth / 2, 0.1f, 0.3f);
        }

        // Frame 31: the detector's check sees both and moves to the larger one, the turned head.
        FaceMeasurement? after = _analyzer.Analyze(joined);
        Assert.True(after.HasValue);
        Report.Line(_output, Pictures.Describe("two-faces-after-check", after.Value) + $" faces={after.Value.FaceCount}");
        Assert.Equal(2, after.Value.FaceCount);
        Assert.InRange(after.Value.BoxX + after.Value.BoxWidth / 2, 0.55f, 0.8f);
        Assert.True(after.Value.Features[Yaw] < -0.4, "the larger face is the one turned to the left");

        // Starting afresh with both in view, the larger one is taken straight away.
        _analyzer.Reset();
        FaceMeasurement? fresh = _analyzer.Analyze(joined);
        Assert.True(fresh.HasValue);
        Assert.Equal(2, fresh.Value.FaceCount);
        Assert.InRange(fresh.Value.BoxX + fresh.Value.BoxWidth / 2, 0.55f, 0.8f);
    }

    [Fact]
    public void ResetForgetsTheTrackedFace()
    {
        Frame centre = Pictures.Load(Pictures.Centre);
        Assert.NotNull(_analyzer.Analyze(centre));
        Assert.True(_analyzer.IsTracking);
        int passes = _analyzer.DetectionPasses;
        Assert.NotNull(_analyzer.Analyze(centre));
        Assert.Equal(passes, _analyzer.DetectionPasses);

        _analyzer.Reset();
        Assert.False(_analyzer.IsTracking);
        Assert.NotNull(_analyzer.Analyze(centre));
        Assert.Equal(passes + 1, _analyzer.DetectionPasses);
    }

    [Fact]
    public void AFaceThatLeavesIsGoneAndIsFoundAgainWhenItReturns()
    {
        Frame centre = Pictures.Load(Pictures.Centre);
        Assert.NotNull(_analyzer.Analyze(centre));
        Assert.Null(_analyzer.Analyze(Pictures.Flat(640, 480, 128)));
        Assert.False(_analyzer.IsTracking);
        Assert.Null(_analyzer.Analyze(Pictures.Flat(640, 480, 128)));
        FaceMeasurement? back = _analyzer.Analyze(centre);
        Assert.True(back.HasValue);
        Assert.Equal(1, back.Value.FaceCount);
    }

    [Fact]
    public void BytesBetweenRowsAreIgnored()
    {
        Frame tight = Pictures.Load(Pictures.Left);
        Frame padded = Pictures.Padded(tight, 20);
        _analyzer.Reset();
        FaceMeasurement a = _analyzer.Analyze(tight)!.Value;
        _analyzer.Reset();
        FaceMeasurement b = _analyzer.Analyze(padded)!.Value;
        Assert.Equal(a.Features, b.Features);
        Assert.Equal(a.BoxX, b.BoxX);
    }

    [Fact]
    public void ASmallerFrameGivesTheSameAnswer()
    {
        foreach (string name in Pictures.All)
        {
            FaceMeasurement full = Measure(name);
            _analyzer.Reset();
            FaceMeasurement? half = _analyzer.Analyze(Pictures.Halved(Pictures.Load(name)));
            Assert.True(half.HasValue, name);
            Report.Line(_output, Pictures.Describe(name + "@320x240", half.Value));
            Assert.Equal(1, half.Value.FaceCount);
            // Angles and ratios do not depend on the size of the picture.
            Assert.InRange(half.Value.Features[Yaw], full.Features[Yaw] - 0.1, full.Features[Yaw] + 0.1);
            Assert.InRange(half.Value.Features[NoseX], full.Features[NoseX] - 0.1, full.Features[NoseX] + 0.1);
            Assert.InRange(half.Value.BoxWidth, full.BoxWidth - 0.03f, full.BoxWidth + 0.03f);
        }
    }

    [Fact]
    public void ALargerFrameGivesTheSameAnswer()
    {
        foreach (string name in Pictures.All)
        {
            FaceMeasurement full = Measure(name);
            _analyzer.Reset();
            FaceMeasurement? large = _analyzer.Analyze(Pictures.Doubled(Pictures.Load(name)));
            Assert.True(large.HasValue, name);
            Report.Line(_output, Pictures.Describe(name + "@1280x960", large.Value));
            Assert.Equal(1, large.Value.FaceCount);
            Assert.InRange(large.Value.Features[Yaw], full.Features[Yaw] - 0.1, full.Features[Yaw] + 0.1);
            Assert.InRange(large.Value.Features[NoseX], full.Features[NoseX] - 0.1, full.Features[NoseX] + 0.1);
            Assert.InRange(large.Value.BoxWidth, full.BoxWidth - 0.03f, full.BoxWidth + 0.03f);
        }
    }

    /// <summary>In a mirror, left is right: the sideways values change sign, the others stay.</summary>
    [Fact]
    public void AMirroredPictureGivesMirroredAnswers()
    {
        foreach (string name in Pictures.All)
        {
            FaceMeasurement plain = Measure(name);
            _analyzer.Reset();
            FaceMeasurement? mirrored = _analyzer.Analyze(Pictures.Mirrored(Pictures.Load(name)));
            Assert.True(mirrored.HasValue, name);
            Report.Line(_output, Pictures.Describe(name + "-mirrored", mirrored.Value));
            Assert.InRange(mirrored.Value.Features[Yaw], -plain.Features[Yaw] - 0.1, -plain.Features[Yaw] + 0.1);
            Assert.InRange(mirrored.Value.Features[NoseX], -plain.Features[NoseX] - 0.1, -plain.Features[NoseX] + 0.1);
            Assert.InRange(mirrored.Value.Features[Pitch], plain.Features[Pitch] - 0.1, plain.Features[Pitch] + 0.1);
            Assert.InRange(mirrored.Value.Features[NoseY], plain.Features[NoseY] - 0.1, plain.Features[NoseY] + 0.1);
            Assert.InRange(mirrored.Value.BoxX + mirrored.Value.BoxWidth / 2, 1 - (plain.BoxX + plain.BoxWidth / 2) - 0.02f, 1 - (plain.BoxX + plain.BoxWidth / 2) + 0.02f);
        }
    }

    /// <summary>
    /// A head tilted towards a shoulder is looked at upright (the patch is turned to
    /// level the eyes), and the nose and eye values are measured along the head's own
    /// eye line, so they do not change with the tilt.
    /// </summary>
    [Fact]
    public void ATiltedHeadIsMeasuredAlongItsOwnEyeLine()
    {
        FaceMeasurement upright = Measure(Pictures.Centre);
        foreach (double degrees in new[] { -25.0, 25.0 })
        {
            _analyzer.Reset();
            FaceMeasurement? tilted = _analyzer.Analyze(Pictures.Turned(Pictures.Load(Pictures.Centre), degrees));
            Assert.True(tilted.HasValue, $"tilted by {degrees} degrees");
            Report.Line(_output, Pictures.Describe($"face-centre-tilted{degrees:+0;-0}", tilted.Value));
            Assert.Equal(1, tilted.Value.FaceCount);
            Assert.True(tilted.Value.Quality > 0.5);
            Assert.InRange(tilted.Value.Features[NoseX], upright.Features[NoseX] - 0.08, upright.Features[NoseX] + 0.08);
            Assert.InRange(tilted.Value.Features[NoseY], upright.Features[NoseY] - 0.08, upright.Features[NoseY] + 0.08);
            Assert.InRange(tilted.Value.Features[EyeX], upright.Features[EyeX] - 0.08, upright.Features[EyeX] + 0.08);
            Assert.InRange(tilted.Value.Features[EyeY], upright.Features[EyeY] - 0.08, upright.Features[EyeY] + 0.08);
            Assert.InRange(tilted.Value.Features[Yaw], upright.Features[Yaw] - 0.12, upright.Features[Yaw] + 0.12);
        }
    }

    [Fact]
    public void RejectsABufferThatDoesNotMatchItsSize()
    {
        byte[] pixels = new byte[640 * 480 * 4];
        Assert.Throws<ArgumentException>(() => _analyzer.Analyze(pixels, 640, 481, 640 * 4));
        Assert.Throws<ArgumentException>(() => _analyzer.Analyze(pixels, 640, 480, 640 * 3));
        Assert.Throws<ArgumentException>(() => _analyzer.Analyze(pixels, 0, 480, 640 * 4));
        Assert.Throws<ArgumentException>(() => _analyzer.Analyze(pixels, 640, -1, 640 * 4));
    }

    [Fact]
    public void ADisposedAnalyzerSaysSo()
    {
        var analyzer = new FaceAnalyzer();
        analyzer.Dispose();
        analyzer.Dispose();
        Assert.Throws<ObjectDisposedException>(() => analyzer.Analyze(Pictures.Load(Pictures.Centre)));
    }

    [Fact]
    public void AnalysisIsFastEnough()
    {
        Frame centre = Pictures.Load(Pictures.Centre);
        const int runs = 20;

        // Warm up: the first calls size the buffers and let the runtime settle.
        _analyzer.Reset();
        for (int i = 0; i < 5; i++) Assert.NotNull(_analyzer.Analyze(centre));

        int detectorBefore = _analyzer.DetectionPasses;
        long started = Stopwatch.GetTimestamp();
        for (int i = 0; i < runs; i++) _analyzer.Analyze(centre);
        double tracking = Stopwatch.GetElapsedTime(started).TotalMilliseconds / runs;
        Assert.Equal(detectorBefore, _analyzer.DetectionPasses);
        Assert.InRange(_analyzer.LastAnalysisMilliseconds, 0.01, 1000);

        // The worst case: every frame starts from nothing, so the detector runs and
        // the face is looked at twice.
        started = Stopwatch.GetTimestamp();
        for (int i = 0; i < runs; i++)
        {
            _analyzer.Reset();
            _analyzer.Analyze(centre);
        }
        double withDetection = Stopwatch.GetElapsedTime(started).TotalMilliseconds / runs;
        Assert.Equal(detectorBefore + runs, _analyzer.DetectionPasses);

        Report.Line(_output, FormattableString.Invariant($"VISION ms per frame (tracking)={tracking:0.00}"));
        Report.Line(_output, FormattableString.Invariant($"VISION ms per frame (with detection)={withDetection:0.00}"));
        Assert.True(tracking < 100, "one frame must be analysed well within the fastest analysis interval");
        Assert.True(withDetection < 250, "finding the face from nothing must not take a quarter of a second");
    }

    [Fact]
    public void AFrameAllocatesVeryLittle()
    {
        Frame centre = Pictures.Load(Pictures.Centre);
        _analyzer.Reset();
        for (int i = 0; i < 5; i++) _analyzer.Analyze(centre);

        const int runs = 20;
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < runs; i++) _analyzer.Analyze(centre.Bgra, centre.Width, centre.Height, centre.Stride);
        long perFrame = (GC.GetAllocatedBytesForCurrentThread() - before) / runs;
        Report.Line(_output, $"VISION bytes allocated per frame (tracking)={perFrame}");
        Assert.True(perFrame < 4096, $"{perFrame} bytes allocated per tracked frame");
    }
}
