namespace LookLeap.Core.Tests;

// A small model of a person at a desk, used to exercise the whole engine
// without a camera. It is a model, not a recording: it checks that the rules
// behave sensibly under noise, drop-outs and awkward camera positions, and it
// guards against regressions. It cannot prove accuracy on a real face.
//
// This is the Mac engine's simulator, line for line, with the same random
// numbers. Only sin, cos, log and exp come from the machine's own maths
// library, which may differ in the last digit from one system to the next.

internal sealed class SeededRNG
{
    private ulong state;

    public SeededRNG(ulong seed)
    {
        state = unchecked(seed + 0x9E37_79B9_7F4A_7C15UL);
    }

    public ulong Next()
    {
        unchecked
        {
            state += 0x9E37_79B9_7F4A_7C15UL;
            var z = state;
            z = (z ^ (z >> 30)) * 0xBF58_476D_1CE4_E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D0_49BB_1331_11EBUL;
            return z ^ (z >> 31);
        }
    }

    /// <summary>Uniform in 0..&lt;1.</summary>
    public double Uniform() => (double)(Next() >> 11) / (double)(1UL << 53);

    public double Uniform(double a, double b) => a + (b - a) * Uniform();

    /// <summary>Standard normal (Box-Muller).</summary>
    public double Normal()
    {
        var u1 = Numbers.Max(Uniform(), 1e-12);
        var u2 = Uniform();
        return Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2);
    }

    public int Pick(int n) => Math.Min((int)(Uniform() * n), n - 1);
}

/// <summary>
/// A display as the person sees it: a rectangle of viewing angles, in degrees.
/// Azimuth grows to the person's right, elevation grows upward.
/// </summary>
internal sealed record SimScreen(ScreenInfo Info, (double Lower, double Upper) Azimuth, (double Lower, double Upper) Elevation)
{
    public (double Az, double El) Angles(double u, double v)
    {
        var az = Azimuth.Lower + u * (Azimuth.Upper - Azimuth.Lower);
        // v = 0 is the top edge.
        var el = Elevation.Upper - v * (Elevation.Upper - Elevation.Lower);
        return (az, el);
    }
}

internal sealed record SensorNoise
{
    public double Yaw { get; init; } = 1.5 * Math.PI / 180;
    public double Pitch { get; init; } = 2.0 * Math.PI / 180;
    public double NoseX { get; init; } = 0.015;
    public double NoseY { get; init; } = 0.02;
    public double EyeX { get; init; } = 0.04;
    public double EyeY { get; init; } = 0.05;
}

internal sealed record Desk
{
    public required string Name { get; init; }
    public required IReadOnlyList<SimScreen> Screens { get; init; }
    /// <summary>Where the camera sits, as viewing angles from the person's head.</summary>
    public double CameraAz { get; init; }
    public double CameraEl { get; init; }
    /// <summary>Share of a gaze shift done by the head; the eyes do the rest.</summary>
    public double HeadShareX { get; init; } = 0.7;
    public double HeadShareY { get; init; } = 0.6;
    public SensorNoise Noise { get; init; } = new();
    /// <summary>
    /// If set, the detector's own yaw/pitch come in steps of this size (radians),
    /// as some detector versions report them.
    /// </summary>
    public double? PoseStep { get; init; }
    /// <summary>Probability that a frame has no usable face.</summary>
    public double Dropout { get; init; }
    /// <summary>Slow change of posture: amplitude in degrees.</summary>
    public double PostureDrift { get; init; } = 2.0;
    /// <summary>
    /// A sudden change of posture on top of the slow one (the person leans
    /// back, or rolls the chair along): from After seconds into the session
    /// the head sits Azimuth degrees further round, as the camera sees it.
    /// </summary>
    public (double After, double Azimuth)? PostureShift { get; init; }

    public ScreenLayout Layout => new(Screens.Select(s => s.Info));

