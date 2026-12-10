using System.Reflection;
using LookLeap.Core;

namespace LookLeap.App;

/// <summary>Fixed facts about this app.</summary>
internal static class AppInfo
{
    public const string Name = "LookLeap";

    /// <summary>Where releases are published and where the update check looks.</summary>
    public static readonly UpdateSource Updates = new("jatsrahul", "lookleap-windows", "LookLeap");

    /// <summary>
    /// The version the program was built with (the top-level VERSION file),
    /// or 0.0.0 if that cannot be read.
    /// </summary>
    public static SemanticVersion Version { get; } = ReadVersion();

    private static SemanticVersion ReadVersion()
    {
        var text = typeof(AppInfo).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        return (text is null ? null : SemanticVersion.Parse(text)) ?? new SemanticVersion(0, 0, 0);
    }

    /// <summary>"0.2.0": the three numbers, as shown to the user and used in file names.</summary>
    public static string VersionText => $"{Version.Major}.{Version.Minor}.{Version.Patch}";

    /// <summary>The folder LookLeap.exe lies in.</summary>
    public static string ProgramFolder => AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);

    /// <summary>The program file itself, as Windows started it.</summary>
    public static string ProgramPath => Environment.ProcessPath ?? Path.Combine(ProgramFolder, "LookLeap.exe");

    /// <summary>Monotonic seconds; the clock for frames, dwell times and cooldowns.</summary>
    public static double Now => Clock.Now;

    /// <summary>"Windows 11 (build 26100)", for reports.</summary>
    public static string SystemDescription
    {
        get
        {
            var version = Environment.OSVersion.Version;
            // Windows 11 still calls itself version 10.0; the build number tells them apart.
            var name = version.Build >= 22000 ? "Windows 11" : "Windows 10";
            return $"{name} (build {version.Build}), .NET {Environment.Version}";
        }
    }
}
