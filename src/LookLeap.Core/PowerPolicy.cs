namespace LookLeap.Core;

/// <summary>
/// Decides whether the camera should be running at all. The camera, not the
/// arithmetic, is what costs battery, so it is switched off whenever watching
/// could not lead to a cursor jump.
/// </summary>
/// <param name="Enabled">The master switch in the menu.</param>
/// <param name="Calibrated">A calibration exists for the current displays and camera.</param>
/// <param name="SessionActive">False while the screen is locked, asleep or showing the sign-in screen.</param>
/// <param name="NeedsLiveVideo">The calibration window or the live preview is open.</param>
/// <param name="SecondsSinceFace">Seconds since the camera last saw a face.</param>
/// <param name="SecondsSinceInput">Seconds since the user last touched the keyboard or the mouse.</param>
public sealed record PowerInputs(
    bool Enabled, int ScreenCount, bool Calibrated, bool SessionActive = true,
    bool NeedsLiveVideo = false, bool OnBattery = false, bool PauseOnBattery = false,
    double SecondsSinceFace = 0, double SecondsSinceInput = 0);

public enum CameraOffReason
{
    SwitchedOff,
    Locked,
    SingleScreen,
    NeedsCalibration,
    OnBattery,
    NobodyThere,
}

/// <summary>Either "on", or "off" with the reason.</summary>
public readonly record struct CameraDemand
{
    private CameraDemand(CameraOffReason? offReason)
    {
        OffReason = offReason;
    }

    /// <summary>Why the camera should be off; null when it should be on.</summary>
    public CameraOffReason? OffReason { get; }
    public bool IsOn => OffReason is null;

    public static readonly CameraDemand On = new(null);
    public static CameraDemand Off(CameraOffReason reason) => new(reason);
}

public static class PowerPolicy
{
    /// <summary>With no face in view for this long, and no input either, the user has left.</summary>
    public const double AbsenceTimeout = 60;
    /// <summary>Any input more recent than this means the user is at the desk.</summary>
    public const double InputRecent = 5;

    public static CameraDemand Decide(PowerInputs i)
    {
        if (!i.SessionActive) return CameraDemand.Off(CameraOffReason.Locked);
        if (i.NeedsLiveVideo) return CameraDemand.On;
        if (!i.Enabled) return CameraDemand.Off(CameraOffReason.SwitchedOff);
        if (i.ScreenCount < 2) return CameraDemand.Off(CameraOffReason.SingleScreen);
        if (!i.Calibrated) return CameraDemand.Off(CameraOffReason.NeedsCalibration);
        if (i.PauseOnBattery && i.OnBattery) return CameraDemand.Off(CameraOffReason.OnBattery);
        if (i.SecondsSinceFace > AbsenceTimeout && i.SecondsSinceInput > InputRecent)
        {
            return CameraDemand.Off(CameraOffReason.NobodyThere);
        }
        return CameraDemand.On;
    }
}
