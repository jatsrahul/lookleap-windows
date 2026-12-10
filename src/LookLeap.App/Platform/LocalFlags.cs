using System.Globalization;
using Microsoft.Win32;

namespace LookLeap.App;

/// <summary>
/// Two small facts that are about this PC rather than about the user's
/// settings: whether the welcome window has been shown, and when the last
/// update check was. Kept under the user's own registry key
/// (HKEY_CURRENT_USER\Software\LookLeap), which the uninstaller removes.
/// An automated run neither reads nor writes them.
/// </summary>
internal static class LocalFlags
{
    private const string Key = @"Software\" + AppInfo.Name;

    public static bool Welcomed
    {
        get => Read("Welcomed") == "1";
        set => Write("Welcomed", value ? "1" : "0");
    }

    public static DateTimeOffset? LastUpdateCheck
    {
        get => DateTimeOffset.TryParse(
            Read("LastUpdateCheck"), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var when)
            ? when
            : null;
        set => Write("LastUpdateCheck", value?.ToString("o", CultureInfo.InvariantCulture) ?? "");
    }

    private static string? Read(string name)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(Key);
            return key?.GetValue(name) as string;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static void Write(string name, string value)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(Key, writable: true);
            key.SetValue(name, value, RegistryValueKind.String);
        }
        catch (Exception)
        {
            // Not remembered, then: the welcome may show once more, the check may run once more.
        }
    }
}
