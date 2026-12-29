using LookLeap.Core;

namespace LookLeap.App;

/// <summary>The pages the calibration goes through, as an automated run sees them.</summary>
internal enum CalibrationStage
{
    Intro,
    Settling,
    Collecting,
    Result,
    Failed,
}

/// <summary>Where the calibration stands.</summary>
/// <param name="DotIndex">The dot on display, counted from 0.</param>
/// <param name="DotScreenID">The screen that dot is on.</param>
/// <param name="Fraction">0...1: how far the current dot's settling or collecting has got.</param>
/// <param name="Quality">The result, once there is one.</param>
/// <param name="Failure">Why it failed, when it did.</param>
internal sealed record CalibrationProgress(
    CalibrationStage Stage, int? DotIndex = null, string? DotScreenID = null, double Fraction = 0,
    CalibrationQuality? Quality = null, string? Failure = null);

/// <summary>
/// Runs the calibration: shows the dots, collects the camera's readings for
/// each one and fits the model. Nine dots per display, centre first, then
/// the corners and the middle of each edge. Space starts, R tries again, Esc
/// cancels. The result is saved by Enter, Space or a click, and by itself after
/// ten seconds unless it is poor.
/// The camera is driven by the coordinator, which forwards every reading to
/// <see cref="Handle"/>. Texts, dots and timings are those of the Mac app.
/// </summary>
internal sealed class CalibrationController
{
    private abstract record Phase
    {
        public sealed record Intro : Phase;
        public sealed record Settling(int Index, double Since) : Phase;
        public sealed record Collecting(int Index, double Since) : Phase;
        public sealed record Result(GazeModel Model, CalibrationQuality Quality, double Since) : Phase;
        public sealed record Failed(string Why) : Phase;
    }

    /// <summary>The eyes get this long to settle on a dot before frames count.</summary>
    public const double SettleTime = 0.9;
    /// <summary>Frames are collected for at least this long per dot.</summary>
    public const double CollectTime = 1.3;
    /// <summary>A dot without enough readings gets this much longer before it is repeated.</summary>
    public const double ExtraTime = 3.0;
    public const int MaxRetriesPerDot = 2;
    /// <summary>A result that is not poor saves itself after this long.</summary>
    public const double SaveAfter = 10.0;

    /// <summary>Called once, with the new profile or null when cancelled.</summary>
    public Action<CalibrationProfile?>? OnFinish { get; set; }

