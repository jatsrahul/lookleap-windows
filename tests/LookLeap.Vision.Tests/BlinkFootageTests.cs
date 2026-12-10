using System.Globalization;
using System.Text.Json;
using StbImageSharp;
using Xunit;
using Xunit.Abstractions;

namespace LookLeap.Vision.Tests;

/// <summary>
/// "Scroll with a double blink" needs one thing from the face analysis: a number
/// that is clearly lower while the eyes are shut than while they are open, with
/// and without glasses. These tests read two short clips of people blinking and
/// compare the readings with what a person sees in the pictures (truth.json).
/// </summary>
public class BlinkFootageTests(ITestOutputHelper output)
{
    private static readonly string Folder = Path.Combine(AppContext.BaseDirectory, "Fixtures", "blink");

    private sealed record Clip(int From, int To, int[][] Closed, int[][] Open);

    private static Clip Read(string name)
    {
        using JsonDocument document = JsonDocument.Parse(File.ReadAllText(Path.Combine(Folder, "truth.json")));
        JsonElement clip = document.RootElement.GetProperty("clips").GetProperty(name);
        int[][] Ranges(string key) => clip.GetProperty(key).EnumerateArray()
            .Select(range => new[] { range[0].GetInt32(), range[1].GetInt32() }).ToArray();
        return new Clip(clip.GetProperty("from").GetInt32(), clip.GetProperty("to").GetInt32(), Ranges("closed"), Ranges("open"));
    }

    private static Dictionary<int, double?> Measure(string name, Clip clip)
    {
        var readings = new Dictionary<int, double?>();
        using var analyzer = new FaceAnalyzer();
        for (int number = clip.From; number <= clip.To; number++)
        {
            string path = Path.Combine(Folder, name, $"f{number:000}.jpg");
            ImageResult image = ImageResult.FromMemory(File.ReadAllBytes(path), ColorComponents.RedGreenBlueAlpha);
            byte[] bgra = (byte[])image.Data.Clone();
            for (int i = 0; i < bgra.Length; i += 4) (bgra[i], bgra[i + 2]) = (bgra[i + 2], bgra[i]);
            readings[number] = analyzer.Analyze(bgra, image.Width, image.Height, image.Width * 4)?.EyeOpenness;
        }
        return readings;
    }

    private static List<double> In(Dictionary<int, double?> readings, int[][] ranges)
    {
        var values = new List<double>();
        foreach (int[] range in ranges)
        {
            for (int number = range[0]; number <= range[1]; number++)
            {
                if (readings[number] is { } value) values.Add(value);
            }
        }
        return values;
    }

    [Theory]
    [InlineData("plain")]
    [InlineData("glasses")]
    public void ClosedEyesReadClearlyLowerThanOpenEyes(string name)
    {
        Clip clip = Read(name);
        Dictionary<int, double?> readings = Measure(name, clip);

        int measured = readings.Values.Count(value => value is not null);
        List<double> open = In(readings, clip.Open), closed = In(readings, clip.Closed);
        output.WriteLine(string.Format(
            CultureInfo.InvariantCulture,
            "BLINK {0}: frames={1} measured={2} open min={3:F3} mean={4:F3} | closed max={5:F3} mean={6:F3}",
            name, readings.Count, measured, open.Min(), open.Average(), closed.Max(), closed.Average()));
        output.WriteLine("BLINK " + name + " trace: " + string.Join(" ", Enumerable.Range(clip.From, clip.To - clip.From + 1)
            .Select(number => readings[number] is { } value ? value.ToString("F2", CultureInfo.InvariantCulture) : "nil")));

        Assert.Equal(readings.Count, measured);
        // Every plainly closed frame reads below half of the lowest plainly open one.
        Assert.True(closed.Max() < 0.5 * open.Min(),
            $"closed eyes read up to {closed.Max():F3}, open eyes down to {open.Min():F3}");
    }

    [Fact]
    public void OpenEyesInTheStillPicturesGiveASensibleReading()
    {
        using var analyzer = new FaceAnalyzer();
        foreach (string name in Pictures.All)
        {
            Frame frame = Pictures.Load(name);
            FaceMeasurement? measurement = analyzer.Analyze(frame.Bgra, frame.Width, frame.Height, frame.Stride);
            Assert.NotNull(measurement);
            double? openness = measurement.Value.EyeOpenness;
            output.WriteLine(string.Format(CultureInfo.InvariantCulture, "BLINK still {0}: openness={1:F3}", name, openness));
            Assert.NotNull(openness);
            // Open eyes, whichever way the head is turned.
            Assert.InRange(openness.Value, 0.15, 0.6);
        }
    }
}
