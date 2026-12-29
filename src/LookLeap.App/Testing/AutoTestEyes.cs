using System.Globalization;
using LookLeap.Core;

namespace LookLeap.App;

/// <summary>
/// The second part of the scripted journey: the eye features, modelled on the
/// Mac app's run.
///
/// It starts where the first part ends. In order: switch everything on with
/// the panel's "Turn on all eye features" and take the panel's picture; run
/// the calibration again, with some dots on screen 2 shown other footage (see
/// <see cref="EyeFootage"/>); replay the scenario's first two steps, in which
/// jumps now land by the look; play the blink clip; start scroll mode through
/// the shortcut's call, look ahead and then down, and count the lines; move a
/// window of the app's own to the other half, as "send window" would.
/// </summary>
internal sealed partial class AutoTest
{
    /// <summary>The blink part is judged only on a machine that analyses a frame faster than this many milliseconds.</summary>
    public const double FastEnoughMilliseconds = 30;
    private const int EyeStepTag = 1000;
    private const int BlinkTag = 2000;
    private const int ScrollTag = 3000;
    private const int ReplayedSteps = 2;

    private enum EyeStage
    {
        Switching,
        Panel,
        BeforeCalibration,
        Intro,
        Calibrating,
        Result,
        AfterCalibration,
        Steps,
        Blink,
        BeforeShortcut,
        Starting,
        LookingDown,
        Window,
        WindowMoved,
        Done,
    }

    private EyeStage _eyeStage = EyeStage.Switching;
    private BlinkFootage? _blink;
    private bool _switchesOn;
    private bool _preciseInUse;
    private int _eyeDots;
    private readonly List<StepRecord> _eyeSteps = [];
    private int _eyeStepsJudged;
    private int _gazeLandings;
    private int _framesWanted;
    private int _framesHandled;
    private bool _blinkPlayed;
    private bool _blinkStartedScrolling;
    private double _blinkMilliseconds;
    private bool _shortcutStartedScrolling;
    private int _stopAttempts;
    private bool _countingLines;
    private int _linesAsked;
    private int _linesPosted;
    private bool _pillShown;
    private Form? _window;
    private ScreenRect _windowWanted;
    private bool _windowPlaced;

    private void EyeEnter(EyeStage next)
    {
        _eyeStage = next;
        _stageSince = AppInfo.Now;
    }

    private void EyesGiveUp(string why)
    {
        _problems.Add("Eyes: " + why);
        _replay.CalibrationStandIn = null;
        EyeEnter(EyeStage.Done);
    }

