using LookLeap.Core;

namespace LookLeap.App;

// What the panel's controls do, the few windows that ask the user something,
// and the doors the automated end-to-end run comes in through.
internal sealed partial class AppCoordinator
{
    // Calibration

    /// <summary>What the "Calibrate…" button does.</summary>
    public void StartCalibration()
    {
        if (_calibration is not null) return;
        ClosePanel();
        if (_layout.Screens.Count < 2)
        {
            Alert(
                "LookLeap needs a second display",
                "With one display there is nowhere for the cursor to jump. Connect another display and choose Calibrate again.");
            return;
        }
        if (CameraPermission != PermissionState.Granted)
        {
            ExplainCameraPermission();
            return;
        }
        if (ResolvedCameraID is not { } cameraId)
        {
            Alert("No camera found", "Connect a camera, or pick one under Camera in the panel behind the eye in the tray.");
            return;
        }
        var controller = new CalibrationController(_layout, cameraId);
        controller.OnFinish = profile =>
        {
            _calibration = null;
            if (profile is not null)
            {
                _stored.Save(profile);
                Save();
            }
            RefreshProfile();
            _assistant.Reset();
            Reconsider();
        };
        _calibration = controller;
        // The camera is wanted now, calibrated or not.
        Reconsider();
        controller.Begin();
    }

    // Permissions

    /// <summary>
    /// Windows shows no prompt of its own for a desktop app; what blocks the
    /// camera is a switch in Settings (or an organisation's policy). This
    /// says so and offers the way there.
    /// </summary>
    private void ExplainCameraPermission()
    {
        if (_autotest is not null)
        {
            _autotest.Note("Windows is not letting LookLeap use the camera.");
            return;
        }
        ClosePanel();
        if (CameraPermission == PermissionState.Restricted)
        {
            // The user cannot change this; a button to Settings would lead nowhere.
            MessageDialog.Ask(
                Mood.Attention, "Your organisation has switched the camera off",
                "Camera access for apps is switched off by a policy on this PC, so LookLeap cannot use the camera. "
                + "Only your administrator can change that.\n\n"
                + "The camera is used only on this PC. No picture is saved or sent anywhere.",
                "OK");
            return;
        }
        var open = MessageDialog.Ask(
            Mood.Attention, "Windows is not letting LookLeap use the camera",
            "Open Settings > Privacy & security > Camera and switch on \"Camera access\" and "
            + "\"Let desktop apps access your camera\".\n\n"
            + "The camera is used only on this PC. No picture is saved or sent anywhere.",
            "Open Camera Settings", "Not Now");
        if (open) OpenCameraSettings();
    }

    public void OpenCameraSettings()
    {
        CameraPrivacy.OpenSettings();
        // The user is about to change something: look again soon instead of in ten seconds.
        _nextCameraAttempt = AppInfo.Now + 2;
    }

    // Live preview

    private bool IsPreviewOpen => _preview is { IsDisposed: false };

    public void ShowPreview()
    {
        ClosePanel();
        if (_preview is { IsDisposed: false } open)
        {
            open.Activate();
            return;
        }
        if (CameraPermission != PermissionState.Granted)
        {
            ExplainCameraPermission();
            return;
        }
        var preview = new LivePreviewForm(Cursor.Position);
        preview.FormClosed += (_, _) =>
        {
            if (ReferenceEquals(_preview, preview)) _preview = null;
            _camera.SetPreviewWanted(false);
            Reconsider();
        };
        _preview = preview;
        _camera.SetPreviewWanted(true);
        preview.ShowLines(["Starting the camera…"]);
        preview.Open();
        // The camera is wanted now, whatever else is the case.
        Reconsider();
    }

    public void ClosePreview()
    {
        if (_preview is { IsDisposed: false } preview) preview.Close();
    }

    // Small windows that tell or ask the user something

