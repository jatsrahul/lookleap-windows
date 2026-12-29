using System.Text.Json;
using Xunit.Abstractions;

namespace LookLeap.Core.Tests;

/// <summary>
/// The proof that this engine and the Mac engine behave the same.
///
/// The files in the Golden folder were written by the Mac engine's tests
/// (GoldenExport.swift). Each holds a short simulated session: the displays,
/// the camera frames of the calibration, and for every engine step what went
/// in and what came out. Here the model is trained from those frames, every
/// step is fed to this engine, and it has to answer as the Mac engine did:
/// the same jump or the same reason for holding, the same display, the same
/// point, and distances equal to within a billionth.
///
/// To write the files again after a change to the Mac engine:
///
///     cd lookleap
///     LOOKLEAP_GOLDEN_OUT=../lookleap-windows/tests/LookLeap.Core.Tests/Golden swift test --filter GoldenExport
/// </summary>
public class GoldenReplayTests(ITestOutputHelper output)
{
    /// <summary>Distances may differ from the recorded ones by this much and no more.</summary>
    private const double Tolerance = 1e-9;

    // The column order of a step, as the file's own "columns" entry lists it.
    private const int Time = 0, Features = 1, Cursor = 2, Hand = 3, Jump = 4, Hold = 5, Status = 6,
        Best = 7, BestDistance = 8, Separation = 9, LearnedDots = 10, LearnedShift = 11;

    /// <summary>The two standard desks.</summary>
    [Theory]
    [InlineData("two_side_by_side")]
    [InlineData("three_screens")]
    public void AnswersAsTheMacEngineDid(string desk)
    {
        var session = Replay(desk);
        Assert.True(session.Jumps > 0, "the session should contain jumps");
        Assert.True(session.Seconds >= 120, "two simulated minutes");
    }

    /// <summary>
    /// A session in which the things happen that the standard desks never
    /// show in two minutes: frames without a face, a hand on the mouse and
    /// crossings by hand. Two minutes are too short for the engine to learn
    /// from it: it hears two corrections and is still waiting for them to agree.
    /// </summary>
    [Fact]
    public void AnswersAsTheMacEngineDidAfterAChangeOfPosture()
    {
        var session = Replay("changed_posture");
        Assert.True(session.Jumps > 0);
        Assert.True(session.StepsWithoutFace > 0, "the session should contain frames without a face");
        Assert.True(session.StepsWithHand > 0, "the session should contain hand activity");
        Assert.True(session.ManualCrossings > 0, "the session should contain crossings by hand");
    }

    /// <summary>Learning itself, both ways: a shift is learned and later dropped again.</summary>
    [Fact]
    public void AnswersAsTheMacEngineDidWhileLearning()
    {
        var session = Replay("posture_there_and_back");
        Assert.True(session.Jumps > 0);
        Assert.True(session.ManualCrossings > 0, "the session should contain crossings by hand");
        Assert.Equal(2, session.Lessons);
        Assert.True(session.StepsAfterLearning > 100, "and go on long enough afterwards to show the shift at work");
    }

    private sealed record Session(
        double Seconds, int Jumps, int StepsWithoutFace, int StepsWithHand, int ManualCrossings,
        int Lessons, int StepsAfterLearning);

    private Session Replay(string desk)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Golden", desk + ".json");
        Assert.True(new FileInfo(path).Length < 400_000, "a golden file stays under 400 KB");
        using var document = JsonDocument.Parse(File.ReadAllBytes(path));
        var file = document.RootElement;
        Assert.Equal(desk, file.GetProperty("desk").GetString());

        // The displays.
        var layout = new ScreenLayout(file.GetProperty("layout").EnumerateArray().Select(screen =>
        {
            var frame = screen.GetProperty("frame");
            return new ScreenInfo(
                screen.GetProperty("id").GetString()!, screen.GetProperty("name").GetString()!,
                new ScreenRect(Number(frame, "x"), Number(frame, "y"), Number(frame, "width"), Number(frame, "height")),
                screen.GetProperty("isMain").GetBoolean());
        }));