    private void EyeTick(double elapsed)
    {
        switch (_eyeStage)
        {
            case EyeStage.Switching:
                _blink = BlinkFootage.Load(Path.Combine(_replay.Folder, "..", "blink"));
                if (_blink is null)
                {
                    EyesGiveUp("there is no blink footage beside the clips.");
                    return;
                }
                _app.TurnOnAllEyeFeatures();
                var settings = _app.Settings;
                _switchesOn = settings.JumpTarget == JumpTarget.Gaze && settings.WarpOnTouch && settings.FollowInside
                    && settings.BlinkScroll && settings.SendWindowHotkey && settings.FocusWindowAfterJump;
                _app.ShowPanel(pinned: true);
                EyeEnter(EyeStage.Panel);
                break;

            case EyeStage.Panel:
                if (elapsed < 1.0) return;
                SaveWholePanel("panel-eyes.png");
                _app.ClosePanel();
                EyeEnter(EyeStage.BeforeCalibration);
                break;

            case EyeStage.BeforeCalibration:
                if (elapsed < 0.4) return;
                _replay.CalibrationStandIn = StandInFootage;
                _app.StartCalibration();
                EyeEnter(EyeStage.Intro);
                break;

            case EyeStage.Intro:
                if (_app.ActiveCalibration is not { } opening)
                {
                    if (elapsed > 3) EyesGiveUp("the calibration did not start.");
                    return;
                }
                if (elapsed < 1.0) return;
                _eyeDots = opening.DotCount;
                opening.SimulateKey(CalibrationKey.Space);
                EyeEnter(EyeStage.Calibrating);
                break;

            case EyeStage.Calibrating:
                if (_app.ActiveCalibration is not { } running)
                {
                    EyesGiveUp("the calibration ended before its result page.");
                    return;
                }
                if (running.Progress.Stage == CalibrationStage.Result) EyeEnter(EyeStage.Result);
                else if (running.Progress.Stage == CalibrationStage.Failed)
                {
                    var why = running.Progress.Failure ?? "unknown";
                    running.SimulateKey(CalibrationKey.Escape);
                    EyesGiveUp("the calibration failed: " + why.Split('\n')[0]);
                }
                break;

            case EyeStage.Result:
                if (elapsed < 0.3) return;
                _app.ActiveCalibration?.SimulateKey(CalibrationKey.Enter);
                EyeEnter(EyeStage.AfterCalibration);
                break;

            case EyeStage.AfterCalibration:
                if (elapsed < 0.8) return;
                _replay.CalibrationStandIn = null;
                _preciseInUse = _app.CurrentProfile?.IsPrecise ?? false;
                if (!_preciseInUse || _app.EyesHeldBack || !_app.IsCameraRunning)
                {
                    EyesGiveUp($"the new calibration is not in use: {_app.StatusLine}");
                    return;
                }
                StartEyeSteps();
                EyeEnter(EyeStage.Steps);
                break;

            case EyeStage.Steps:
                if (_eyeStepsJudged < _eyeSteps.Count) return;
                _gazeLandings = _app.AssistStats.GazeLandings;
                StartBlinkClip();
                EyeEnter(EyeStage.Blink);
                break;

            case EyeStage.Blink:
                if (_framesHandled < _framesWanted) return;
                _blinkPlayed = true;
                _blinkMilliseconds = _app.AnalysisMilliseconds;
                Play(EyeFootage.LookAhead, ScrollTag, loop: true);
                EyeEnter(EyeStage.BeforeShortcut);
                break;

            case EyeStage.BeforeShortcut:
                if (elapsed < 1.0) return;
                // Scroll mode off again, however the clip left it, before the
                // shortcut is tried. It takes a frame to act on the call, so
                // footage is playing.
                if (_app.IsScrolling)
                {
                    if (++_stopAttempts > 3)
                    {
                        EyesGiveUp("scroll mode could not be ended with the shortcut.");
                        return;
                    }
                    _app.ToggleScroll();
                    EyeEnter(EyeStage.BeforeShortcut);
                    return;
                }
                _app.ToggleScroll();
                EyeEnter(EyeStage.Starting);
                break;

            case EyeStage.Starting:
                if (_app.IsScrolling)
                {
                    // Where the eyes were at the start is taken in the first moments.
                    if (elapsed < 0.8) return;
                    _shortcutStartedScrolling = true;
                    _countingLines = true;
                    Play(EyeFootage.LookDown with { RepeatLast = 18 }, ScrollTag, loop: false);
                    EyeEnter(EyeStage.LookingDown);
                }
                else if (elapsed > 4)
                {
                    _problems.Add($"Eyes: the shortcut did not start scroll mode: {_app.StatusLine}");
                    EyeEnter(EyeStage.Window);
                }
                break;

            case EyeStage.LookingDown:
                if (_app.ScrollPill.IsShowing && !_pillShown)
                {
                    _pillShown = true;
                    SaveScrollPill();
                }
                if (_framesHandled < _framesWanted) return;
                _countingLines = false;
                if (_app.IsScrolling) _app.ToggleScroll();
                EyeEnter(EyeStage.Window);
                break;

            case EyeStage.Window:
                if (elapsed < 0.3) return;
                OpenTestWindow();
                EyeEnter(EyeStage.WindowMoved);
                break;

            case EyeStage.WindowMoved:
                if (elapsed < 0.6) return;
                MoveTestWindow();
                EyeEnter(EyeStage.Done);
                break;

            case EyeStage.Done:
                Finish(timedOut: false);
                break;
        }
    }

    /// <summary>Other footage for the dot on display, or null for its screen's own.</summary>
    private IReadOnlyList<string>? StandInFootage()
    {
        if (_app.ActiveCalibration?.CurrentDot is not { } dot
            || Scenario.ScreenNumber(dot.ScreenID, _app.CurrentLayout) is not { } number)
        {
            return null;
        }
        return EyeFootage.StandIn(dot, number, _replay.Folder, _blink);
    }

    // Steps

    private void StartEyeSteps()
    {
        var frames = new List<ReplayFrame>();
        _eyeSteps.Clear();
        for (var index = 0; index < Math.Min(ReplayedSteps, _scenario.Steps.Count); index++)
        {
            var paths = Scenario.FramePaths(_scenario.Steps[index].Stretch, _replay.Folder);
            _eyeSteps.Add(new StepRecord(paths.Count));
            frames.AddRange(paths.Select(path => new ReplayFrame(path, EyeStepTag + index)));
        }
        _replay.OnFrameShown = frame =>
        {
            var index = frame.Tag - EyeStepTag;
            if (index >= 0 && index < _eyeSteps.Count) _eyeSteps[index].StartedAt ??= AppInfo.Now;
        };
        _replay.OnFrameHandled = frame =>
        {
            var index = frame.Tag - EyeStepTag;
            if (index < 0 || index >= _eyeSteps.Count) return;
            if (++_eyeSteps[index].FramesHandled == _eyeSteps[index].FrameCount) Later.Run(0.07, () => JudgeEyeStep(index));
        };
        _replay.Play(frames, loop: false);
    }

