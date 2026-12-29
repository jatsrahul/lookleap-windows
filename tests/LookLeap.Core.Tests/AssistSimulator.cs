namespace LookLeap.Core.Tests;

// The parts of the Mac app's AssistSimulator.swift that the behaviour tests
// need: a calibration with any number of dots, and a pair of eyelids. (The
// measurements made with it on the Mac are not repeated here.)

internal static class AssistSimulator
{
    /// <summary>
    /// The camera frames of a calibration at the asked level of detail. With
    /// Standard this is <see cref="DeskSimulator.Record"/>, frame for frame.
    /// </summary>
    public static CalibrationRecorder Record(Desk desk, SeededRNG rng, CalibrationDetail detail)
    {
        var points = CalibrationPlan.Points(desk.Layout, detail);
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

    public static CalibrationProfile? Profile(Desk desk, SeededRNG rng, CalibrationDetail detail)
    {
        var fit = GazeModel.Train(Record(desk, rng, detail));
        return fit.IsSuccess
            ? new CalibrationProfile(desk.Layout.Signature, "sim", DateTimeOffset.UnixEpoch, fit.Model, fit.Quality)
            : null;
    }

    /// <summary>One blink of a simulated eyelid: it comes down, stays down, comes up.</summary>
    /// <param name="Down">Seconds the lid takes to come down.</param>
    /// <param name="Shut">Seconds it stays down.</param>
    /// <param name="Up">Seconds it takes to come back up.</param>
    /// <param name="Depth">How far it comes down: 1 closes the eye, less is a partial blink.</param>
    public sealed record LidBlink(double Start, double Down, double Shut, double Up, double Depth)
    {
        public double End => Start + Down + Shut + Up;

        /// <summary>How far down the lid is at a time: 0 open, 1 closed.</summary>
        public double Closure(double t)
        {
            var x = t - Start;
            if (x <= 0 || x >= Down + Shut + Up) return 0;
            if (x < Down)
            {
                // Slow, fast, slow.
                var s = x / Down;
                return Depth * s * s * (3 - 2 * s);
            }
            if (x < Down + Shut) return Depth;
            // Up quickly at first, then ever more slowly: the last bit of
            // opening takes as long as all the rest.
            var r = (x - Down - Shut) / Up;
            return Depth * (1 - r) * (1 - r);
        }
    }
}
