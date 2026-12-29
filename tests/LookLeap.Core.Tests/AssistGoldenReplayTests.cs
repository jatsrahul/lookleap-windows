using System.Text.Json;
using Xunit.Abstractions;

namespace LookLeap.Core.Tests;

/// <summary>
/// The same proof as <see cref="GoldenReplayTests"/>, for the Assist features.
///
/// The files were written by the Mac app's AssistGoldenExport.swift. The model
/// is trained from the recorded calibration, every step is fed to this
/// assistant, and it has to answer as the Mac assistant did: the same jump,
/// reason, status, warp, scrolled lines, gaze estimate, faced display and
/// rhythm, number for number.
/// </summary>
public class AssistGoldenReplayTests(ITestOutputHelper output)
{
    /// <summary>Calculated numbers may differ from the recorded ones by this much and no more.</summary>
    private const double Tolerance = 1e-9;

    // The column order of a step, as the file's own "columns" entry lists it.
    private const int Time = 0, Features = 1, Openness = 2, Cursor = 3, Hand = 4, Jump = 5, Hold = 6, Status = 7,
        Warp = 8, Lines = 9, Scrolling = 10, Gaze = 11, Facing = 12, Interval = 13, Reuse = 14;

    [Fact]
    public void AnswersAsTheMacAssistantDid()
    {
        var stats = Replay("assist_session");
        Assert.True(stats.GazeLandings > 0 && stats.Warps > 0 && stats.ScrollSessions > 0);
    }

    [Fact]
    public void FollowsAsTheMacAssistantDid()
    {
        var stats = Replay("follow_session");
        Assert.True(stats.Follows >= 2);
    }

    private AssistStats Replay(string name)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Golden", name + ".json");
        Assert.True(new FileInfo(path).Length < 400_000, "a golden file stays under 400 KB");
        using var document = JsonDocument.Parse(File.ReadAllBytes(path));
        var file = document.RootElement;
        Assert.Equal(name, file.GetProperty("desk").GetString());

        var layout = new ScreenLayout(file.GetProperty("layout").EnumerateArray().Select(screen =>
        {
            var frame = screen.GetProperty("frame");
            return new ScreenInfo(
                screen.GetProperty("id").GetString()!, screen.GetProperty("name").GetString()!,
                new ScreenRect(Number(frame, "x"), Number(frame, "y"), Number(frame, "width"), Number(frame, "height")),
                screen.GetProperty("isMain").GetBoolean());
        }));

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

        var settings = LookLeapJson.DecodeSettings(file.GetProperty("settings").GetRawText());
        var profile = new CalibrationProfile(
            layout.Signature, file.GetProperty("cameraID").GetString()!, DateTimeOffset.UnixEpoch,
            fit.Model, fit.Quality);
        Assert.True(profile.IsPrecise);
        var assistant = new LookLeapAssistant(settings, profile);

