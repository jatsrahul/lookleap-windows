using Microsoft.Win32;

namespace LookLeap.App;

/// <summary>
/// "Start when I sign in": one value under the user's own Run key, which
/// Windows reads at sign-in. It needs no administrator rights, and the
/// installer's optional task writes the very same value.
/// </summary>
internal static class StartupEntry
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    /// <summary>Where Windows notes that the user switched an entry off under Task Manager > Startup apps.</summary>
    private const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private const string ValueName = AppInfo.Name;

    private static string Command => "\"" + AppInfo.ProgramPath + "\"";

    /// <summary>True when Windows will start this very program at sign-in.</summary>
    public static bool IsEnabled
    {
        get
        {
            try
            {
                using var run = Registry.CurrentUser.OpenSubKey(RunKey);
                if (run?.GetValue(ValueName) is not string command) return false;
                // An entry that points at another copy (an old folder) is not this program's.
                if (!command.Trim().Trim('"').Equals(AppInfo.ProgramPath, StringComparison.OrdinalIgnoreCase)) return false;
                using var approved = Registry.CurrentUser.OpenSubKey(ApprovedKey);
                // The first byte is even while the entry is enabled, odd once the user disabled it.
                if (approved?.GetValue(ValueName) is byte[] { Length: > 0 } state && (state[0] & 1) == 1) return false;
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }

    /// <summary>Adds or removes the entry. Throws when the registry refuses.</summary>
    public static void Set(bool enabled)
    {
        using var run = Registry.CurrentUser.CreateSubKey(RunKey, writable: true);
        if (enabled)
        {
            run.SetValue(ValueName, Command, RegistryValueKind.String);
            // Forget an earlier "disabled" from Task Manager, or the switch would not take.
            using var approved = Registry.CurrentUser.OpenSubKey(ApprovedKey, writable: true);
            approved?.DeleteValue(ValueName, throwOnMissingValue: false);
        }
        else
        {
            run.DeleteValue(ValueName, throwOnMissingValue: false);
        }
    }
}
