using LookLeap.Core;

namespace LookLeap.App;

// The camera and the frames: when the camera runs, and what happens with
// every reading that comes out of it.
internal sealed partial class AppCoordinator
{
    /// <summary>
    /// Starts or stops the camera according to the power policy. Called
    /// whenever anything that matters changes, and once a second.
    /// </summary>
    public void Reconsider()
    {
        if (_disposed) return;
        var replaying = _replay is not null;
        // A build machine has nobody at the keyboard, may sit behind a lock
        // screen, may be reached through Remote Desktop and may count as
        // running on battery. None of that says anything about recorded
        // footage, so it must not stop the run. The rules themselves (off,
        // one display, not calibrated) still apply.
        _privacy = replaying ? PermissionState.Granted : CameraPrivacy.Current;
        _pause = replaying ? SessionPause.None : _session.Pause;
        var inputs = new PowerInputs(
            Enabled: Settings.Enabled,
            ScreenCount: _layout.Screens.Count,
            Calibrated: _engine.Profile is not null,
            SessionActive: _pause == SessionPause.None,
            NeedsLiveVideo: _calibration is not null || IsPreviewOpen,
            OnBattery: !replaying && PowerMonitor.OnBattery,
            PauseOnBattery: Settings.PauseOnBattery,
            SecondsSinceFace: AppInfo.Now - _lastFaceTime,
            SecondsSinceInput: replaying ? 0 : HandMonitor.SecondsSinceAnyInput());
        // Battery saver halves the resting rate.
        _engine.LowPower = !replaying && PowerMonitor.BatterySaver;

        var demand = PowerPolicy.Decide(inputs);
        if (!demand.IsOn)
        {
            _cameraOff = demand.OffReason;
            if (_camera.IsRunning) StopCamera();
            _lastOutput = null;
        }
        else
        {
            _cameraOff = null;
            var id = ResolvedCameraID;
            if (_privacy != PermissionState.Granted || id is null)
            {
                if (_camera.IsRunning) StopCamera();
            }
            else if (_camera.IsRunning && _camera.ActiveDeviceId == id)
            {
                // Already watching through the right camera.
            }
            else if (!_cameraStarting && AppInfo.Now >= _nextCameraAttempt)
            {
                StartCamera(id);
            }
        }
        RefreshUi();
    }

    private void StartCamera(string id)
    {
        if (_replay is { } replay)
        {
            // Recorded footage: there is no camera to open, the frames come
            // from disk. From here on everything is as with a camera.
            _camera.StartReplay(id);
            CameraDidStart();
            replay.Start();
            return;
        }
        _cameraStarting = true;
        OpenCamera(id);
    }

    /// <summary>Opens the camera without holding the user interface up; the outcome arrives back on this thread.</summary>
    private async void OpenCamera(string id)
    {
        CameraFailure? failure;
        try
        {
            failure = await _camera.StartAsync(id);
        }
        catch (Exception error)
        {
            failure = new CameraFailure(CameraFailureKind.Other, "The camera could not be opened: " + error.Message);
        }
        _cameraStarting = false;
        if (_disposed) return;
        if (failure is null)
        {
            if (_camera.IsRunning) CameraDidStart();
        }
        else
        {
            _cameraError = failure.Description;
            _cameraBlocked = failure.Kind == CameraFailureKind.Blocked;
            // Try again in a while: the other app may have let go, the user may have flipped the switch.
            _nextCameraAttempt = AppInfo.Now + (_cameraBlocked ? 10 : 5);
        }
        // Things may have changed while the camera was opening (switched off, another camera chosen).
        Reconsider();
    }

    private void CameraDidStart()
    {
        _cameraError = null;
        _cameraBlocked = false;
        // A fresh minute before "nobody there" can switch it off again.
        _lastFaceTime = AppInfo.Now;
        _lastReadingTime = AppInfo.Now;
        _engine.Reset();
        _camera.SetStillFrameReuse(false);
        _camera.SetAnalysisInterval(
            _calibration is not null ? LookLeapEngine.ActiveInterval : _engine.IdleInterval,
            urgent: _calibration is not null);
        _camera.SetPreviewWanted(IsPreviewOpen);
    }