        var steps = 0;
        foreach (var row in file.GetProperty("steps").EnumerateArray())
        {
            var time = row[Time].GetDouble();
            var where = $"{name}, step {steps} at {time} s";

            double? openness = IsNull(row[Openness]) ? null : row[Openness].GetDouble();
            var sample = IsNull(row[Features])
                ? null
                : new FaceSample(time, Numbers(row[Features]), eyeOpenness: openness);
            var cursor = new ScreenPoint(row[Cursor][0].GetDouble(), row[Cursor][1].GetDouble());
            var hand = IsNull(row[Hand])
                ? HandActivity.Idle
                : new HandActivity(
                    SecondsOrNever(row[Hand][0]), SecondsOrNever(row[Hand][1]), row[Hand][2].GetBoolean());

            var answer = assistant.Step(sample, time, new EngineContext(layout, cursor, hand));
            var engine = answer.Engine;

            if (IsNull(row[Jump]))
            {
                Assert.True(engine.Jump is null, $"{where}: jumped, the Mac held");
            }
            else
            {
                Assert.True(engine.Jump is not null, $"{where}: held ({engine.Hold}), the Mac jumped");
                var jump = engine.Jump!.Value;
                Assert.Equal(row[Jump][0].GetString(), jump.ScreenID);
                Assert.True(
                    row[Jump][1].GetDouble() == jump.Point.X && row[Jump][2].GetDouble() == jump.Point.Y,
                    $"{where}: jumped to {jump.Point}");
            }
            var hold = engine.Hold is { } reason ? LookLeapJson.Name(reason) : null;
            Assert.True(Text(row[Hold]) == hold, $"{where}: hold {hold}, the Mac {Text(row[Hold])}");
            Assert.True(Text(row[Status]) == LookLeapJson.Name(engine.Status), $"{where}: status {engine.Status}");

            if (IsNull(row[Warp]))
            {
                Assert.True(answer.Warp is null, $"{where}: warped to {answer.Warp}, the Mac did not");
            }
            else
            {
                Assert.True(
                    answer.Warp == new ScreenPoint(row[Warp][0].GetDouble(), row[Warp][1].GetDouble()),
                    $"{where}: warp {answer.Warp}, the Mac {row[Warp].GetRawText()}");
            }
            Close(row[Lines].GetDouble(), answer.ScrollLines, $"{where}: lines");
            Assert.True(row[Scrolling].GetBoolean() == answer.Scrolling, $"{where}: scrolling {answer.Scrolling}");

            if (IsNull(row[Gaze]))
            {
                Assert.True(answer.Gaze is null, $"{where}: a gaze estimate, the Mac had none");
            }
            else
            {
                Assert.True(answer.Gaze is not null, $"{where}: no gaze estimate");
                var gaze = answer.Gaze!;
                var recorded = row[Gaze];
                Assert.Equal(recorded[0].GetString(), gaze.ScreenID);
                Assert.True(
                    recorded[1].GetDouble() == gaze.Point.X && recorded[2].GetDouble() == gaze.Point.Y,
                    $"{where}: gaze point {gaze.Point}");
                Close(recorded[3].GetDouble(), gaze.U, $"{where}: u");
                Close(recorded[4].GetDouble(), gaze.V, $"{where}: v");
                Assert.True(recorded[5].GetBoolean() == gaze.Steady, $"{where}: steady {gaze.Steady}");
            }
            Assert.True(Text(row[Facing]) == answer.FacingScreenID, $"{where}: facing {answer.FacingScreenID}");
            Close(row[Interval].GetDouble(), answer.NextInterval, $"{where}: interval");
            Assert.True(row[Reuse].GetBoolean() == answer.AllowStillFrameReuse, $"{where}: reuse");
            steps += 1;
        }
        Assert.True(steps > 300);

        var end = file.GetProperty("end");
        Assert.Equal(LookLeapJson.DecodeJumpStats(end.GetProperty("stats").GetRawText()), assistant.Stats);
        Assert.Equal(
            LookLeapJson.DecodeAssistStats(end.GetProperty("assist").GetRawText()), assistant.AssistStats);

        output.WriteLine($"GOLDEN {name}: {steps} steps, {assistant.AssistStats}");
        return assistant.AssistStats;
    }

    private static void Close(double recorded, double own, string where) =>
        Assert.True(Math.Abs(recorded - own) <= Tolerance, $"{where}: {own}, the Mac {recorded}");

    private static bool IsNull(JsonElement json) => json.ValueKind == JsonValueKind.Null;

    private static string? Text(JsonElement json) => IsNull(json) ? null : json.GetString();

    private static double Number(JsonElement json, string key) => json.GetProperty(key).GetDouble();

    private static double[] Numbers(JsonElement json) => json.EnumerateArray().Select(value => value.GetDouble()).ToArray();

    private static double SecondsOrNever(JsonElement json) =>
        IsNull(json) ? double.PositiveInfinity : json.GetDouble();
}