        // The calibration, from the recorded camera frames.
        var calibration = file.GetProperty("calibration");
        var recorder = new CalibrationRecorder(calibration.GetProperty("points").EnumerateArray().Select(point =>
            new CalibrationPoint(point.GetProperty("screenID").GetString()!, Number(point, "u"), Number(point, "v"))));
        var index = 0;
        foreach (var frames in calibration.GetProperty("samples").EnumerateArray())
        {
            foreach (var frame in frames.EnumerateArray()) recorder.Add(new FaceSample(0, Numbers(frame)), index);
            index += 1;
        }
        var fit = GazeModel.Train(recorder);
        Assert.True(fit.IsSuccess, "the recorded calibration should train");

        // Training must come to the same model before any step is compared.
        var training = file.GetProperty("training");
        Assert.Equal(training.GetProperty("featureSet").GetString(), fit.Quality.FeatureSet);
        Assert.Equal(training.GetProperty("grade").GetString(), LookLeapJson.Name(fit.Quality.Grade));
        Assert.Equal(Number(training, "accuracy"), fit.Quality.Accuracy, Tolerance);
        Assert.Equal(training.GetProperty("activeFeatures").EnumerateArray().Select(f => f.GetInt32()), fit.Model.ActiveFeatures);
        Assert.Equal(training.GetProperty("dots").GetInt32(), fit.Model.Targets.Count);
        Assert.Equal(Number(training, "typicalSpan"), fit.Model.TypicalSpan, Tolerance);
        var scale = Numbers(training.GetProperty("scale"));
        for (var i = 0; i < scale.Length; i++) Assert.Equal(scale[i], fit.Model.Scale[i], Tolerance);

        // The engine, with the settings the session was recorded with: the defaults, learning on.
        var settings = LookLeapJson.DecodeSettings(file.GetProperty("settings").GetRawText());
        Assert.Equal(new LookLeapSettings(), settings);
        Assert.True(settings.LearnFromMouse);
        var engine = new LookLeapEngine(settings, new CalibrationProfile(
            layout.Signature, file.GetProperty("cameraID").GetString()!, DateTimeOffset.UnixEpoch,
            fit.Model, fit.Quality));