    private void Alert(string title, string text)
    {
        if (_autotest is not null)
        {
            // Nobody is there to press OK; the message goes into the report.
            _autotest.Note($"{title}: {text}");
            return;
        }
        ClosePanel();
        MessageDialog.Ask(Mood.Attention, title, text, "OK");
    }

    /// <summary>The welcome on the very first start: what LookLeap is, and the offer to calibrate.</summary>
    private void WelcomeIfNeeded()
    {
        if (_disposed || _stored.Profiles.Count > 0 || LocalFlags.Welcomed) return;
        LocalFlags.Welcomed = true;
        var twoDisplays = _layout.Screens.Count >= 2;
        var calibrate = MessageDialog.Ask(
            Mood.Following, "Welcome to LookLeap",
            "Look at another display and your cursor is already there.\n\n"
            + "LookLeap lives in the tray next to the clock (the eye icon). It watches through your camera, "
            + "entirely on this PC: no picture is saved or sent anywhere.\n\n"
            + "First it needs about twenty seconds per display to learn where your screens are.",
            twoDisplays ? "Calibrate Now" : "OK", twoDisplays ? "Later" : null);
        if (calibrate && twoDisplays) StartCalibration();
    }

    public void ConfirmAndInstall(ReleaseInfo release)
    {
        ClosePanel();
        var version = $"{release.Version.Major}.{release.Version.Minor}.{release.Version.Patch}";
        var notes = release.Notes.Trim();
        if (notes.Length > 600) notes = notes[..600] + "…";
        var install = MessageDialog.Ask(
            Mood.Following, $"Update LookLeap to {version}?",
            (notes.Length == 0 ? "" : notes + "\n\n")
            + "LookLeap will download the new version from GitHub, check it, replace itself and restart. "
            + "Your settings and calibration are kept.",
            "Update and Restart", "Not Now");
        if (install) Updater.Install(release);
    }

    // What the panel's controls do

    /// <param name="pinned">Keep the panel open when another window takes the focus (developer switches only).</param>
    public void ShowPanel(bool pinned = false) => _tray?.ShowPanel(pinned);

    public void ClosePanel() => _tray?.ClosePanel();

    /// <summary>
    /// The program was started a second time: show the running copy's panel.
    /// A question that is waiting for an answer comes first, and a
    /// calibration in progress is left alone.
    /// </summary>
    public void ShowPanelOnRequest()
    {
        if (_disposed || _calibration is not null) return;
        if (MessageDialog.BringOpenDialogToFront()) return;
        ShowPanel();
    }

    /// <summary>The big switch in the panel's header.</summary>
    public void SetEnabled(bool on)
    {
        if (on != Settings.Enabled) Toggle();
    }

    public void SetStartAtSignIn(bool on)
    {
        try
        {
            StartupEntry.Set(on);
        }
        catch (Exception error)
        {
            Alert("\"Start when I sign in\" could not be changed", error.Message);
        }
        RefreshUi();
    }

    /// <summary>The footer's "Check for Updates" button.</summary>
    public void CheckForUpdatesNow() => Updater.Check();

    /// <summary>Ends the app: saves what is unsaved and stops the message loop.</summary>
    public void Quit()
    {
        PrepareToQuit();
        _exit();
    }

    // For the automated end-to-end run

    internal ScreenLayout CurrentLayout => _layout;
    internal CalibrationController? ActiveCalibration => _calibration;
    internal bool IsPanelShown => _tray?.IsPanelShown ?? false;
    internal PanelForm? Panel => _tray?.Panel;
    internal Control? PreviewView => _preview is { IsDisposed: false } preview ? preview : null;
    internal int AnalysedFrames => _camera.FrameCounts.Analysed;
    internal double AnalysisMilliseconds => _camera.AnalysisMilliseconds;
    internal bool IsCameraRunning => _camera.IsRunning;
    internal Pill ScrollPill => _scrollPill;
    internal bool IsScrolling => _scrolling;
}
