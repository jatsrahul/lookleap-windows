using System.Globalization;
using LookLeap.Core;

namespace LookLeap.App;

// What the tray icon, the panel and the live preview show: the status line,
// the mood, and the panel's whole state as plain values.
internal sealed partial class AppCoordinator
{
    /// <summary>The one line that always says what LookLeap is doing. The wording is the Mac app's.</summary>
    public string StatusLine
    {
        get
        {
            if (_calibration is not null) return "Calibrating…";
            if (!Settings.Enabled) return "Off";
            if (CameraPermission != PermissionState.Granted) return "Needs permission to use the camera";
            if (_cameraOff is { } reason)
            {
                return reason switch
                {
                    CameraOffReason.SwitchedOff => "Off",
                    CameraOffReason.Locked => _pause switch
                    {
                        SessionPause.Remote => "Paused in a remote-desktop session (camera off)",
                        SessionPause.FullScreen => "Paused while a full-screen app is in front (camera off)",
                        SessionPause.Asleep => "Paused while the PC sleeps",
                        _ => "Paused while the screen is locked",
                    },
                    CameraOffReason.SingleScreen => "Resting: one display connected (camera off)",
                    CameraOffReason.NeedsCalibration => "Needs calibration for these displays",
                    CameraOffReason.OnBattery => "Paused on battery (camera off)",
                    _ => "Resting: nobody in view (camera off)",
                };
            }
            if (ResolvedCameraID is null) return "No camera found";
            if (_cameraError is { } error) return error;
            if (EyesHeldBack) return PanelText.HeldBack;
            if (CursorRefused) return "Paused: Windows did not allow the cursor to be moved here";
            if (_scrolling) return PanelText.ScrollingStatus;
            return _lastOutput?.Engine.Status switch
            {
                TrackingStatus.Tracking => "Following your eyes",
                TrackingStatus.NoFace => "Looking for your face…",
                TrackingStatus.LookingAway => "You are looking away from the screens",
                TrackingStatus.NeedsCalibration => "Needs calibration for these displays",
                TrackingStatus.SingleScreen => "Resting: one display connected",
                _ => "Starting the camera…",
            };
        }
    }

    /// <summary>Which of the three faces the eye and the header show.</summary>
    public Mood Mood
    {
        get
        {
            if (_calibration is not null) return Mood.Following;
            if (!Settings.Enabled) return Mood.Resting;
            if (CameraPermission != PermissionState.Granted) return Mood.Attention;
            if (_cameraOff is { } reason) return reason == CameraOffReason.NeedsCalibration ? Mood.Attention : Mood.Resting;
            if (ResolvedCameraID is null || _cameraError is not null || EyesHeldBack) return Mood.Attention;
            if (CursorRefused) return Mood.Resting;
            return Mood.Following;
        }
    }

    /// <summary>What the panel should show right now.</summary>
    public PanelState CurrentPanelState()
    {
        var settings = Settings;
        var profile = _assistant.Engine.Profile;

        var devices = _camera.Catalog.Devices;
        var active = ResolvedCameraID;
        var cameras = new List<PanelCamera>();
        foreach (var device in devices)
        {
            var inUse = settings.CameraID is null && active == device.Id;
            cameras.Add(new PanelCamera(device.Id, device.Name + (inUse ? "  (in use)" : "")));
        }
        if (_replay is not null)
        {
            // Footage stands in for the camera; say so where the camera is named.
            cameras.Add(new PanelCamera(ReplaySource.CameraId, ReplaySource.CameraName + "  (in use)"));
        }
        if (settings.CameraID is { } chosen && devices.All(device => device.Id != chosen))
        {
            // The drop-down needs an entry for what is selected.
            cameras.Add(new PanelCamera(chosen, "Chosen camera (not connected)"));
        }

        var stats = _assistant.Stats;
        var (updateLine, update, busy) = Updater.State switch
        {
            UpdateState.Checking => ("Checking for updates…", null, true),
            UpdateState.UpToDate => ("Up to date", null, false),
            UpdateState.Available available => (
                $"Version {available.Release.Version.Major}.{available.Release.Version.Minor}.{available.Release.Version.Patch} is available",
                available.Release, false),
            UpdateState.Installing installing => (installing.Progress, null, true),
            UpdateState.Failed failed => (failed.Why, null, false),
            _ => ("", (ReleaseInfo?)null, false),
        };

        return new PanelState
        {
            Mood = Mood,
            StatusLine = StatusLine,
            Enabled = settings.Enabled,
            Calibrated = profile is not null,
            CalibrationText = profile is null ? PanelText.NotCalibrated : PanelText.Calibration(profile.Quality),
            CalibrationLevel = profile is null ? PanelLevel.Bad : PanelText.LevelOf(profile.Quality.Grade),
            CameraChoice = settings.CameraID ?? "",
            Cameras = new ValueList<PanelCamera>(cameras),
            Responsiveness = settings.Responsiveness,
            SpeedCaption = PanelText.SpeedCaption(settings.Responsiveness),
            Sensitivity = settings.Sensitivity,
            Landing = settings.JumpTarget,
            LandingCaption = PanelText.LandingCaption(settings.JumpTarget),
            HeldBack = EyesHeldBack,
            FollowInside = settings.FollowInside,
            WarpOnTouch = settings.WarpOnTouch,
            BlinkScroll = settings.BlinkScroll,
            ScrollCaption = PanelText.ScrollCaption(settings.BlinkScroll && !ScrollHotKeyRegistered),
            SendWindow = settings.SendWindowHotkey,
            SendWindowCaption = PanelText.SendWindowCaption(settings.SendWindowHotkey && !SendWindowRegistered),
            FocusWindow = settings.FocusWindowAfterJump,
            ShowRing = settings.ShowJumpHighlight,
            IgnoreLookingAway = settings.IgnoreLookingAway,
            PauseOnBattery = settings.PauseOnBattery,
            StartAtSignIn = StartupEntry.IsEnabled,
            Hotkey = settings.HotkeyEnabled,
            LearnFromMouse = settings.LearnFromMouse,
            CheckForUpdates = settings.CheckForUpdates,
            CameraPermission = CameraPermission,
            StatsLine = PanelText.Stats(stats.Jumps, stats.Undone),
            VersionLine = $"{AppInfo.Name} {AppInfo.VersionText}",
            UpdateLine = updateLine,
            Update = update,
            UpdateBusy = busy,
        };
    }

