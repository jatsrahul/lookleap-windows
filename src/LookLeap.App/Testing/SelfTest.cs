using System.Diagnostics;
using LookLeap.Core;
using LookLeap.Vision;

namespace LookLeap.App;

/// <summary>
/// "LookLeap --selftest": checks the parts that can be checked without a
/// person in front of a camera, prints a JSON report and returns 1 when
/// something failed. Used by the build workflow, and by anyone who wants to
/// know whether LookLeap can work on their PC.
/// </summary>
internal static class SelfTest
{
    public static int Run()
    {
        var failures = new List<string>();
        var report = BuildReport(failures);
        report["failures"] = failures;
        ConsoleOutput.WriteLine(JsonOut.Write(report));
        return failures.Count == 0 ? 0 : 1;
    }

    /// <summary>Runs every check; what went wrong is added to <paramref name="failures"/> in words.</summary>
    public static Dictionary<string, object?> BuildReport(List<string> failures)
    {
        var report = new Dictionary<string, object?>
        {
            ["version"] = AppInfo.VersionText,
            ["windows"] = AppInfo.SystemDescription,
        };

        // Displays, as the engine will see them.
        ScreenLayout layout;
        try
        {
            layout = DisplayProvider.CurrentLayout();
        }
        catch (Exception error)
        {
            layout = new ScreenLayout([]);
            failures.Add("the displays could not be read: " + error.Message);
        }
        report["screens"] = layout.Screens.Select(screen =>
            $"{screen.Name}: {(int)screen.Frame.Width}x{(int)screen.Frame.Height} at {(int)screen.Frame.X},{(int)screen.Frame.Y}"
            + (screen.IsMain ? " (primary)" : "")).ToList();
        if (layout.Screens.Count == 0) failures.Add("no display was found");

        CheckCursor(layout, report, failures);
        CheckVision(report, failures);

        report["cameras"] = CameraCatalog.NamesNow().ToList();
        report["cameraPermission"] = CameraPrivacy.Current switch
        {
            PermissionState.Granted => "granted",
            PermissionState.Restricted => "restricted",
            _ => "denied",
        };
        report["onBattery"] = PowerMonitor.OnBattery;
        report["remoteSession"] = SystemInformation.TerminalServerSession;
        report["stateFile"] = StateFile.DefaultPath;
        return report;
    }

    /// <summary>Cursor: move it, read it back, put it back.</summary>
    private static void CheckCursor(ScreenLayout layout, Dictionary<string, object?> report, List<string> failures)
    {
        var main = layout.Screens.FirstOrDefault(screen => screen.IsMain) ?? layout.Screens.FirstOrDefault();
        if (main is null)
        {
            report["cursor"] = "no display to test on";
            return;
        }
        var original = CursorController.Location();
        var target = new ScreenPoint(Math.Round(main.Frame.Center.X + 37), Math.Round(main.Frame.Center.Y + 23));
        var started = Stopwatch.GetTimestamp();
        var move = CursorController.Warp(target);
        var took = Stopwatch.GetElapsedTime(started);
        // Give Windows a moment, then ask once more where the cursor is.
        Thread.Sleep(60);
        var landed = CursorController.Location();
        if (original is { } back) CursorController.Warp(back);

        report["cursorMoveMicroseconds"] = JsonOut.Rounded(took.TotalMilliseconds * 1000);
        report["cursorNeededSecondAttempt"] = move.SecondAttempt;
        var distance = landed?.DistanceTo(target) ?? double.PositiveInfinity;
        report["cursorLandedWithinPixels"] = JsonOut.Rounded(distance);
        if (!move.Accepted || !(distance <= CursorController.Tolerance + 1))
        {
            failures.Add("the cursor did not land where it was sent");
        }
    }

    /// <summary>
    /// Vision: an empty frame must give "no face"; the sample face must be
    /// found, looking roughly straight ahead; and a frame must be cheap.
    /// </summary>
    private static void CheckVision(Dictionary<string, object?> report, List<string> failures)
    {
        FaceAnalyzer analyzer;
        try
        {
            analyzer = new FaceAnalyzer();
        }
        catch (Exception error)
        {
            failures.Add("face analysis could not be started: " + error.Message);
            return;
        }
        using (analyzer)
        {
            try
            {
                var blank = Pictures.Blank();
                if (analyzer.Analyze(blank.Bgra, blank.Width, blank.Height, blank.Stride) is not null)
                {
                    failures.Add("a face was reported in an empty frame");
                }
                report["visionEmptyFrameMilliseconds"] = JsonOut.Rounded(analyzer.LastAnalysisMilliseconds);

                if (Pictures.SampleFace() is not { } face)
                {
                    failures.Add("the sample picture could not be read");
                    return;
                }
                analyzer.Reset();
                if (analyzer.Analyze(face.Bgra, face.Width, face.Height, face.Stride) is not { } measured)
                {
                    failures.Add("no face was found in the sample picture");
                    return;
                }
                var yaw = measured.Features[(int)GazeFeature.Yaw];
                report["visionSampleFaceYawDegrees"] = Math.Round(yaw * 180 / Math.PI);
                if (Math.Abs(yaw) > 0.35) failures.Add("the sample face was measured as turned away");

                const int runs = 15;
                var started = Stopwatch.GetTimestamp();
                for (var i = 0; i < runs; i++) analyzer.Analyze(face.Bgra, face.Width, face.Height, face.Stride);
                var each = Stopwatch.GetElapsedTime(started).TotalMilliseconds / runs;
                report["visionMillisecondsPerFrame"] = Math.Round(each * 10) / 10;
                // The resting rate this PC will be held to, so that analysis
                // never takes more than a fifth of one processor core.
                var spacing = AnalysisPacing.Spacing(0.1, each / 1000, urgent: false);
                report["restingAnalysesPerSecondOnThisPC"] = Math.Round(1 / spacing * 10) / 10;
            }
            catch (Exception error)
            {
                failures.Add("face analysis failed: " + error.Message);
            }
        }
    }
}
