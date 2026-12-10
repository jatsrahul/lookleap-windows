using System.Globalization;
using System.Text.Json;
using LookLeap.Core;

namespace LookLeap.App;

/// <summary>
/// The script that goes with the recorded footage in tests/Fixtures/clips
/// (scenario.json): which stretch of which clip stands for "looking at
/// screen 1 / screen 2" during calibration, and an ordered list of steps with
/// what the cursor must do in each.
///
/// The automated end-to-end run (--autotest) and the scenario unit test both
/// read the script through this type, so the two can never disagree about
/// which frames a step plays or what counts as a pass. Nothing in here
/// touches the screen, the camera or the cursor, which is why the same file
/// is compiled into the test project that runs on Linux.
/// </summary>
internal sealed class Scenario
{
    /// <summary>Frames From...To of one clip, optionally followed by RepeatLast extra frames.</summary>
    public readonly record struct Stretch(string Clip, int From, int To, int RepeatLast = 0);

    public enum ExpectationKind
    {
        /// <summary>By the end of the step the cursor is on this screen, and every jump went there.</summary>
        Screen,
        /// <summary>No jump during the step.</summary>
        Stay,
        /// <summary>Anything goes; the step is only reported.</summary>
        Any,
    }

    /// <summary>What the cursor must do during a step.</summary>
    public readonly record struct Expectation(ExpectationKind Kind, int ScreenNumber = 0)
    {
        public static Expectation OnScreen(int number) => new(ExpectationKind.Screen, number);
        public static readonly Expectation Stay = new(ExpectationKind.Stay);
        public static readonly Expectation Any = new(ExpectationKind.Any);

        /// <summary>The way the expectation is written in reports: "1", "2", "stay", "any".</summary>
        public string Text => Kind switch
        {
            ExpectationKind.Screen => ScreenNumber.ToString(CultureInfo.InvariantCulture),
            ExpectationKind.Stay => "stay",
            _ => "any",
        };

        public bool IsJudged => Kind != ExpectationKind.Any;
    }

    public sealed record Step(string Name, Stretch Stretch, Expectation Expect);

    /// <summary>One cursor jump during a step.</summary>
    /// <param name="Seconds">Seconds from the first frame of the step to the jump.</param>
    /// <param name="Screen">The screen the cursor was sent to (1 = leftmost; 0 when unknown).</param>
    public readonly record struct Jump(double Seconds, int Screen);

    /// <summary>The script cannot be used; the message says why.</summary>
    public sealed class LoadException(string message) : Exception(message);

    public Scenario(double framesPerSecond, IReadOnlyDictionary<int, Stretch> calibration, IReadOnlyList<Step> steps)
    {
        FramesPerSecond = framesPerSecond;
        Calibration = calibration;
        Steps = steps;
    }

    public double FramesPerSecond { get; }
    /// <summary>Calibration footage by screen number (1 = leftmost display).</summary>
    public IReadOnlyDictionary<int, Stretch> Calibration { get; }
    public IReadOnlyList<Step> Steps { get; }

    // Reading scenario.json

    public static Scenario Load(string path)
    {
        string text;
        try
        {
            text = File.ReadAllText(path);
        }
        catch (Exception error)
        {
            throw new LoadException($"{path} could not be read: {error.Message}");
        }
        return Parse(text);
    }