    private void StopCamera()
    {
        _camera.Stop();
        _replay?.Stop();
    }

    /// <summary>
    /// Which screen's calibration footage the replay should show: the screen
    /// of the dot on display, or null when no calibration is on.
    /// </summary>
    private int? ReplayCalibrationScreen()
    {
        if (_calibration is not { } calibration) return null;
        // On the first and the last page there is no dot; any face will do there.
        var id = calibration.CurrentDotScreenID ?? Scenario.ScreenIDs(_layout).FirstOrDefault();
        return Scenario.ScreenNumber(id, _layout) ?? 1;
    }

    /// <summary>One reading from the camera: null when no face was found in the frame.</summary>
    private void Handle(FaceSample? sample, double time)
    {
        if (_disposed) return;
        _lastReadingTime = AppInfo.Now;
        _frameTimes.Add(time);
        _frameTimes.RemoveAll(earlier => time - earlier > 2);
        _lastSample = sample;
        if (sample is not null) _lastFaceTime = time;

        if (_calibration is { } calibration)
        {
            calibration.Handle(sample);
            _camera.SetStillFrameReuse(false);
            _camera.SetAnalysisInterval(LookLeapEngine.ActiveInterval, urgent: true);
            UpdatePreview(time);
            return;
        }
        if (!Settings.Enabled)
        {
            // Only the live preview is open.
            _camera.SetStillFrameReuse(false);
            _camera.SetAnalysisInterval(1.0 / 10.0);
            UpdatePreview(time);
            return;
        }
        if (CursorController.Location() is not { } cursor)
        {
            // Windows will not even say where the cursor is (a security prompt is in front).
            UpdatePreview(time);
            return;
        }

        // What the hands are doing: read off the cursor's own position, so
        // that a jump LookLeap made itself never counts as the user's hand.
        var activity = _hands.Sample(time, cursor);
        var output = _engine.Step(sample, time, new EngineContext(_layout, cursor, activity));
        var refusedBefore = CursorRefused;
        if (output.Jump is { } jump)
        {
            var move = CursorController.Warp(jump.Point);
            if (move.Landed is { } landed) _hands.NoteOwnMove(landed);
            if (move.Accepted)
            {
                _cursorRefusedAt = double.NegativeInfinity;
                JumpCount++;
                if (Settings.ShowJumpHighlight) _ring.Flash(move.Landed ?? jump.Point);
            }
            else
            {
                _cursorRefusedAt = AppInfo.Now;
            }
            _autotest?.NoteJump(jump.ScreenID, jump.Point);
        }
        if (output.LearnedProfile is { } learned)
        {
            // The engine has refined the calibration from the user's own use
            // of the mouse. Keep it where the next start will find it; it is
            // the same profile the engine now works with.
            _stored.Save(learned);
            _unsavedLearning = true;
            SaveLearningIfDue();
        }
        _camera.SetAnalysisInterval(output.NextInterval, urgent: output.PendingScreen is not null);
        // While the user rests on the cursor's own display (or is away), a
        // frame in which nothing moved does not need analysing again.
        _camera.SetStillFrameReuse(RestingRule.IsResting(output, time - _lastFaceTime) && !IsPreviewOpen);
        var statusChanged = output.Status != _lastOutput?.Status;
        _lastOutput = output;
        // A jump changes the totals in the panel's footer.
        if (statusChanged || output.Jump is not null || refusedBefore != CursorRefused) RefreshUi();
        UpdatePreview(time);
    }

    /// <summary>True for a few seconds after Windows refused to move the cursor.</summary>
    private bool CursorRefused => AppInfo.Now - _cursorRefusedAt < 5;
}