    private static SimScreen Screen(
        string id, double x, double y, double w, double h, (double, double) az, (double, double) el) =>
        new(new ScreenInfo(id, id, new ScreenRect(x, y, w, h)), az, el);

    /// <summary>Two 27-inch displays side by side, camera on top of the left one.</summary>
    public static Desk TwoSideBySide => new()
    {
        Name = "two_side_by_side",
        Screens =
        [
            Screen("L", 0, 0, 2560, 1440, (-48, 0), (-14, 14)),
            Screen("R", 2560, 0, 2560, 1440, (0, 48), (-14, 14)),
        ],
        CameraAz = -24,
        CameraEl = 16,
    };

    /// <summary>Three displays in an arc, camera on the middle one.</summary>
    public static Desk ThreeScreens => new()
    {
        Name = "three_screens",
        Screens =
        [
            Screen("L", 0, 0, 1920, 1080, (-66, -22), (-12, 12)),
            Screen("M", 1920, 0, 2560, 1440, (-22, 22), (-13, 13)),
            Screen("R", 4480, 0, 1920, 1080, (22, 66), (-12, 12)),
        ],
        CameraAz = 0,
        CameraEl = 15,
    };

    /// <summary>A laptop under an external display, camera in the laptop lid.</summary>
    public static Desk LaptopBelowMonitor => new()
    {
        Name = "laptop_below_monitor",
        Screens =
        [
            Screen("TOP", 0, 0, 2560, 1440, (-24, 24), (0, 27)),
            Screen("LAPTOP", 560, 1440, 1440, 900, (-14, 14), (-24, -6)),
        ],
        CameraAz = 0,
        CameraEl = -5,
    };

    /// <summary>
    /// A laptop on the left with an external display on the right, camera in
    /// the laptop lid, so the camera is far from the middle of the desk.
    /// </summary>
    public static Desk CameraOffCentre => new()
    {
        Name = "camera_off_centre",
        Screens =
        [
            Screen("LAPTOP", 0, 300, 1440, 900, (-40, -12), (-20, -2)),
            Screen("EXT", 1440, 0, 2560, 1440, (-10, 38), (-12, 16)),
        ],
        CameraAz = -26,
        CameraEl = -1,
    };
}

/// <summary>The person: where they look, and where the head has got to.</summary>
internal sealed class SimUser
{
    public double GazeAz;
    public double GazeEl;
    public double HeadAz;
    public double HeadEl;
    public double Time;
    /// <summary>The head follows the eyes with this time constant.</summary>
    public double HeadTau = 0.16;

    public void Look(double az, double el)
    {
        GazeAz = az;
        GazeEl = el;
    }

    public void Advance(double t, Desk desk)
    {
        var dt = Numbers.Max(t - Time, 0);
        Time = t;
        var k = 1 - Math.Exp(-dt / HeadTau);
        HeadAz += (desk.HeadShareX * GazeAz - HeadAz) * k;
        HeadEl += (desk.HeadShareY * GazeEl - HeadEl) * k;
    }

    public double[] Features(Desk desk, SeededRNG rng)
    {
        var rad = Math.PI / 180;
        var drift = desk.PostureDrift * Math.Sin(2 * Math.PI * Time / 300);
        var seenAz = HeadAz + drift;
        if (desk.PostureShift is { } shift && Time >= shift.After) seenAz += shift.Azimuth;
        // The camera measures the head relative to its own line of sight.
        var yawTrue = (seenAz - desk.CameraAz) * rad;
        var pitchTrue = (HeadEl + 0.5 * drift - desk.CameraEl) * rad;
        var yaw = yawTrue + desk.Noise.Yaw * rng.Normal();
        var pitch = pitchTrue + desk.Noise.Pitch * rng.Normal();
        if (desk.PoseStep is { } step)
        {
            yaw = Numbers.Round(yaw / step) * step;
            pitch = Numbers.Round(pitch / step) * step;
        }
        var noseX = 0.6 * Math.Sin(yawTrue) + desk.Noise.NoseX * rng.Normal();
        var noseY = 0.55 + 0.6 * Math.Sin(pitchTrue) + desk.Noise.NoseY * rng.Normal();
        // The eyes cover whatever the head has not yet done.
        var eyeAz = GazeAz - HeadAz;
        var eyeEl = GazeEl - HeadEl;
        var eyeX = 0.35 * (eyeAz / 45) + desk.Noise.EyeX * rng.Normal();
        var eyeY = 0.25 * (eyeEl / 30) + desk.Noise.EyeY * rng.Normal();
        return [yaw, pitch, noseX, noseY, eyeX, eyeY];
    }
}