    public static Scenario Parse(string text)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(text);
        }
        catch (JsonException)
        {
            throw new LoadException("scenario.json is not a JSON object");
        }
        using (document)
        {
            var json = document.RootElement;
            if (json.ValueKind != JsonValueKind.Object) throw new LoadException("scenario.json is not a JSON object");

            var calibration = new Dictionary<int, Stretch>();
            if (json.TryGetProperty("calibration", out var entries) && entries.ValueKind == JsonValueKind.Object)
            {
                foreach (var entry in entries.EnumerateObject())
                {
                    if (!int.TryParse(entry.Name, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
                        || ReadStretch(entry.Value) is not { } stretch)
                    {
                        throw new LoadException($"scenario.json: the calibration entry \"{entry.Name}\" cannot be read");
                    }
                    calibration[number] = stretch;
                }
            }

            var steps = new List<Step>();
            if (json.TryGetProperty("steps", out var list) && list.ValueKind == JsonValueKind.Array)
            {
                var index = 0;
                foreach (var entry in list.EnumerateArray())
                {
                    index++;
                    if (entry.ValueKind != JsonValueKind.Object || ReadStretch(entry) is not { } stretch
                        || !entry.TryGetProperty("expect", out var expect) || ReadExpectation(expect) is not { } wanted)
                    {
                        throw new LoadException($"scenario.json: step {index} cannot be read");
                    }
                    var name = entry.TryGetProperty("name", out var given) && given.ValueKind == JsonValueKind.String
                        ? given.GetString() ?? $"step {index}"
                        : $"step {index}";
                    steps.Add(new Step(name, stretch, wanted));
                }
            }
            if (steps.Count == 0) throw new LoadException("scenario.json has no steps");

            var rate = json.TryGetProperty("framesPerSecond", out var value) && value.ValueKind == JsonValueKind.Number
                ? value.GetDouble()
                : 10;
            return new Scenario(rate > 0 ? rate : 10, calibration, steps);
        }
    }

    /// <summary>A whole number, however the file wrote it (7 or 7.0).</summary>
    private static int? WholeNumber(JsonElement json, string key)
    {
        if (!json.TryGetProperty(key, out var value) || value.ValueKind != JsonValueKind.Number) return null;
        var number = value.GetDouble();
        if (number != Math.Floor(number) || Math.Abs(number) >= 1_000_000) return null;
        return (int)number;
    }

    private static Stretch? ReadStretch(JsonElement entry)
    {
        if (entry.ValueKind != JsonValueKind.Object) return null;
        if (!entry.TryGetProperty("clip", out var clip) || clip.ValueKind != JsonValueKind.String) return null;
        var name = clip.GetString();
        if (string.IsNullOrEmpty(name)) return null;
        if (WholeNumber(entry, "from") is not { } from || WholeNumber(entry, "to") is not { } to) return null;
        if (from < 1 || to < from) return null;
        var extra = WholeNumber(entry, "repeatLast") ?? 0;
        return new Stretch(name, from, to, Math.Max(extra, 0));
    }

    private static Expectation? ReadExpectation(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.String)
        {
            var word = value.GetString();
            if (word == "stay") return Expectation.Stay;
            if (word == "any") return Expectation.Any;
            if (int.TryParse(word, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number >= 1)
            {
                return Expectation.OnScreen(number);
            }
            return null;
        }
        if (value.ValueKind == JsonValueKind.Number)
        {
            var number = value.GetDouble();
            if (number >= 1 && number == Math.Floor(number) && number < 1_000_000) return Expectation.OnScreen((int)number);
        }
        return null;
    }

    // Frames

    /// <summary>How many of the last frames of a range are cycled for RepeatLast.</summary>
    public const int RepeatWindow = 6;

    /// <summary>
    /// The frame numbers a stretch plays, in order: From...To, then RepeatLast
    /// more made by going round the last six frames of the range (or the whole
    /// range when it is shorter than six).
    /// </summary>
    public static IReadOnlyList<int> FrameNumbers(Stretch stretch)
    {
        var numbers = new List<int>();
        if (stretch.To < stretch.From) return numbers;
        for (var number = stretch.From; number <= stretch.To; number++) numbers.Add(number);
        var tail = numbers.Skip(Math.Max(0, numbers.Count - RepeatWindow)).ToArray();
        for (var extra = 0; extra < stretch.RepeatLast && tail.Length > 0; extra++)
        {
            numbers.Add(tail[extra % tail.Length]);
        }
        return numbers;
    }

    /// <summary>&lt;folder&gt;/&lt;clip&gt;/fNNN.jpg</summary>
    public static string FramePath(string folder, string clip, int number) =>
        Path.Combine(folder, clip, "f" + number.ToString("000", CultureInfo.InvariantCulture) + ".jpg");

    public static IReadOnlyList<string> FramePaths(Stretch stretch, string folder) =>
        FrameNumbers(stretch).Select(number => FramePath(folder, stretch.Clip, number)).ToArray();

    /// <summary>
    /// Splits <paramref name="count"/> things into <paramref name="parts"/> consecutive
    /// shares of as equal a size as possible; returns the indices in each share.
    /// Used to hand a calibration stretch out evenly among the dots of one screen.
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<int>> Shares(int count, int parts)
    {
        var result = new List<IReadOnlyList<int>>();
        for (var part = 0; part < parts; part++)
        {
            var start = part * count / parts;
            var end = (part + 1) * count / parts;
            result.Add(start < end ? Enumerable.Range(start, end - start).ToArray() : []);
        }
        return result;
    }

    // Screens

    /// <summary>
    /// The scenario numbers screens from 1, left to right (then top to
    /// bottom): the same order in which calibration walks across the desk.
    /// </summary>
    public static IReadOnlyList<string> ScreenIDs(ScreenLayout layout) =>
        layout.Screens.OrderBy(s => s.Frame.X).ThenBy(s => s.Frame.Y).Select(s => s.Id).ToArray();

    /// <summary>The scenario's number for a screen, or null when the screen is unknown.</summary>
    public static int? ScreenNumber(string? id, ScreenLayout layout)
    {
        if (id is null) return null;
        var ids = ScreenIDs(layout);
        for (var index = 0; index < ids.Count; index++)
        {
            if (ids[index] == id) return index + 1;
        }
        return null;
    }

    // Judging

    /// <summary>
    /// Whether a step went as the scenario says. <paramref name="jumps"/> are the
    /// screens the cursor was sent to during the step, in order;
    /// <paramref name="endScreen"/> is where the cursor was when the step ended.
    /// </summary>
    public static bool Passes(Expectation expect, IReadOnlyList<int> jumps, int? endScreen) => expect.Kind switch
    {
        ExpectationKind.Any => true,
        ExpectationKind.Stay => jumps.Count == 0,
        _ => endScreen == expect.ScreenNumber && jumps.All(screen => screen == expect.ScreenNumber),
    };

    /// <summary>
    /// One line per step, the same in the unit test's output and in the
    /// end-to-end run's summary:
    /// SCENARIO &lt;step name&gt;: expect=&lt;...&gt; jumps=&lt;list&gt; end=&lt;screen&gt; PASS|FAIL
    /// </summary>
    public static string Line(string name, Expectation expect, IReadOnlyList<Jump> jumps, int? endScreen, bool passed)
    {
        var list = string.Join(", ", jumps.Select(jump =>
            string.Create(CultureInfo.InvariantCulture, $"{jump.Screen}@{jump.Seconds:0.0}s")));
        var end = endScreen?.ToString(CultureInfo.InvariantCulture) ?? "?";
        return $"SCENARIO {name}: expect={expect.Text} jumps=[{list}] end={end} " + (passed ? "PASS" : "FAIL");
    }
}
