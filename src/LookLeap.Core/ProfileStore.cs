using System.Text;

namespace LookLeap.Core;

/// <summary>
/// Everything LookLeap keeps on disk: the settings and one calibration per
/// (camera, display arrangement). One small JSON file, no database.
/// </summary>
public sealed class StoredState : IEquatable<StoredState>
{
    public StoredState(LookLeapSettings? settings = null, IReadOnlyDictionary<string, CalibrationProfile>? profiles = null)
    {
        Settings = settings ?? new LookLeapSettings();
        Profiles = profiles is null ? new() : new Dictionary<string, CalibrationProfile>(profiles);
    }

    public LookLeapSettings Settings { get; set; }
    public Dictionary<string, CalibrationProfile> Profiles { get; }

    public CalibrationProfile? Profile(string layoutSignature, string cameraID) =>
        Profiles.GetValueOrDefault(CalibrationProfile.KeyFor(layoutSignature, cameraID));

    public void Save(CalibrationProfile profile)
    {
        Profiles[profile.Key] = profile;
    }

    public bool Equals(StoredState? other) =>
        other is not null && Settings == other.Settings && Profiles.Count == other.Profiles.Count
        && Profiles.All(pair => other.Profiles.TryGetValue(pair.Key, out var profile) && profile == pair.Value);

    public override bool Equals(object? obj) => Equals(obj as StoredState);
    public override int GetHashCode() => HashCode.Combine(Settings, Profiles.Count);
}

/// <summary>
/// Reads and writes <see cref="StoredState"/>. A missing or damaged file yields the
/// defaults instead of an error: the app must always start.
/// </summary>
public sealed class StateFile
{
    /// <param name="path">Where the file lives. The app passes <see cref="DefaultPath"/>.</param>
    public StateFile(string path)
    {
        Path = path;
    }

    public string Path { get; }

    /// <summary>
    /// The usual place on Windows: %APPDATA%\LookLeap\state.json, which is the
    /// user's own roaming settings folder and needs no administrator rights.
    /// </summary>
    public static string DefaultPath => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LookLeap", "state.json");

    public StoredState Load()
    {
        try
        {
            return LookLeapJson.DecodeStoredState(File.ReadAllText(Path, Encoding.UTF8));
        }
        catch (Exception)
        {
            // No file yet, a file cut short by a power failure, a file somebody
            // edited by hand: all of them mean "start with the defaults".
            return new StoredState();
        }
    }

    public void Save(StoredState state)
    {
        var text = LookLeapJson.Encode(state);
        var folder = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(Path));
        if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
        // Written beside the real file first and then moved over it, so a
        // crash half-way never leaves a half-written state file behind.
        var temporary = Path + ".tmp";
        File.WriteAllText(temporary, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        File.Move(temporary, Path, overwrite: true);
    }
}