/// <summary>
/// Where the person looks. Screen is the index of a display, with the place
/// on it; Screen null means away from every screen (a phone on the desk, a
/// colleague, the door) at the angles Az and El.
/// </summary>
internal sealed record Looking(int? Screen, double U, double V, double Az, double El)
{
    public static Looking At(int screen, double u, double v) => new(screen, u, v, 0, 0);
    public static Looking Away(double az, double el) => new(null, 0, 0, az, el);
}

/// <param name="IsGlance">A glance too short to be meant as "work there now".</param>
internal sealed record Segment(double Start, double End, Looking Looking, bool IsGlance = false);

internal sealed class SimResult
{
    public int Opportunities;
    public int Followed;
    /// <summary>Jumps to a screen the person was not looking at.</summary>
    public int StrayJumps;
    /// <summary>
    /// Jumps to a screen the head merely swept across on the way to another
    /// one, corrected within the same look.
    /// </summary>
    public int TransitHops;
    public int GlanceJumps;
    public List<double> Latencies = [];
    public double Hours;
    public CalibrationGrade Grade = CalibrationGrade.Poor;
    public string FeatureSet = "";
    /// <summary>
    /// Every look the cursor should have followed: when it began and whether
    /// the engine followed it.
    /// </summary>
    public List<(double Start, bool Followed)> Looks = [];
    /// <summary>Times the person gave up waiting and moved the cursor across by hand.</summary>
    public int HandMoves;
    /// <summary>Dots the engine learned during the session.</summary>
    public int LearnedDots;
    /// <summary>The engine's own count at the end of the session.</summary>
    public JumpStats Stats;

    public double Accuracy => Opportunities == 0 ? 1 : (double)Followed / Opportunities;
    public double StrayPerHour => Hours > 0 ? StrayJumps / Hours : 0;

    /// <summary>Followed looks and all looks among those that began at <paramref name="start"/> seconds or later.</summary>
    public (int Followed, int Opportunities) FollowedFrom(double start)
    {
        var late = Looks.Where(look => look.Start >= start).ToArray();
        return (late.Count(look => look.Followed), late.Length);
    }

    public double Percentile(double p)
    {
        if (Latencies.Count == 0) return 0;
        var sorted = Latencies.ToArray();
        Array.Sort(sorted);
        return sorted[Math.Min((int)(p * sorted.Length), sorted.Length - 1)];
    }
}

/// <summary>Lets a test watch a simulated session from the outside.</summary>
internal sealed class SimObserver
{
    /// <summary>Called once with everything the camera recorded during calibration.</summary>
    public Action<CalibrationRecorder> Calibrated = _ => { };
    /// <summary>
    /// Called after every engine step with what went in, what came out and
    /// the engine's statistics at that moment.
    /// </summary>
    public Action<FaceSample?, double, EngineContext, EngineOutput, JumpStats> Stepped = (_, _, _, _, _) => { };
}

internal static class DeskSimulator
{
    /// <summary>Looks at every calibration dot in turn, as the calibration window asks.</summary>
    public static TrainingResult Calibrate(Desk desk, SeededRNG rng, bool quick = false) =>
        GazeModel.Train(Record(desk, rng, quick));

