using LookLeap.App;
using StbImageSharp;

namespace LookLeap.ScenarioTests;

/// <summary>A picture the way the camera delivers it: BGRA, rows from top to bottom.</summary>
internal sealed record Picture(byte[] Bgra, int Width, int Height)
{
    public int Stride => Width * 4;

    public static Picture Read(string path)
    {
        ImageResult image = ImageResult.FromMemory(File.ReadAllBytes(path), ColorComponents.RedGreenBlueAlpha);
        byte[] bgra = image.Data;
        for (int i = 0; i < bgra.Length; i += 4)
        {
            (bgra[i], bgra[i + 2]) = (bgra[i + 2], bgra[i]);
        }
        return new Picture(bgra, image.Width, image.Height);
    }
}

/// <summary>The clips folder that travels with the test program, and the script that goes with it.</summary>
internal static class Footage
{
    public static string Folder => Path.Combine(AppContext.BaseDirectory, "Fixtures", "clips");

    public static Scenario Script() => Scenario.Load(Path.Combine(Folder, "scenario.json"));

    private static readonly Dictionary<string, Picture> Cache = new();

    /// <summary>One frame of a clip, decoded once.</summary>
    public static Picture Frame(string clip, int number)
    {
        string path = Scenario.FramePath(Folder, clip, number);
        lock (Cache)
        {
            if (!Cache.TryGetValue(path, out Picture? picture))
            {
                picture = Picture.Read(path);
                Cache[path] = picture;
            }
            return picture;
        }
    }
}