    /// <summary>The lines of numbers under the live preview's picture, about five times a second.</summary>
    private void UpdatePreview(double time)
    {
        if (_preview is not { IsDisposed: false } preview || time - _lastPreviewUpdate <= 0.2) return;
        _lastPreviewUpdate = time;
        var invariant = CultureInfo.InvariantCulture;
        var lines = new List<string>();
        var cameraName = _replay is not null
            ? ReplaySource.CameraName
            : _camera.Catalog.Devices.FirstOrDefault(device => device.Id == _camera.ActiveDeviceId)?.Name ?? "none";
        var (analysed, reused) = _camera.FrameCounts;
        lines.Add($"Camera: {cameraName}   {_frameTimes.Count / 2} readings/s");
        lines.Add($"Frames analysed: {analysed}   answered without analysis (nothing moved): {reused}");
        lines.Add(string.Create(invariant, $"One analysis takes {_camera.AnalysisMilliseconds:0} ms on this PC"));
        if (_lastSample is { } s)
        {
            const double degrees = 180 / Math.PI;
            var faces = s.FaceCount > 1 ? $" ({s.FaceCount} faces, using the largest)" : "";
            lines.Add(string.Create(invariant,
                $"Face: yes{faces}   head yaw {s[GazeFeature.Yaw] * degrees:+0;-0}°  pitch {s[GazeFeature.Pitch] * degrees:+0;-0}°"));
            lines.Add(string.Create(invariant,
                $"nose {s[GazeFeature.NoseX]:+0.00;-0.00} {s[GazeFeature.NoseY]:+0.00;-0.00}   eyes {s[GazeFeature.EyeX]:+0.00;-0.00} {s[GazeFeature.EyeY]:+0.00;-0.00}"));
        }
        else
        {
            lines.Add("Face: not found");
        }
        if (_lastOutput?.Engine.Classification is { } c)
        {
            var name = _layout.ScreenWithID(c.Best)?.Name ?? c.Best;
            var note = c.Away ? "  AWAY" : c.OnScreen ? "" : "  off-screen";
            lines.Add(string.Create(invariant,
                $"Looking at: {name}   (distance {c.BestDistance:0.0}, next nearest +{c.Separation:0.0}){note}"));
        }
        if (_assistant.Engine.Profile is { } profile)
        {
            lines.Add($"Calibration: {PanelText.GradeName(profile.Quality.Grade).ToLowerInvariant()}, "
                + $"{PanelText.Percent(profile.Quality.Accuracy)}%, using {profile.Model.FeatureSetName}");
        }
        else
        {
            lines.Add("Calibration: none for this display setup");
        }
        var hold = _lastOutput?.Engine.Hold is { } reason ? $"  [{char.ToLowerInvariant(reason.ToString()[0])}{reason.ToString()[1..]}]" : "";
        lines.Add($"Status: {StatusLine}{hold}");
        lines.Add($"Jumps since start: {JumpCount}");
        // What the eye features see: where on the display the look falls,
        // how open the eyes are and, while its switch is on, scroll mode.
        var gaze = _lastOutput?.Gaze;
        lines.Add(PanelText.PreviewGaze(gaze?.U, gaze?.V, gaze?.Steady ?? false));
        lines.Add(PanelText.PreviewEyes(_lastSample?.EyeOpenness));
        if (Settings.BlinkScroll) lines.Add(PanelText.PreviewScrollMode(_scrolling));
        preview.ShowLines(lines);
    }
}