    /// <summary>The camera frames of a calibration, before anything is fitted to them.</summary>
    public static CalibrationRecorder Record(Desk desk, SeededRNG rng, bool quick = false)
    {
        var points = CalibrationPlan.PointsFor(desk.Layout, quick);
        var recorder = new CalibrationRecorder(points);
        var user = new SimUser();
        var t = 0.0;
        for (var index = 0; index < points.Count; index++)
        {
            var point = points[index];
            var screen = desk.Screens.FirstOrDefault(s => s.Info.Id == point.ScreenID);
            if (screen is null) continue;
            var (az, el) = screen.Angles(point.U, point.V);
            user.Look(az, el);
            t += 0.8;  // settle
            user.Advance(t, desk);
            for (var frame = 0; frame < 24; frame++)
            {
                t += 0.05;
                user.Advance(t, desk);
                if (rng.Uniform() < desk.Dropout) continue;
                recorder.Add(new FaceSample(t, user.Features(desk, rng)), index);
            }
        }
        return recorder;
    }

    /// <summary>
    /// A working session: long looks at one screen, short glances at another,
    /// and now and then a look at something that is not a screen.
    /// </summary>
    public static List<Segment> Script(Desk desk, double minutes, SeededRNG rng)
    {
        var segments = new List<Segment>();
        var t = 0.0;
        var current = 0;
        var end = minutes * 60;
        while (t < end)
        {
            var roll = rng.Uniform();
            if (roll < 0.12)
            {
                // Phone on the desk in front of the keyboard, or someone at the door.
                var phone = rng.Uniform() < 0.7;
                var az = phone ? rng.Uniform(-15, 15) : (rng.Uniform() < 0.5 ? -95.0 : 95.0);
                var el = phone ? rng.Uniform(-60, -48) : rng.Uniform(-5, 10);
                var d = rng.Uniform(1.0, 4.0);
                segments.Add(new Segment(t, t + d, Looking.Away(az, el)));
                t += d;
            }
            else if (roll < 0.27 && desk.Screens.Count > 1)
            {
                var other = rng.Pick(desk.Screens.Count);
                if (other == current) other = (other + 1) % desk.Screens.Count;
                var d = rng.Uniform(0.06, 0.12);
                var glanceU = rng.Uniform(0.2, 0.8);
                var glanceV = rng.Uniform(0.2, 0.8);
                segments.Add(new Segment(t, t + d, Looking.At(other, glanceU, glanceV), IsGlance: true));
                t += d;
                // Back to where the person was working.
                var back = rng.Uniform(1.5, 5);
                var backU = rng.Uniform(0.1, 0.9);
                var backV = rng.Uniform(0.1, 0.9);
                segments.Add(new Segment(t, t + back, Looking.At(current, backU, backV)));
                t += back;
            }
            else
            {
                if (rng.Uniform() < 0.6 && desk.Screens.Count > 1)
                {
                    var next = rng.Pick(desk.Screens.Count);
                    if (next == current) next = (next + 1) % desk.Screens.Count;
                    current = next;
                }
                var d = rng.Uniform(2.0, 12.0);
                var u = rng.Uniform(0.05, 0.95);
                var v = rng.Uniform(0.05, 0.95);
                segments.Add(new Segment(t, t + d, Looking.At(current, u, v)));
                t += d;
            }
        }
        return segments;
    }