    private readonly ScreenLayout _layout;
    private readonly string _cameraId;
    private readonly IReadOnlyList<CalibrationPoint> _points;
    private readonly List<(string ScreenID, CalibrationForm Window)> _windows = [];
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 33 };
    private CalibrationRecorder _recorder;
    private Phase _phase = new Phase.Intro();
    private int _retries;
    private double _lastFace = AppInfo.Now;
    private bool _finished;

    public CalibrationController(ScreenLayout layout, string cameraId)
    {
        _layout = layout;
        _cameraId = cameraId;
        _points = CalibrationPlan.Points(layout, CalibrationDetail.Precise);
        _recorder = new CalibrationRecorder(_points);
        _timer.Tick += (_, _) => Tick();
    }

    /// <summary>Opens one window per display and shows the first page.</summary>
    public void Begin()
    {
        foreach (var screen in _layout.Screens)
        {
            // One window per display. In the split test layout a "display" is
            // half of the primary display, and the window covers that half.
            var window = new CalibrationForm(DisplayProvider.ToRectangle(screen.Frame), Key, Cancel, Clicked);
            _windows.Add((screen.Id, window));
        }
        Render();
        foreach (var (_, window) in _windows) window.Show();
        if (_windows.Count > 0)
        {
            // The keys go to whichever of the windows is in front; start with the first.
            var first = _windows[0].Window;
            first.Activate();
            NativeMethods.SetForegroundWindow(first.Handle);
        }
        _timer.Start();
    }

    /// <summary>Takes one reading from the camera (null when no face was found).</summary>
    public void Handle(FaceSample? sample)
    {
        if (sample is null || _finished) return;
        _lastFace = AppInfo.Now;
        if (_phase is Phase.Collecting collecting) _recorder.Add(sample, collecting.Index);
    }

    public void Cancel() => Finish(null);

    // Entry points for the automated end-to-end run

    public CalibrationProgress Progress
    {
        get
        {
            var now = AppInfo.Now;
            return _phase switch
            {
                Phase.Settling settling => new CalibrationProgress(
                    CalibrationStage.Settling, settling.Index, _points[settling.Index].ScreenID,
                    Math.Clamp((now - settling.Since) / SettleTime, 0, 1)),
                Phase.Collecting collecting => new CalibrationProgress(
                    CalibrationStage.Collecting, collecting.Index, _points[collecting.Index].ScreenID,
                    Math.Clamp((now - collecting.Since) / CollectTime, 0, 1)),
                Phase.Result result => new CalibrationProgress(CalibrationStage.Result, Fraction: 1, Quality: result.Quality),
                Phase.Failed failed => new CalibrationProgress(CalibrationStage.Failed, Fraction: 1, Failure: failed.Why),
                _ => new CalibrationProgress(CalibrationStage.Intro),
            };
        }
    }

    /// <summary>The screen of the dot on display, or null when no dot is showing.</summary>
    public string? CurrentDotScreenID => Progress.DotScreenID;

    /// <summary>
    /// Does exactly what pressing the key does. The automated run steers the
    /// real calibration with it; no result is made up.
    /// </summary>
    public void SimulateKey(CalibrationKey key) => Key(key);

    /// <summary>The dot on display, or null when no dot is showing.</summary>
    public CalibrationPoint? CurrentDot => Progress.DotIndex is { } index ? _points[index] : null;

    /// <summary>How many dots this calibration shows in all.</summary>
    public int DotCount => _points.Count;

    /// <summary>The window that covers <paramref name="screenId"/>, for the automated run's pictures.</summary>
    public Control? View(string screenId)
    {
        foreach (var (id, window) in _windows)
        {
            if (id == screenId) return window;
        }
        return null;
    }

    // Flow

    private void Key(CalibrationKey key)
    {
        if (_finished) return;
        switch (key)
        {
            case CalibrationKey.Escape:
                Finish(null);
                break;
            case CalibrationKey.Space:
                if (_phase is Phase.Intro) StartDot(0);
                else Accept();
                break;
            case CalibrationKey.R:
                if (_phase is Phase.Result or Phase.Failed) Restart();
                break;
            case CalibrationKey.Enter:
                Accept();
                break;
        }
    }

    private void Clicked()
    {
        if (!_finished) Accept();
    }

    /// <summary>Saves the result, when there is one.</summary>
    private void Accept()
    {
        if (_phase is Phase.Result result)
        {
            Finish(new CalibrationProfile(
                _layout.Signature, _cameraId, DateTimeOffset.UtcNow, result.Model, result.Quality));
        }
    }

    private void Restart()
    {
        _recorder = new CalibrationRecorder(_points);
        _retries = 0;
        _phase = new Phase.Intro();
        Render();
    }

    private void StartDot(int index)
    {
        if (index >= _points.Count)
        {
            Fit();
            return;
        }
        _recorder.Clear(index);
        _phase = new Phase.Settling(index, AppInfo.Now);
        Render();
    }

    private void Tick()
    {
        if (_finished) return;
        var now = AppInfo.Now;
        switch (_phase)
        {
            case Phase.Result result:
                // Saved by itself, so that a finished calibration is never lost by walking away.
                if (result.Quality.Grade != CalibrationGrade.Poor && now - result.Since >= SaveAfter)
                {
                    Accept();
                    return;
                }
                break;
            case Phase.Settling settling:
                if (now - settling.Since >= SettleTime) _phase = new Phase.Collecting(settling.Index, now);
                break;
            case Phase.Collecting collecting:
            {
                var elapsed = now - collecting.Since;
                if (elapsed >= CollectTime && _recorder.HasEnoughForPoint(collecting.Index))
                {
                    _retries = 0;
                    StartDot(collecting.Index + 1);
                    return;
                }
                if (elapsed >= CollectTime + ExtraTime)
                {
                    if (_retries < MaxRetriesPerDot)
                    {
                        _retries++;
                        StartDot(collecting.Index);
                        return;
                    }
                    _phase = new Phase.Failed(
                        "The camera could not see your face clearly enough.\n\n"
                        + "Check that the right camera is chosen, that it points at you and that "
                        + "your face is lit from the front or the side, not from behind.");
                }
                break;
            }
        }
        Render();
    }

    private void Fit()
    {
        var result = GazeModel.Train(_recorder);
        _phase = result.IsSuccess
            ? new Phase.Result(result.Model, result.Quality, AppInfo.Now)
            : new Phase.Failed(result.Error.Description);
        Render();
    }

    private void Finish(CalibrationProfile? profile)
    {
        if (_finished) return;
        _finished = true;
        _timer.Stop();
        _timer.Dispose();
        foreach (var (_, window) in _windows) window.CloseForGood();
        _windows.Clear();
        OnFinish?.Invoke(profile);
    }

    // Drawing

    private string NameOf(string screenId) => _layout.ScreenWithID(screenId)?.Name ?? "the other display";

    private void Render()
    {
        var now = AppInfo.Now;
        var faceMissing = now - _lastFace > 1.5;
        foreach (var (screenId, window) in _windows)
        {
            CalibrationContent content = new CalibrationContent.Intro();
            var footer = "";
            switch (_phase)
            {
                case Phase.Settling settling:
                {
                    var point = _points[settling.Index];
                    content = point.ScreenID == screenId
                        ? new CalibrationContent.Dot(point.U, point.V, (now - settling.Since) / SettleTime, 0)
                        : new CalibrationContent.Elsewhere(NameOf(point.ScreenID));
                    footer = $"Dot {settling.Index + 1} of {_points.Count}   ·   Esc cancels";
                    break;
                }
                case Phase.Collecting collecting:
                {
                    var point = _points[collecting.Index];
                    content = point.ScreenID == screenId
                        ? new CalibrationContent.Dot(point.U, point.V, 1, (now - collecting.Since) / CollectTime)
                        : new CalibrationContent.Elsewhere(NameOf(point.ScreenID));
                    footer = faceMissing
                        ? "Can't see your face. Check the camera and the light."
                        : $"Dot {collecting.Index + 1} of {_points.Count}   ·   Esc cancels";
                    break;
                }
                case Phase.Result result:
                {
                    var lines = new List<string>();
                    foreach (var screen in _layout.Screens)
                    {
                        if (result.Quality.PerScreen.TryGetValue(screen.Id, out var share))
                        {
                            lines.Add($"{screen.Name}: {PanelText.Percent(share)}%");
                        }
                    }
                    var advice = result.Quality.Grade switch
                    {
                        CalibrationGrade.Excellent => "The screens are easy to tell apart.",
                        CalibrationGrade.Good => "Reliable. The short wait before a jump filters out the odd wrong frame.",
                        CalibrationGrade.Fair =>
                            "It will work, with an occasional late or missed jump. Better light on your face helps.",
                        _ => "Try again with more light on your face, or move the camera so it sees you head-on.",
                    };
                    content = new CalibrationContent.Message(
                        $"Calibration: {PanelText.GradeName(result.Quality.Grade)} ({PanelText.Percent(result.Quality.Accuracy)}%)",
                        string.Join("\n", lines) + "\n\n" + advice + "\n\n" + PanelText.SaveNotice(
                            result.Quality.Grade == CalibrationGrade.Poor
                                ? null
                                : Math.Max((int)Math.Ceiling(SaveAfter - (now - result.Since)), 1)));
                    break;
                }
                case Phase.Failed failed:
                    content = new CalibrationContent.Message(
                        "Calibration didn't work", failed.Why + "\n\nPress R to try again or Esc to close.");
                    break;
            }
            window.Scene = new CalibrationScene(content, footer);
        }
    }
}