    private void JudgeEyeStep(int index)
    {
        if (_finished || index >= _eyeSteps.Count || _eyeSteps[index].Passed is not null) return;
        var layout = _app.CurrentLayout;
        var step = _eyeSteps[index];
        step.EndScreen = CursorController.Location() is { } at
            ? Scenario.ScreenNumber(layout.ScreenContaining(at)?.Id, layout)
            : null;
        var jumps = step.Jumps.Select(jump => jump.Screen ?? 0).ToArray();
        step.Passed = Scenario.Passes(_scenario.Steps[index].Expect, jumps, step.EndScreen);
        _eyeStepsJudged++;
        ConsoleOutput.WriteLine(EyeLine(index));
    }

    private string EyeLine(int index)
    {
        var step = _scenario.Steps[index];
        var record = _eyeSteps[index];
        var line = Scenario.Line(
            step.Name, step.Expect,
            record.Jumps.Select(jump => new Scenario.Jump(jump.Seconds, jump.Screen ?? 0)).ToArray(),
            record.EndScreen, record.Passed ?? false);
        return "EYES " + line["SCENARIO ".Length..];
    }

    // Blink clip and scrolling

    private void StartBlinkClip()
    {
        var clip = _blink!.Clips.TryGetValue("plain", out var found) ? found : _blink.Clips.Values.First();
        var frames = new List<ReplayFrame>();
        for (var number = clip.From; number <= clip.To; number++)
        {
            for (var hold = 0; hold < BlinkFootage.DeliberateHold; hold++)
            {
                frames.Add(new ReplayFrame(_blink.FramePath(clip.Name, number), BlinkTag + number));
            }
        }
        Count(frames.Count);
        _replay.Play(frames, loop: false, _blink.FramesPerSecond);
    }

    /// <summary>Plays one stretch of the head-turn footage for the scrolling.</summary>
    private void Play(Scenario.Stretch stretch, int tag, bool loop)
    {
        var frames = Scenario.FramePaths(stretch, _replay.Folder).Select(path => new ReplayFrame(path, tag)).ToArray();
        Count(frames.Length);
        _replay.Play(frames, loop);
    }

    private void Count(int frames)
    {
        _framesWanted = frames;
        _framesHandled = 0;
        _replay.OnFrameShown = null;
        _replay.OnFrameHandled = _ => _framesHandled++;
    }

