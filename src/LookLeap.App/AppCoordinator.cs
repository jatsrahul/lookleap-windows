using LookLeap.Core;
using Microsoft.Win32;

namespace LookLeap.App;

/// <summary>
/// Connects the camera, the engine and the assistant around it, the cursor and the control panel.
/// Everything here runs on the user-interface thread; only frame analysis
/// happens elsewhere. The logic follows the Mac app's coordinator step by
/// step, with Windows' own ways of reading displays, moving the cursor and
/// telling what the hands are doing.
///
/// This file holds the state and what happens at start, at exit and when
/// settings or displays change. The camera and the frames are in
/// AppCoordinator.Camera.cs, what the panel shows in AppCoordinator.Status.cs
/// what the panel's controls do in AppCoordinator.Actions.cs and the eye
/// features in AppCoordinator.Eyes.cs.
/// </summary>
internal sealed partial class AppCoordinator : IDisposable
{
    /// <summary>What the engine learns is written to disk at most this often, in seconds.</summary>
    public const double LearningSaveInterval = 30;
    /// <summary>A running camera that has delivered nothing for this many seconds is opened afresh.</summary>
    public const double CameraSilenceLimit = 10;

    private readonly Action _exit;
    private readonly StateFile _stateFile;
    private readonly StoredState _stored;
    /// <summary>The engine with the eye features around it. With their switches off it answers as the engine alone.</summary>
    private readonly LookLeapAssistant _assistant;
    private ScreenLayout _layout;

    private readonly CameraManager _camera;
    private readonly SessionMonitor _session;
    private readonly MessageWindow _messages = new();
    private readonly JumpRing _ring = new();
    private readonly HandMonitor _hands = new();
    private readonly System.Windows.Forms.Timer _housekeeping = new() { Interval = 1000 };
    private TrayController? _tray;
    private LivePreviewForm? _preview;
    private CalibrationController? _calibration;
    /// <summary>Recorded footage in place of the camera (developer switch --replay).</summary>
    private ReplaySource? _replay;
    /// <summary>The scripted end-to-end run (developer switch --autotest).</summary>
    private AutoTest? _autotest;
    private bool _disposed;

    private bool _cameraStarting;
    private double _nextCameraAttempt;
    private CameraOffReason? _cameraOff = CameraOffReason.SwitchedOff;
    private SessionPause _pause = SessionPause.None;
    private PermissionState _privacy = PermissionState.Granted;
    /// <summary>Windows refused the camera when it was last opened, whatever the privacy switches say.</summary>
    private bool _cameraBlocked;
    private string? _cameraError;
    private double _lastFaceTime = AppInfo.Now;
    /// <summary>When the camera last delivered a reading, face or no face.</summary>
    private double _lastReadingTime = AppInfo.Now;
    /// <summary>When Windows last refused to move the cursor.</summary>
    private double _cursorRefusedAt = double.NegativeInfinity;
    private AssistOutput? _lastOutput;
    private FaceSample? _lastSample;
    private double _lastPreviewUpdate;
    private readonly List<double> _frameTimes = [];
    /// <summary>The engine has learned something that is not on disk yet.</summary>
    private bool _unsavedLearning;
    private double _lastStateWrite = double.NegativeInfinity;

    public Updater Updater { get; } = new();
    public int JumpCount { get; private set; }
    public bool HotKeyRegistered { get; private set; }

    /// <param name="exit">Ends the app's message loop.</param>
    public AppCoordinator(Action exit)
    {
        _exit = exit;
        var ui = SynchronizationContext.Current
            ?? throw new InvalidOperationException("The coordinator must be created on the user-interface thread.");
        // An automated run brings its own, empty state file, so that it
        // starts from nothing and never touches the user's settings.
        _stateFile = new StateFile(TestMode.StateFilePath ?? StateFile.DefaultPath);
        _stored = _stateFile.Load();
        _assistant = new LookLeapAssistant(_stored.Settings);
        _layout = DisplayProvider.CurrentLayout();
        _camera = new CameraManager(ui);
        _session = new SessionMonitor(Reconsider);
    }

