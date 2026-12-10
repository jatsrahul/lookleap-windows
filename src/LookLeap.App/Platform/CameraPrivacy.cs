using System.Diagnostics;
using Microsoft.Win32;

namespace LookLeap.App;

/// <summary>
/// Windows' camera privacy switches, as they stand right now, and the way to
/// the Settings page that holds them. The rules are in <see cref="CameraConsent"/>;
/// this class only fetches the values.
/// </summary>
internal static class CameraPrivacy
{
    /// <summary>The address of Settings > Privacy &amp; security > Camera, as Microsoft documents it.</summary>
    public const string SettingsAddress = "ms-settings:privacy-webcam";

    /// <summary>What the privacy switches say. They are a handful of registry values; reading them is cheap.</summary>
    public static PermissionState Current => CameraConsent.Evaluate(Lookup, AppInfo.ProgramPath);

    private static string? Lookup(bool machine, string key, string name)
    {
        try
        {
            using var opened = (machine ? Registry.LocalMachine : Registry.CurrentUser).OpenSubKey(key);
            return opened?.GetValue(name) switch
            {
                string text => text,
                int number => number.ToString(System.Globalization.CultureInfo.InvariantCulture),
                _ => null,
            };
        }
        catch (Exception)
        {
            // A key that cannot be read says nothing either way.
            return null;
        }
    }

    /// <summary>Opens the camera page of Windows Settings. Returns false when Windows would not.</summary>
    public static bool OpenSettings()
    {
        try
        {
            using var started = Process.Start(new ProcessStartInfo(SettingsAddress) { UseShellExecute = true });
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