        var steps = 0;
        var jumps = 0;
        var withoutFace = 0;
        var withHand = 0;
        var lessons = 0;
        var afterLearning = 0;
        var exact = 0;
        var compared = 0;
        var largest = 0.0;
        var seconds = 0.0;
        foreach (var row in file.GetProperty("steps").EnumerateArray())
        {
            var time = row[Time].GetDouble();
            var where = $"{desk}, step {steps} at {time} s";
            seconds = time;

            var sample = row[Features].ValueKind == JsonValueKind.Null ? null : new FaceSample(time, Numbers(row[Features]));
            var cursor = new ScreenPoint(row[Cursor][0].GetDouble(), row[Cursor][1].GetDouble());
            var hand = HandActivity.Idle;
            if (row[Hand].ValueKind != JsonValueKind.Null)
            {
                // A null inside means "never", which is how idle hands are counted.
                hand = new HandActivity(
                    SecondsOrNever(row[Hand][0]), SecondsOrNever(row[Hand][1]), row[Hand][2].GetBoolean());
                withHand += 1;
            }
            if (sample is null) withoutFace += 1;
            if (lessons > 0) afterLearning += 1;

            var answer = engine.Step(sample, time, new EngineContext(layout, cursor, hand));

            // Jump or hold, the same display and the same point.
            if (row[Jump].ValueKind == JsonValueKind.Null)
            {
                Assert.True(answer.Jump is null, $"{where}: jumped, the Mac engine held");
                Assert.True(answer.Hold is not null, $"{where}: no reason for holding");
                Assert.True(
                    row[Hold].GetString() == LookLeapJson.Name(answer.Hold!.Value),
                    $"{where}: held for {answer.Hold}, the Mac engine for {row[Hold].GetString()}");
            }
            else
            {
                Assert.True(answer.Jump is not null, $"{where}: held ({answer.Hold}), the Mac engine jumped");
                var jump = answer.Jump!.Value;
                Assert.True(row[Jump][0].GetString() == jump.ScreenID, $"{where}: jumped to {jump.ScreenID}");
                Assert.True(
                    row[Jump][1].GetDouble() == jump.Point.X && row[Jump][2].GetDouble() == jump.Point.Y,
                    $"{where}: jumped to the point {jump.Point}");
                Assert.True(answer.Hold is null, $"{where}: a jump has no reason for holding");
                jumps += 1;
            }
            Assert.True(
                row[Status].GetString() == LookLeapJson.Name(answer.Status), $"{where}: status {answer.Status}");

            // The classification behind the answer.
            if (row[Best].ValueKind == JsonValueKind.Null)
            {
                Assert.True(answer.Classification is null, $"{where}: classified a frame without a face");
            }
            else
            {
                Assert.True(answer.Classification is not null, $"{where}: no classification");
                var c = answer.Classification!;
                Assert.True(row[Best].GetString() == c.Best, $"{where}: nearest display {c.Best}");
                foreach (var (recorded, own) in new[]
                {
                    (row[BestDistance].GetDouble(), c.BestDistance), (row[Separation].GetDouble(), c.Separation),
                })
                {
                    var difference = Math.Abs(recorded - own);
                    Assert.True(difference <= Tolerance, $"{where}: distance {own}, the Mac engine {recorded}");
                    largest = Math.Max(largest, difference);
                    compared += 1;
                    if (recorded == own) exact += 1;
                }
            }

            // Learning: in the same step, to the same shift. The model itself
            // is left alone.
            if (row[LearnedDots].ValueKind == JsonValueKind.Null)
            {
                Assert.True(answer.LearnedProfile is null, $"{where}: learned, the Mac engine did not");
            }
            else
            {
                Assert.True(answer.LearnedProfile is not null, $"{where}: the Mac engine learned something here");
                Assert.Equal(row[LearnedDots].GetInt32(), answer.LearnedProfile!.Model.Targets.Count);
                SameShift(row[LearnedShift], answer.LearnedProfile.LearnedShift, where);
                lessons += 1;
            }
            steps += 1;
        }
        Assert.True(steps > 1000, "the session should have more than a thousand steps");

        // The count of what became of the jumps, and the size of the model, at the end.
        var end = file.GetProperty("end");
        var stats = LookLeapJson.DecodeJumpStats(end.GetProperty("stats").GetRawText());
        Assert.Equal(stats, engine.Stats);
        Assert.Equal(jumps, stats.Jumps);
        Assert.Equal(end.GetProperty("dots").GetInt32(), engine.Profile!.Model.Targets.Count);

        if (end.TryGetProperty("shift", out var shift)) SameShift(shift, engine.Profile.LearnedShift, desk);
        else Assert.Null(engine.Profile.LearnedShift);
        Assert.Equal(end.GetProperty("lessons").GetInt32(), lessons);

        output.WriteLine(
            $"GOLDEN {desk}: {steps} steps, {seconds:F1} s, {jumps} jumps, {lessons} lessons; "
            + $"{exact} of {compared} distances identical to the last bit, largest difference {largest:R}");
        return new Session(seconds, jumps, withoutFace, withHand, stats.ManualCrossings, lessons, afterLearning);
    }

    /// <summary>An empty list, or nothing at all, means no shift.</summary>
    private static void SameShift(JsonElement recorded, IReadOnlyList<double>? own, string where)
    {
        var values = Numbers(recorded);
        if (values.Length == 0)
        {
            Assert.True(own is null, $"{where}: the shift should have been dropped");
            return;
        }
        Assert.True(own is not null && own.Count == values.Length, $"{where}: no shift");
        for (var i = 0; i < values.Length; i++) Assert.Equal(values[i], own![i], Tolerance);
    }

    private static double Number(JsonElement json, string key) => json.GetProperty(key).GetDouble();

    private static double[] Numbers(JsonElement json) => json.EnumerateArray().Select(value => value.GetDouble()).ToArray();

    private static double SecondsOrNever(JsonElement json) =>
        json.ValueKind == JsonValueKind.Null ? double.PositiveInfinity : json.GetDouble();
}
