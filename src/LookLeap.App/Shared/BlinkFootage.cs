using System.Text.Json;

namespace LookLeap.App;

/// <summary>
/// The recorded blink footage in tests/Fixtures/blink and what is known about
/// it (truth.json). The automated end-to-end run and the unit tests read it
/// through this type.
/// </summary>
internal sealed class BlinkFootage
{
    /// <summary>
    /// How many times in a row each picture is shown when a clip has to pass
    /// for a deliberate double blink: the clips show quick blinks, and scroll
    /// mode starts only on held ones.
    /// </summary>
    public const int DeliberateHold = 3;

    public sealed record Clip(string Name, int From, int To, IReadOnlyList<(int First, int Last)> Open);

    public string Folder { get; }
    public double FramesPerSecond { get; }
    public IReadOnlyDictionary<string, Clip> Clips { get; }

    private BlinkFootage(string folder, double framesPerSecond, IReadOnlyDictionary<string, Clip> clips)
    {
        Folder = folder;
        FramesPerSecond = framesPerSecond;
        Clips = clips;
    }

    /// <summary>Reads truth.json in <paramref name="folder"/>; null when there is none or it cannot be used.</summary>
    public static BlinkFootage? Load(string folder)
    {
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "truth.json")));
            var json = document.RootElement;
            var clips = new Dictionary<string, Clip>();
            foreach (var entry in json.GetProperty("clips").EnumerateObject())
            {
                var from = entry.Value.GetProperty("from").GetInt32();
                var to = entry.Value.GetProperty("to").GetInt32();
                if (from < 1 || to < from) return null;
                var open = entry.Value.GetProperty("open").EnumerateArray()
                    .Select(range => (range[0].GetInt32(), range[1].GetInt32())).ToArray();
                clips[entry.Name] = new Clip(entry.Name, from, to, open);
            }
            var rate = json.GetProperty("framesPerSecond").GetDouble();
            return clips.Count > 0 ? new BlinkFootage(folder, rate > 0 ? rate : 24, clips) : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    public string FramePath(string clip, int number) => Scenario.FramePath(Folder, clip, number);
}