    /// <summary>
    /// Called by the coordinator after every step. During the blink clip each
    /// one goes into the log: whether scroll mode starts depends on the timing
    /// of single frames, and only this shows it afterwards.
    /// </summary>
    public void NoteStep(FaceSample? sample, double time, HandActivity hand, AssistOutput output)
    {
        if (_eyeStage != EyeStage.Blink) return;
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"BLINK t={time - _stageSince:0.000} eyes={sample?.EyeOpenness ?? -1:0.000} facing={output.FacingScreenID ?? "-"} "
            + $"look={output.Gaze?.ScreenID ?? "-"} mouse={Math.Min(hand.SecondsSinceMouseMove, 99):0.00} "
            + $"key={Math.Min(hand.SecondsSinceKey, 99):0.00} scroll={output.Scrolling}"));
    }

    /// <summary>Called by the coordinator after every step in scroll mode.</summary>
    public void NoteScroll(int lines, bool posted)
    {
        if (_eyeStage == EyeStage.Blink) _blinkStartedScrolling = true;
        if (!_countingLines) return;
        _linesAsked += Math.Abs(lines);
        if (posted) _linesPosted += Math.Abs(lines);
    }

    private void SaveScrollPill()
    {
        const string name = "scroll-pill.png";
        try
        {
            using var picture = _app.ScrollPill.Picture();
            if (picture is null) return;
            Snapshot.SavePng(picture, Path.Combine(_output, name));
            _pictures.Add(name);
        }
        catch (Exception error)
        {
            _problems.Add($"The picture {name} could not be written: {error.Message}");
        }
    }

    // Send window

    private void OpenTestWindow()
    {
        var screens = Scenario.ScreenIDs(_app.CurrentLayout);
        var left = _app.CurrentLayout.ScreenWithID(screens[0])!;
        var area = DisplayProvider.WorkArea(left);
        _window = new Form
        {
            Text = "LookLeap test window",
            AutoScaleMode = AutoScaleMode.None,
            StartPosition = FormStartPosition.Manual,
            ShowInTaskbar = false,
            Bounds = DisplayProvider.ToRectangle(new ScreenRect(
                area.X + 40, area.Y + 40, Math.Min(360, area.Width - 80), Math.Min(260, area.Height - 80))),
        };
        _window.Show();
    }

    private void MoveTestWindow()
    {
        if (_window is null) return;
        var layout = _app.CurrentLayout;
        var screens = Scenario.ScreenIDs(layout);
        var left = layout.ScreenWithID(screens[0])!;
        var right = layout.ScreenWithID(screens[1])!;
        if (WindowMover.VisibleFrame(_window.Handle) is { } before)
        {
            _windowWanted = WindowPlacement.Frame(before, DisplayProvider.WorkArea(left), DisplayProvider.WorkArea(right));
            var outcome = WindowMover.Send(_window.Handle, right, layout);
            var after = WindowMover.VisibleFrame(_window.Handle);
            _windowPlaced = outcome == SendOutcome.Moved && after is { } now
                && Math.Abs(now.X - _windowWanted.X) <= 3 && Math.Abs(now.Y - _windowWanted.Y) <= 3
                && Math.Abs(now.Width - _windowWanted.Width) <= 3 && Math.Abs(now.Height - _windowWanted.Height) <= 3;
            if (!_windowPlaced)
            {
                _problems.Add($"Eyes: send window ended as {outcome}, at {after}, wanted {_windowWanted}.");
            }
        }
        _window.Close();
        _window.Dispose();
        _window = null;
    }

    // Verdict and report

    private bool BlinkIsJudged => _blinkPlayed && _blinkMilliseconds > 0 && _blinkMilliseconds < FastEnoughMilliseconds;

    private bool EyesPassed =>
        _eyeStage == EyeStage.Done && _switchesOn && _preciseInUse
        && _eyeDots == CalibrationProfile.PreciseDotsPerScreen * _app.CurrentLayout.Screens.Count
        && _eyeSteps.Count > 0 && _eyeSteps.All(step => step.Passed ?? false) && _gazeLandings > 0
        && _blinkPlayed && (!BlinkIsJudged || _blinkStartedScrolling)
        && _shortcutStartedScrolling && _linesAsked > 0 && _linesPosted > 0 && _pillShown && _windowPlaced;

    private IEnumerable<string> EyeSummary()
    {
        yield return "Eyes: " + (EyesPassed ? "PASS" : "FAIL");
        yield return $"All eye features switched on: {(_switchesOn ? "yes" : "no")}; "
            + $"calibration with {_eyeDots} dots in use: {(_preciseInUse ? "yes" : "no")}";
        for (var index = 0; index < _eyeSteps.Count; index++)
        {
            if (_eyeSteps[index].Passed is not null) yield return EyeLine(index);
        }
        yield return $"Jumps that landed by the look: {_gazeLandings}";
        yield return "Double blink: " + (!_blinkPlayed ? "not played"
            : (_blinkStartedScrolling ? "scroll mode started" : "scroll mode did not start")
                + (BlinkIsJudged ? "" : $" (not judged: one analysis takes {_blinkMilliseconds:0} ms)"));
        yield return $"Scroll shortcut: {(_shortcutStartedScrolling ? "scroll mode started" : "scroll mode did not start")}; "
            + $"looking down asked for {_linesAsked} lines, {_linesPosted} posted";
        yield return "Send window: " + (_windowPlaced ? "moved to the other half as expected" : "not as expected");
    }

    private Dictionary<string, object?> EyeReport() => new()
    {
        ["pass"] = EyesPassed,
        ["switchesOn"] = _switchesOn,
        ["dots"] = _eyeDots,
        ["preciseProfileInUse"] = _preciseInUse,
        ["steps"] = _eyeSteps.Select(step => (object?)new Dictionary<string, object?>
        {
            ["endScreen"] = step.EndScreen ?? 0,
            ["pass"] = step.Passed ?? false,
            ["jumps"] = step.Jumps.Select(jump => (object?)new Dictionary<string, object?>
            {
                ["screen"] = jump.Screen ?? 0,
                ["sentTo"] = Pair(jump.SentTo),
                ["landedAt"] = Pair(jump.LandedAt),
            }).ToList(),
        }).ToList(),
        ["gazeLandings"] = _gazeLandings,
        ["blinkPlayed"] = _blinkPlayed,
        ["blinkJudged"] = BlinkIsJudged,
        ["blinkStartedScrolling"] = _blinkStartedScrolling,
        ["shortcutStartedScrolling"] = _shortcutStartedScrolling,
        ["linesAsked"] = _linesAsked,
        ["linesPosted"] = _linesPosted,
        ["pillShown"] = _pillShown,
        ["windowPlaced"] = _windowPlaced,
    };
}
