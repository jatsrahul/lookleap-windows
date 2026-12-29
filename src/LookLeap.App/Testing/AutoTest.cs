using System.Globalization;
using System.Text;
using LookLeap.Core;

namespace LookLeap.App;

/// <summary>
/// "--autotest &lt;folder&gt;": the app drives itself through the whole user
/// journey with nobody at the keyboard, and writes down what happened.
///
/// It needs "--test-layout split" (two halves of the one display stand in
/// for two displays) and "--replay &lt;clips&gt;" (recorded footage stands in
/// for the camera). Everything in between is the real thing: the real
/// control panel, the real calibration steered through the same entry points
/// as the keys, the real frame path, engine and cursor.
///
/// In order: open the panel and take its picture; calibrate; play the
/// scenario's steps in real time and note every cursor jump; open the panel
/// again; then the eye features (AutoTestEyes.cs); write report.json and
/// summary.txt; exit with 0 when every judged step passed, 1 when not, 2
/// when the run took too long.
/// </summary>
internal sealed partial class AutoTest
{
    /// <summary>The whole run must be over within this many seconds.</summary>
    public const double Timeout = 220;

    private enum Stage
    {
        Settling,
        PanelBefore,
        BeforeCalibration,
        CalibrationIntro,
        Calibrating,
        CalibrationResult,
        AfterCalibration,
        Playing,
        PanelAfter,
        Closing,
        Eyes,
    }

    private sealed class JumpRecord
    {
        public double Seconds;
        public int? Screen;
        public string ScreenID = "";
        public ScreenPoint SentTo;
        public ScreenPoint? LandedAt;
    }

    private sealed class StepRecord(int frameCount)
    {
        public readonly int FrameCount = frameCount;
        public int FramesHandled;
        public double? StartedAt;
        public readonly List<JumpRecord> Jumps = [];
        public int? EndScreen;
        public bool? Passed;
    }

