namespace LookLeap.App;

/// <summary>
/// The developer switches in force for this run (see <see cref="LaunchOptions"/>).
/// Set once, before the app starts, and only read afterwards.
/// </summary>
internal static class TestMode
{
    public static LaunchOptions Options { get; private set; } = new();
    /// <summary>The script that goes with the recorded footage (--replay).</summary>
    public static Scenario? Scenario { get; private set; }
    /// <summary>The state file an automated run uses instead of the user's own.</summary>
    public static string? StateFilePath { get; private set; }
    private static string? _temporaryFolder;

    /// <summary>
    /// Puts the switches into force. Returns what is wrong in words when the
    /// run cannot go ahead (a bad command line, footage that cannot be read,
    /// a results folder that cannot be made), null when all is well.
    /// </summary>
    public static string? Activate(LaunchOptions launch)
    {
        if (launch.Problems.Count > 0) return launch.Problems[0];
        Scenario? loaded = null;
        if (launch.ReplayFolder is { } clips)
        {
            try
            {
                loaded = Scenario.Load(Path.Combine(clips, "scenario.json"));
            }
            catch (Scenario.LoadException error)
            {
                return error.Message;
            }
        }
        string? state = null;
        string? temporary = null;
        if (launch.AutotestFolder is { } results)
        {
            try
            {
                Directory.CreateDirectory(results);
            }
            catch (Exception error)
            {
                return $"the results folder {results} could not be made: {error.Message}";
            }
            // A fresh file in a fresh folder: the run starts from nothing and
            // the user's own settings and calibrations are never read or written.
            temporary = Path.Combine(Path.GetTempPath(), "lookleap-autotest-" + Guid.NewGuid().ToString("N"));
            state = Path.Combine(temporary, "state.json");
        }
        Options = launch;
        Scenario = loaded;
        StateFilePath = state;
        _temporaryFolder = temporary;
        return null;
    }

    /// <summary>Removes the automated run's temporary state file again.</summary>
    public static void RemoveTemporaryState()
    {
        if (_temporaryFolder is null) return;
        try
        {
            if (Directory.Exists(_temporaryFolder)) Directory.Delete(_temporaryFolder, recursive: true);
        }
        catch (Exception)
        {
            // A leftover in the temporary folder harms nobody.
        }
    }
}
