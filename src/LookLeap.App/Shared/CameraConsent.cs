namespace LookLeap.App;

/// <summary>Whether the app may use the camera, as the panel shows it.</summary>
internal enum PermissionState
{
    /// <summary>Nothing stands in the way.</summary>
    Granted,
    /// <summary>The user's privacy switches (or Windows' answer when the camera was opened) say no.</summary>
    Denied,
    /// <summary>The organisation has switched the camera off; the user cannot change it.</summary>
    Restricted,
}

/// <summary>
/// Reads Windows' camera privacy switches the way they are stored, so the app
/// can say "Needs permission to use the camera" before it has even tried to
/// open one, and can tell "you switched it off" from "your organisation did".
///
/// Windows shows no per-app prompt for desktop apps today; they are governed
/// by three switches on Settings > Privacy &amp; security > Camera and by one
/// policy. The values are looked up through a function, so this logic is
/// tested against recorded states on any machine.
/// </summary>
internal static class CameraConsent
{
    public const string ConsentKey = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\webcam";
    public const string DesktopAppsKey = ConsentKey + @"\NonPackaged";
    public const string PolicyKey = @"Software\Policies\Microsoft\Windows\AppPrivacy";
    public const string PolicyValue = "LetAppsAccessCamera";

    /// <summary>Looks a registry value up as text; null when the key or the value does not exist.</summary>
    /// <param name="machine">True for the whole PC (HKEY_LOCAL_MACHINE), false for this user.</param>
    public delegate string? Lookup(bool machine, string key, string name);

    /// <summary>
    /// The state the switches describe. <paramref name="programPath"/> is this
    /// program's own file; newer Windows builds keep an answer per desktop app.
    /// </summary>
    public static PermissionState Evaluate(Lookup lookup, string? programPath = null)
    {
        // "Force deny" set by an administrator: nothing the user can do.
        if (lookup(true, PolicyKey, PolicyValue) == "2") return PermissionState.Restricted;
        // "Camera access" for the whole device.
        if (IsDeny(lookup(true, ConsentKey, "Value"))) return PermissionState.Denied;
        // "Let apps access your camera" for this user.
        if (IsDeny(lookup(false, ConsentKey, "Value"))) return PermissionState.Denied;
        // "Let desktop apps access your camera".
        if (IsDeny(lookup(false, DesktopAppsKey, "Value"))) return PermissionState.Denied;
        // An answer for this very program, where Windows keeps one.
        if (programPath is not null
            && IsDeny(lookup(false, DesktopAppsKey + @"\" + programPath.Replace('\\', '#'), "Value")))
        {
            return PermissionState.Denied;
        }
        return PermissionState.Granted;
    }

    private static bool IsDeny(string? value) => string.Equals(value, "Deny", StringComparison.OrdinalIgnoreCase);
}