    private readonly AppCoordinator _app;
    private readonly ReplaySource _replay;
    private readonly string _output;
    private readonly Scenario _scenario;
    private readonly double _startedAt = AppInfo.Now;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 50 };

    private Stage _stage = Stage.Settling;
    private double _stageSince = AppInfo.Now;
    private bool _finished;
    private readonly List<string> _problems = [];
    private readonly List<string> _pictures = [];

    // Calibration
    private bool _tookLeftDot;
    private bool _tookRightDot;
    private bool _calibrationCompleted;
    private CalibrationQuality? _calibrationQuality;
    private string? _calibrationFailure;

    // Steps
    private readonly List<StepRecord> _steps = [];
    private int _stepsJudged;
    private double? _previewOpenedAt;
    private bool _previewDone;

    public AutoTest(AppCoordinator app, ReplaySource replay, string output)
    {
        _app = app;
        _replay = replay;
        _output = output;
        _scenario = replay.Scenario;
        _timer.Tick += (_, _) => Tick();
    }

    // Start and stop

    public void Begin()
    {
        // 1. Tracking is on and nothing is calibrated (the state file is new).
        //    The cursor starts in the middle of the right half.
        var layout = _app.CurrentLayout;
        var ids = Scenario.ScreenIDs(layout);
        if (ids.Count >= 2 && layout.ScreenWithID(ids[1]) is { } right)
        {
            if (!CursorController.Warp(right.Frame.Center).Accepted)
            {
                _problems.Add("The cursor could not be placed in the middle of the right half.");
            }
        }
        else
        {
            _problems.Add("The split layout did not give two displays.");
        }
        _timer.Start();

        // If the user-interface thread itself is stuck (a window nobody can
        // answer), the timer above never fires. This backstop still ends the run.
        var backstop = new Thread(() =>
        {
            Thread.Sleep(TimeSpan.FromSeconds(Timeout + 10));
            ConsoleOutput.WriteError("LookLeap autotest: the app stopped responding; giving up.");
            Environment.Exit(2);
        })
        {
            IsBackground = true,
            Name = "LookLeap autotest backstop",
        };
        backstop.Start();
    }

    /// <summary>
    /// Ends a run that cannot even begin, with the reason where the build
    /// machine's log will show it. Returns the exit code.
    /// </summary>
    public static int Abandon(string reason, string output)
    {
        var text = $"LookLeap end-to-end run: FAIL\n{reason}\n";
        try
        {
            Directory.CreateDirectory(output);
            File.WriteAllText(Path.Combine(output, "summary.txt"), text);
        }
        catch (Exception)
        {
            // The console still gets it.
        }
        ConsoleOutput.WriteLine(text);
        TestMode.RemoveTemporaryState();
        return 1;
    }

    /// <summary>Something that went wrong without stopping the run; it ends up in the report.</summary>
    public void Note(string problem) => _problems.Add(problem);

    private void Enter(Stage next)
    {
        _stage = next;
        _stageSince = AppInfo.Now;
    }

    // The journey

    private void Tick()
    {
        if (_finished) return;
        var now = AppInfo.Now;
        if (now - _startedAt > Timeout)
        {
            Finish(timedOut: true);
            return;
        }
        var elapsed = now - _stageSince;

        switch (_stage)
        {
            case Stage.Settling:
                // The eye needs a moment to appear in the tray.
                if (elapsed >= 0.8)
                {
                    // 2. Open the control panel.
                    _app.ShowPanel(pinned: true);
                    Enter(Stage.PanelBefore);
                }
                break;

            case Stage.PanelBefore:
                if (elapsed >= 1.2)
                {
                    SavePicture(_app.Panel, "panel-before.png");
                    _app.ClosePanel();
                    Enter(Stage.BeforeCalibration);
                }
                break;

            case Stage.BeforeCalibration:
                if (elapsed >= 0.6)
                {
                    // 3. The same call the "Calibrate…" button makes.
                    _app.StartCalibration();
                    Enter(Stage.CalibrationIntro);
                }
                break;

            case Stage.CalibrationIntro:
            {
                if (_app.ActiveCalibration is not { } calibration)
                {
                    if (elapsed > 3)
                    {
                        _problems.Add("The calibration did not start.");
                        OpenPanelAfter();
                    }
                    return;
                }
                // Stay on the first page until face analysis has warmed up:
                // the very first frame takes far longer than the rest (the
                // networks are loaded), and the rate limit, which goes by how
                // long analysis takes, then holds analysis back for a while.
                // A person spends that time reading the page.
                var warmedUp = _app.AnalysedFrames >= 8 && _app.AnalysisMilliseconds <= 200;
                if (elapsed >= 1.5 && (warmedUp || elapsed >= 45))
                {
                    SavePicture(CalibrationView(calibration, 0), "calibration-intro.png");
                    calibration.SimulateKey(CalibrationKey.Space);   // begin
                    Enter(Stage.Calibrating);
                }
                break;
            }

            case Stage.Calibrating:
            {
                if (_app.ActiveCalibration is not { } calibration)
                {
                    _problems.Add("The calibration ended before its result page.");
                    OpenPanelAfter();
                    return;
                }
                var progress = calibration.Progress;
                switch (progress.Stage)
                {
                    case CalibrationStage.Collecting:
                        TakeDotPicture(calibration, progress);
                        break;
                    case CalibrationStage.Result:
                        Enter(Stage.CalibrationResult);
                        break;
                    case CalibrationStage.Failed:
                        _calibrationFailure = progress.Failure ?? "unknown";
                        SavePicture(CalibrationView(calibration, 0), "calibration-result.png");
                        calibration.SimulateKey(CalibrationKey.Escape);   // close
                        OpenPanelAfter();
                        break;
                }
                break;
            }

            case Stage.CalibrationResult:
            {
                if (_app.ActiveCalibration is not { } calibration)
                {
                    _problems.Add("The calibration closed before its result was accepted.");
                    OpenPanelAfter();
                    return;
                }
                if (elapsed >= 0.5)
                {
                    SavePicture(CalibrationView(calibration, 0), "calibration-result.png");
                    _calibrationQuality = calibration.Progress.Quality;
                    calibration.SimulateKey(CalibrationKey.Enter);   // accept
                    Enter(Stage.AfterCalibration);
                }
                break;
            }

            case Stage.AfterCalibration:
                if (elapsed >= 1.0)
                {
                    if (_app.CurrentProfile is null)
                    {
                        _problems.Add("The calibration was accepted but is not in use.");
                        OpenPanelAfter();
                    }
                    else if (!_app.IsCameraRunning)
                    {
                        _problems.Add($"After calibration the footage is not being watched: {_app.StatusLine}");
                        OpenPanelAfter();
                    }
                    else
                    {
                        _calibrationCompleted = true;
                        // 4. Play the steps.
                        StartSteps();
                        Enter(Stage.Playing);
                    }
                }
                break;

            case Stage.Playing:
                LivePreviewDuringSecondStep(now);
                if (_stepsJudged >= _steps.Count)
                {
                    _app.ClosePreview();
                    OpenPanelAfter();
                }
                break;

            case Stage.PanelAfter:
                if (elapsed >= 1.2)
                {
                    SavePicture(_app.Panel, "panel-after.png");
                    // On a small screen the middle of the panel scrolls, so the
                    // picture above cannot show all of it. One more, of the
                    // whole panel at its full height with every option showing.
                    SaveWholePanel();
                    _app.ClosePanel();
                    Enter(Stage.Closing);
                }
                break;

            case Stage.Closing:
                if (elapsed < 0.3) return;
                if (_calibrationCompleted) Enter(Stage.Eyes);
                else Finish(timedOut: false);
                break;

            case Stage.Eyes:
                EyeTick(elapsed);
                break;
        }
    }

    /// <summary>5. Open the control panel again; it now shows the calibration and the jump totals.</summary>
    private void OpenPanelAfter()
    {
        _app.ShowPanel(pinned: true);
        Enter(Stage.PanelAfter);
    }

    // Pictures

    private Control? CalibrationView(CalibrationController calibration, int index)
    {
        var ids = Scenario.ScreenIDs(_app.CurrentLayout);
        return index < ids.Count ? calibration.View(ids[index]) : null;
    }

    /// <summary>One picture of a dot on each half, taken while the dot is being measured.</summary>
    private void TakeDotPicture(CalibrationController calibration, CalibrationProgress progress)
    {
        if (progress.Fraction < 0.4 || progress.DotScreenID is not { } id) return;
        var ids = Scenario.ScreenIDs(_app.CurrentLayout);
        if (ids.Count < 2) return;
        if (id == ids[0] && !_tookLeftDot)
        {
            _tookLeftDot = true;
            SavePicture(calibration.View(id), "calibration-dot-left.png");
        }
        else if (id == ids[1] && !_tookRightDot)
        {
            _tookRightDot = true;
            SavePicture(calibration.View(id), "calibration-dot-right.png");
        }
    }

    private void SavePicture(Control? view, string name)
    {
        try
        {
            using var picture = view is null ? null : Snapshot.Of(view);
            if (picture is null)
            {
                _problems.Add($"The picture {name} could not be taken.");
                return;
            }
            Snapshot.SavePng(picture, Path.Combine(_output, name));
            _pictures.Add(name);
        }
        catch (Exception error)
        {
            _problems.Add($"The picture {name} could not be written: {error.Message}");
        }
    }

    private void SaveWholePanel(string name = "panel-whole.png")
    {
        try
        {
            if (_app.Panel is not { } panel) return;
            using var picture = panel.WholePicture();
            Snapshot.SavePng(picture, Path.Combine(_output, name));
            _pictures.Add(name);
        }
        catch (Exception error)
        {
            _problems.Add($"The picture {name} could not be written: {error.Message}");
        }
    }

    // Steps

    private void StartSteps()
    {
        var frames = new List<ReplayFrame>();
        _steps.Clear();
        for (var index = 0; index < _scenario.Steps.Count; index++)
        {
            var paths = Scenario.FramePaths(_scenario.Steps[index].Stretch, _replay.Folder);
            _steps.Add(new StepRecord(paths.Count));
            frames.AddRange(paths.Select(path => new ReplayFrame(path, index)));
        }
        _replay.OnFrameShown = FrameShown;
        _replay.OnFrameHandled = FrameHandled;
        // One playlist for all steps, so that one step follows the other
        // without a gap, as in continuous footage.
        _replay.Play(frames, loop: false);
    }

    private void FrameShown(ReplayFrame frame)
    {
        if (frame.Tag < 0 || frame.Tag >= _steps.Count) return;
        _steps[frame.Tag].StartedAt ??= AppInfo.Now;
    }

    private void FrameHandled(ReplayFrame frame)
    {
        var index = frame.Tag;
        if (index < 0 || index >= _steps.Count) return;
        var step = _steps[index];
        step.FramesHandled++;
        if (step.FramesHandled != step.FrameCount) return;
        // The step's last frame has been dealt with. Give Windows a moment to
        // report where the cursor is (the self-test waits the same way), then
        // judge. The next step's frames are already on their way; no jump can
        // come of them this quickly.
        Later.Run(0.07, () => Judge(index));
    }

    /// <summary>Called by the coordinator each time the engine moves the cursor.</summary>
    public void NoteJump(string screenId, ScreenPoint sentTo)
    {
        var eyes = _stage == Stage.Eyes;
        // The jump belongs to the frame whose reading has just been handled:
        // the oldest one still on its way through.
        var steps = eyes ? _eyeSteps : _steps;
        var index = (_replay.TagInFlight ?? -1) - (eyes ? EyeStepTag : 0);
        if (index < 0 || index >= steps.Count)
        {
            // The eye features may move between displays while other footage plays.
            if (eyes) return;
            _problems.Add($"The cursor jumped to {screenId} outside the scripted steps.");
            return;
        }
        var now = AppInfo.Now;
        var step = steps[index];
        var record = new JumpRecord
        {
            Seconds = now - (step.StartedAt ?? now),
            Screen = Scenario.ScreenNumber(screenId, _app.CurrentLayout),
            ScreenID = screenId,
            SentTo = sentTo,
        };
        step.Jumps.Add(record);
        // Where Windows says the cursor is, once it has had a moment.
        Later.Run(0.05, () => record.LandedAt = CursorController.Location());
    }

    private void Judge(int index)
    {
        if (_finished || index >= _steps.Count || _steps[index].Passed is not null) return;
        var layout = _app.CurrentLayout;
        var step = _steps[index];
        var cursor = CursorController.Location();
        step.EndScreen = cursor is { } at ? Scenario.ScreenNumber(layout.ScreenContaining(at)?.Id, layout) : null;
        var jumps = step.Jumps.Select(jump => jump.Screen ?? 0).ToArray();
        step.Passed = Scenario.Passes(_scenario.Steps[index].Expect, jumps, step.EndScreen);
        _stepsJudged++;
        ConsoleOutput.WriteLine(LineFor(index));
    }

    private string LineFor(int index)
    {
        var step = _scenario.Steps[index];
        var record = _steps[index];
        return Scenario.Line(
            step.Name, step.Expect,
            record.Jumps.Select(jump => new Scenario.Jump(jump.Seconds, jump.Screen ?? 0)).ToArray(),
            record.EndScreen, record.Passed ?? false);
    }

    /// <summary>During the second step: open Live Preview, take its picture, close it.</summary>
    private void LivePreviewDuringSecondStep(double now)
    {
        if (_previewDone || _steps.Count <= 1 || _steps[1].StartedAt is not { } began) return;
        if (_previewOpenedAt is { } opened)
        {
            if (now - opened >= 1.0)
            {
                SavePicture(_app.PreviewView, "live-preview.png");
                _app.ClosePreview();
                _previewDone = true;
            }
        }
        else if (now - began >= 0.6)
        {
            _app.ShowPreview();
            _previewOpenedAt = now;
        }
    }

    // Report

    private void Finish(bool timedOut)
    {
        if (_finished) return;
        _finished = true;
        _timer.Stop();
        _replay.OnFrameShown = null;
        _replay.OnFrameHandled = null;

        if (timedOut) _problems.Add($"The run did not finish within {(int)Timeout} seconds.");
        if (_calibrationCompleted && !_previewDone) _problems.Add("The picture live-preview.png was not taken.");
        if (_replay.UnreadableFrames.Count > 0)
        {
            _problems.Add($"{_replay.UnreadableFrames.Count} frames could not be read from the clips folder.");
        }

        // A judged step that was never played, or never finished, has not passed.
        var allPassed = _scenario.Steps.Count > 0;
        for (var index = 0; index < _scenario.Steps.Count; index++)
        {
            if (!_scenario.Steps[index].Expect.IsJudged) continue;
            var passed = index < _steps.Count && (_steps[index].Passed ?? false);
            if (!passed) allPassed = false;
        }
        if (!EyesPassed) allPassed = false;
        var code = timedOut ? 2 : allPassed ? 0 : 1;
        var verdict = timedOut ? "TIMEOUT" : allPassed ? "PASS" : "FAIL";

        var summary = SummaryText(verdict);
        try
        {
            File.WriteAllText(Path.Combine(_output, "report.json"), ReportJson(verdict, code) + "\n", new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(_output, "summary.txt"), summary, new UTF8Encoding(false));
        }
        catch (Exception error)
        {
            ConsoleOutput.WriteError("LookLeap autotest: the report could not be written: " + error.Message);
        }
        ConsoleOutput.WriteLine(summary);
        TestMode.RemoveTemporaryState();
        try
        {
            // Takes the eye out of the tray and lets go of everything.
            _app.Dispose();
        }
        finally
        {
            Environment.Exit(code);
        }
    }

    private static object? Pair(ScreenPoint? point) =>
        point is { } p ? new List<object?> { JsonOut.Rounded(p.X), JsonOut.Rounded(p.Y) } : null;

    private Dictionary<string, object?> CalibrationReport()
    {
        var report = new Dictionary<string, object?> { ["completed"] = _calibrationCompleted };
        if (_calibrationQuality is { } quality)
        {
            report["grade"] = PanelText.GradeName(quality.Grade).ToLowerInvariant();
            report["accuracy"] = JsonOut.Rounded(quality.Accuracy);
            report["featureSet"] = quality.FeatureSet;
            report["perScreen"] = quality.PerScreen.ToDictionary(pair => pair.Key, pair => JsonOut.Rounded(pair.Value));
        }
        if (_calibrationFailure is { } failure) report["failure"] = failure;
        return report;
    }

    private List<object?> StepReports()
    {
        var list = new List<object?>();
        for (var index = 0; index < _scenario.Steps.Count; index++)
        {
            var step = _scenario.Steps[index];
            var entry = new Dictionary<string, object?>
            {
                ["index"] = index + 1,
                ["name"] = step.Name,
                ["expect"] = step.Expect.Text,
                ["judged"] = step.Expect.IsJudged,
            };
            if (index < _steps.Count)
            {
                var record = _steps[index];
                entry["played"] = record.StartedAt is not null;
                entry["frames"] = record.FrameCount;
                entry["jumps"] = record.Jumps.Select(jump => (object?)new Dictionary<string, object?>
                {
                    ["seconds"] = JsonOut.Rounded(jump.Seconds),
                    ["screen"] = jump.Screen ?? 0,
                    ["screenID"] = jump.ScreenID,
                    ["sentTo"] = Pair(jump.SentTo),
                    ["landedAt"] = Pair(jump.LandedAt),
                }).ToList();
                entry["endScreen"] = record.EndScreen ?? 0;
                entry["pass"] = record.Passed ?? false;
                entry["firstJumpDelay"] = record.Jumps.Count > 0 ? JsonOut.Rounded(record.Jumps[0].Seconds) : null;
            }
            else
            {
                entry["played"] = false;
                entry["frames"] = 0;
                entry["jumps"] = new List<object?>();
                entry["endScreen"] = 0;
                entry["pass"] = false;
                entry["firstJumpDelay"] = null;
            }
            list.Add(entry);
        }
        return list;
    }

    private string ReportJson(string verdict, int code)
    {
        var stats = _app.JumpStats;
        var report = new Dictionary<string, object?>
        {
            ["appVersion"] = AppInfo.VersionText,
            ["system"] = AppInfo.SystemDescription,
            ["result"] = verdict,
            ["exitCode"] = code,
            ["durationSeconds"] = JsonOut.Rounded(AppInfo.Now - _startedAt),
            ["displays"] = _app.CurrentLayout.Screens.Select(screen => (object?)new Dictionary<string, object?>
            {
                ["id"] = screen.Id,
                ["name"] = screen.Name,
                ["frame"] = new List<object?> { screen.Frame.X, screen.Frame.Y, screen.Frame.Width, screen.Frame.Height },
            }).ToList(),
            ["calibration"] = CalibrationReport(),
            ["steps"] = StepReports(),
            ["eyes"] = EyeReport(),
            ["totals"] = new Dictionary<string, object?>
            {
                ["jumps"] = stats.Jumps,
                ["undone"] = stats.Undone,
                ["confirmed"] = stats.Confirmed,
                ["manualCrossings"] = stats.ManualCrossings,
            },
            ["analysisMillisecondsPerFrame"] = JsonOut.Rounded(_app.AnalysisMilliseconds),
            ["pictures"] = _pictures.ToList(),
            ["problems"] = _problems.ToList(),
        };
        try
        {
            return JsonOut.Write(report);
        }
        catch (Exception)
        {
            return $"{{\"result\": \"{verdict}\", \"exitCode\": {code}, \"problems\": [\"the report could not be put into JSON\"]}}";
        }
    }

    /// <summary>One screen of plain text: the verdict, the calibration, one line per step.</summary>
    private string SummaryText(string verdict)
    {
        var lines = new List<string>
        {
            $"LookLeap end-to-end run: {verdict}",
            $"LookLeap {AppInfo.VersionText} on {AppInfo.SystemDescription}",
        };
        if (_calibrationQuality is { } quality)
        {
            lines.Add(PanelText.Calibration(quality) + $" (features: {quality.FeatureSet})"
                + (_calibrationCompleted ? "" : ", not put to use"));
        }
        else if (_calibrationFailure is { } failure)
        {
            lines.Add("Calibration failed: " + failure.Split('\n')[0]);
        }
        else
        {
            lines.Add("Calibration: not completed");
        }
        for (var index = 0; index < _scenario.Steps.Count; index++)
        {
            if (index < _steps.Count && _steps[index].Passed is not null)
            {
                lines.Add(LineFor(index));
            }
            else
            {
                var step = _scenario.Steps[index];
                lines.Add($"SCENARIO {step.Name}: expect={step.Expect.Text} not played" + (step.Expect.IsJudged ? " FAIL" : ""));
            }
        }
        lines.AddRange(EyeSummary());
        var stats = _app.JumpStats;
        lines.Add("Totals: " + PanelText.Stats(stats.Jumps, stats.Undone));
        lines.Add(string.Create(CultureInfo.InvariantCulture,
            $"One analysis took {_app.AnalysisMilliseconds:0} ms; the run took {AppInfo.Now - _startedAt:0} s"));
        lines.Add("Pictures: " + (_pictures.Count == 0 ? "none" : string.Join(", ", _pictures)));
        lines.AddRange(_problems.Select(problem => "Problem: " + problem));
        return string.Join("\n", lines) + "\n";
    }
}