    /// <summary>
    /// One working session. With <paramref name="handAfter"/> set, the person does
    /// what people do when the cursor has not come: after that many seconds of
    /// looking at a display without the cursor following, they move it there by hand.
    /// </summary>
    public static SimResult Run(
        Desk desk, double minutes, ulong seed, LookLeapSettings? settings = null,
        double? handAfter = null, SimObserver? observer = null)
    {
        var rng = new SeededRNG(seed);
        var result = new SimResult { Hours = minutes / 60 };
        var recorder = Record(desk, rng);
        observer?.Calibrated(recorder);
        var fit = GazeModel.Train(recorder);
        if (!fit.IsSuccess) return result;
        result.Grade = fit.Quality.Grade;
        result.FeatureSet = fit.Quality.FeatureSet;
        var layout = desk.Layout;
        var profile = new CalibrationProfile(
            layout.Signature, "sim", DateTimeOffset.UnixEpoch, fit.Model, fit.Quality);
        var engine = new LookLeapEngine(settings ?? new LookLeapSettings(), profile);
        var segments = Script(desk, minutes, rng);
        var user = new SimUser();
        var cursor = desk.Screens[0].Info.Frame.Center;
        var t = 0.0;
        var index = 0;
        (int Screen, double Since, int Look)? pending = null;
        // When the person last took the mouse to move the cursor across.
        double? handMovedAt = null;

        void Apply(Segment segment)
        {
            if (segment.Looking.Screen is { } i)
            {
                var (az, el) = desk.Screens[i].Angles(segment.Looking.U, segment.Looking.V);
                user.Look(az, el);
            }
            else
            {
                user.Look(segment.Looking.Az, segment.Looking.El);
            }
        }

        Apply(segments[0]);
        while (index < segments.Count)
        {
            var segment = segments[index];
            if (t >= segment.End)
            {
                // The look ended without the cursor following: a miss.
                pending = null;
                index += 1;
                if (index >= segments.Count) break;
                var next = segments[index];
                Apply(next);
                if (next.Looking.Screen is { } i && !next.IsGlance && next.End - next.Start >= 1.0)
                {
                    if (layout.ScreenContaining(cursor)?.Id != desk.Screens[i].Info.Id)
                    {
                        result.Opportunities += 1;
                        result.Looks.Add((next.Start, false));
                        pending = (i, next.Start, result.Looks.Count - 1);
                    }
                }
                continue;
            }
            user.Advance(t, desk);
            if (handAfter is { } wait && pending is { } waiting && t - waiting.Since >= wait
                && segment.Looking.Screen is not null)
            {
                // The cursor has not come. The person reaches for the mouse
                // and puts the cursor where they are looking.
                var exact = desk.Screens[waiting.Screen].Info.Frame.Point(segment.Looking.U, segment.Looking.V);
                cursor = new ScreenPoint(Numbers.Round(exact.X), Numbers.Round(exact.Y));
                handMovedAt = t;
                result.HandMoves += 1;
                pending = null;
            }
            FaceSample? sample = null;
            if (rng.Uniform() >= desk.Dropout)
            {
                sample = new FaceSample(t, user.Features(desk, rng));
            }
            var activity = HandActivity.Idle;
            if (handMovedAt is { } moved)
            {
                // The hand stays on the mouse for a second, then lets go. From
                // then on the system's "seconds since the mouse moved" counts up.
                activity = activity with { SecondsSinceMouseMove = Numbers.Max(0, t - (moved + 1.0)) };
            }
            var context = new EngineContext(layout, cursor, activity);
            var output = engine.Step(sample, t, context);
            if (output.LearnedProfile is not null) result.LearnedDots += 1;
            observer?.Stepped(sample, t, context, output, engine.Stats);
            if (output.Jump is { } jump)
            {
                cursor = jump.Point;
                var intended = segment.Looking.Screen;
                if (intended is { } i && desk.Screens[i].Info.Id == jump.ScreenID)
                {
                    if (segment.IsGlance)
                    {
                        result.GlanceJumps += 1;
                    }
                    else if (pending is { } p && p.Screen == i)
                    {
                        result.Followed += 1;
                        result.Looks[p.Look] = (result.Looks[p.Look].Start, true);
                        result.Latencies.Add(t - p.Since);
                        pending = null;
                    }
                    // Otherwise: back to the screen being worked on after a
                    // glance took the cursor away. Correct, not an opportunity.
                }
                else if (intended is not null && !segment.IsGlance && t - segment.Start < 0.7)
                {
                    result.TransitHops += 1;
                }
                else
                {
                    result.StrayJumps += 1;
                }
            }
            t += output.NextInterval;
        }
        result.Stats = engine.Stats;
        return result;
    }
}