    public void Start()
    {
        _tray = new TrayController(this);
        if (TestMode.Options.ReplayFolder is { } folder && TestMode.Scenario is { } scenario)
        {
            var source = new ReplaySource(folder, scenario)
            {
                // Recorded frames enter the same path as camera frames.
                Deliver = (frame, done) => _camera.SubmitReplayFrame(frame.Bgra, frame.Width, frame.Height, frame.Stride, done),
                CalibrationScreen = ReplayCalibrationScreen,
            };
            if (TestMode.Options.AutotestFolder is null)
            {
                // Tried by hand: the scenario's steps go round and round.
                source.Play(source.FramesOfAllSteps(), loop: true);
            }
            _replay = source;
        }

        _camera.OnReading = Handle;
        _camera.OnDevicesChanged = () =>
        {
            RefreshProfile();
            Reconsider();
        };
        _camera.OnInterrupted = why =>
        {
            _cameraError = why;
            _nextCameraAttempt = AppInfo.Now + 5;
            Reconsider();
        };
        _camera.OnPreviewFrame = picture =>
        {
            if (_preview is { IsDisposed: false } preview) preview.ShowPicture(picture);
            else picture.Dispose();
        };
        _camera.WatchDevices();

        _session.Start();
        _messages.HotKeyPressed = shortcut =>
        {
            switch (shortcut)
            {
                case Shortcut.SendWindow: SendWindowToFacedDisplay(); break;
                case Shortcut.Scroll: ToggleScroll(); break;
                default: Toggle(); break;
            }
        };
        _messages.DisplayOffChanged = _session.SetDisplayOff;
        // Subscribed on the user-interface thread, so Windows reports them on it.
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        SystemEvents.SessionEnding += OnSessionEnding;
        Updater.OnChange = RefreshUi;
        Updater.OnReadyToRestart = Quit;
        ApplyHotKey();

        _housekeeping.Tick += (_, _) => Tick();
        _housekeeping.Start();

        RefreshProfile();
        Reconsider();
        if (!TestMode.Options.IsActive)
        {
            Later.Run(0.6, () =>
            {
                WelcomeIfNeeded();
                _warnAtStart = true;
                WarnAtStartIfDue();
            });
        }
        if (TestMode.Options.ShowPanel && TestMode.Options.AutotestFolder is null)
        {
            // Opened for a screenshot: it stays open until it is closed on purpose.
            Later.Run(0.5, () => ShowPanel(pinned: true));
        }
        if (TestMode.Options.AutotestFolder is { } results && _replay is { } footage)
        {
            _autotest = new AutoTest(this, footage, results);
            _autotest.Begin();
        }
    }

    // Settings and state

    public LookLeapSettings Settings => _stored.Settings;
    public IReadOnlyList<ScreenInfo> Screens => _layout.Screens;
    public CalibrationProfile? CurrentProfile => _assistant.Engine.Profile;
    public bool IsCalibrating => _calibration is not null;

    /// <summary>The engine's running totals: how many jumps, and what became of them.</summary>
    public JumpStats JumpStats => _assistant.Stats;
    /// <summary>What the eye features have done since the app started.</summary>
    public AssistStats AssistStats => _assistant.AssistStats;

    /// <summary>Changes the settings, saves them and lets everything that depends on them catch up.</summary>
    public void UpdateSettings(Func<LookLeapSettings, LookLeapSettings> change)
    {
        var before = _stored.Settings;
        _stored.Settings = change(before);
        _assistant.Update(_stored.Settings);
        if (!_stored.Settings.BlinkScroll) StopScrolling();
        Save();
        ApplyHotKey();
        RefreshProfile();
        Reconsider();
        // Loudly, and at once, when what was just switched on cannot work yet.
        // A moment later, so that the click that switched it on has finished.
        if (TurnedOnPreciseFeature(before, _stored.Settings) && EyesHeldBack) Later.Run(0.1, WarnIfHeldBack);
    }

    private void Save()
    {
        try
        {
            _stateFile.Save(_stored);
        }
        catch (Exception)
        {
            // A full disk or a read-only profile: the app carries on with what it has in memory.
        }
        _unsavedLearning = false;
        _lastStateWrite = AppInfo.Now;
    }

    /// <summary>
    /// Writes what the engine has learned, but not more often than every half
    /// minute: learning can happen many times in a busy hour and none of it
    /// is urgent.
    /// </summary>
    private void SaveLearningIfDue()
    {
        if (_unsavedLearning && AppInfo.Now - _lastStateWrite >= LearningSaveInterval) Save();
    }

    /// <summary>Called when the app is about to exit: what the engine has learned since the last write must not be lost.</summary>
    public void PrepareToQuit()
    {
        if (_unsavedLearning) Save();
    }

    private void ApplyHotKey()
    {
        HotKeyRegistered = Want(Shortcut.Toggle, Settings.HotkeyEnabled);
        // These two exist only while their switches are on.
        SendWindowRegistered = Want(Shortcut.SendWindow, Settings.SendWindowHotkey);
        ScrollHotKeyRegistered = Want(Shortcut.Scroll, Settings.BlinkScroll);

        bool Want(Shortcut shortcut, bool on)
        {
            if (on) return _messages.RegisterHotKey(shortcut);
            _messages.UnregisterHotKey(shortcut);
            return false;
        }
    }

    /// <summary>
    /// The camera the settings point at, if it is connected. Recorded footage
    /// counts as a camera of its own.
    /// </summary>
    public string? ResolvedCameraID =>
        _replay is not null ? ReplaySource.CameraId : _camera.Catalog.Resolve(Settings.CameraID);

    /// <summary>Whether the camera may be used. Recorded footage needs no permission.</summary>
    public PermissionState CameraPermission
    {
        get
        {
            if (_replay is not null) return PermissionState.Granted;
            if (_privacy != PermissionState.Granted) return _privacy;
            return _cameraBlocked ? PermissionState.Denied : PermissionState.Granted;
        }
    }

    /// <summary>Picks the calibration that belongs to the current displays and camera.</summary>
    private void RefreshProfile()
    {
        var profile = ResolvedCameraID is { } camera ? _stored.Profile(_layout.Signature, camera) : null;
        if (!Equals(profile, _assistant.Engine.Profile)) _assistant.Update(profile);
        // The list of cameras, and with it the calibration, can arrive after the start.
        if (_warnAtStart && profile is not null) Later.Run(0.1, WarnAtStartIfDue);
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        if (_disposed) return;
        var fresh = DisplayProvider.CurrentLayout();
        // Windows also reports changes that leave every display where it was
        // (a colour profile, the taskbar). A calibration in progress, an
        // automated run's included, must not be cancelled for that.
        if (fresh.Equals(_layout)) return;
        _layout = fresh;
        // The dots on screen no longer match the displays.
        _calibration?.Cancel();
        RefreshProfile();
        StopScrolling();
        _assistant.Reset();
        Reconsider();
    }

    private void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        // The taskbar may have changed between light and dark; the eye follows.
        if (!_disposed) RefreshUi();
    }

    private void OnSessionEnding(object? sender, SessionEndingEventArgs e)
    {
        // The user is signing out or shutting down: what the engine has learned goes to disk now.
        PrepareToQuit();
    }

    // Switching on and off

    /// <summary>The shortcut and the big switch: on becomes off, off becomes on.</summary>
    public void Toggle()
    {
        var turningOn = !Settings.Enabled;
        UpdateSettings(settings => settings with { Enabled = turningOn });
        if (turningOn && _assistant.Engine.Profile is null && _layout.Screens.Count >= 2 && _autotest is null)
        {
            StartCalibration();
        }
    }

    /// <summary>Once a second: the housekeeping that no event announces.</summary>
    private void Tick()
    {
        if (_disposed) return;
        if (_camera.IsRunning && _replay is null && AppInfo.Now - _lastReadingTime > CameraSilenceLimit)
        {
            // The camera counts as running but has stopped delivering pictures
            // (another program changed its mode, the PC slept). Open it afresh.
            StopCamera();
            _cameraError = "The camera stopped delivering pictures. Trying again…";
            _nextCameraAttempt = AppInfo.Now + 2;
        }
        Reconsider();
        SaveLearningIfDue();
        // An automated run makes no network request.
        if (_autotest is null && Settings.CheckForUpdates && !Updater.IsBusy
            && UpdatePolicy.IsDue(Updater.LastCheck, DateTimeOffset.UtcNow))
        {
            Updater.Check();
        }
    }

    /// <summary>Tells the tray icon and an open panel that something has changed.</summary>
    private void RefreshUi()
    {
        if (!_disposed) _tray?.Refresh();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        // These belong to the whole process; a handler left behind would be called after the app is gone.
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        SystemEvents.SessionEnding -= OnSessionEnding;
        _housekeeping.Stop();
        _housekeeping.Dispose();
        _calibration?.Cancel();
        if (_preview is { IsDisposed: false } preview) preview.Close();
        _replay?.Dispose();
        _camera.Dispose();
        _session.Dispose();
        _messages.Dispose();
        _ring.Dispose();
        _scrollPill.Dispose();
        _notePill.Dispose();
        Updater.Dispose();
        _tray?.Dispose();
        _tray = null;
    }
}
