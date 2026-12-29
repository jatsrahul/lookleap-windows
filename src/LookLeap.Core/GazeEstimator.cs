namespace LookLeap.Core;

/// <summary>What the estimator has to say after one step.</summary>
/// <param name="Fresh">
/// True when the estimate was measured in this step. False when this step had
/// nothing to measure (a blink, a lost frame, a face at the border between two
/// displays) and the estimate is the last one, kept for a moment.
/// </param>
/// <param name="Height">
/// How far down the display the look is, smoothed for scrolling. Unlike the
/// estimate's V it may lie above 0 or below 1: someone who starts scrolling
/// while reading the last line must still be able to look lower.
/// </param>
internal sealed record GazeReading(GazeEstimate Estimate, bool Fresh, double Height);

/// <summary>
/// Turns measurements into a <see cref="GazeEstimate"/>, step by step.
///
/// Three things happen here. The measurements are smoothed the way the engine
/// smooths them, so that a resting head gives a resting estimate. The model
/// then says where on the faced display they fall. And the places are watched
/// over time: while they stay within a small radius the user is looking at
/// one place, and the average of that stretch is both calmer and closer to
/// the truth than any single frame.
/// </summary>
internal sealed class GazeEstimator
{
    /// <summary>
    /// A look counts as resting on one place while the estimates stay within
    /// this distance of their running average, as a share of the display's
    /// width. Wide enough for the wobble of a webcam, narrow enough that a
    /// look to another part of the display starts a new stretch.
    /// </summary>
    public const double SteadyRadius = 0.12;
    /// <summary>The stretch must have lasted this long…</summary>
    public const double SteadyTime = 0.35;
    /// <summary>…and hold at least this many measurements, before it is acted on.</summary>
    public const int SteadySamples = 3;
    /// <summary>
    /// Within a stretch the average leans towards the last third of a second,
    /// so that it follows a head that is still settling.
    /// </summary>
    public const double SteadyMemory = 0.3;
    /// <summary>
    /// Steps with nothing to measure are bridged for this long with the last
    /// estimate; the engine gives a blink the same quarter of a second.
    /// </summary>
    public const double GapTolerance = 0.25;
    /// <summary>
    /// The estimate keeps this many points away from the edges of the
    /// display, as a remembered cursor position does.
    /// </summary>
    public const double EdgeInset = 6.0;
    /// <summary>How quickly the height used for scrolling follows the look.</summary>
    public const double HeightMemory = 0.25;
    /// <summary>After this long without a measurement the smoothed height starts afresh.</summary>
    public const double HeightStale = 1.0;

    /// <summary>
    /// A stretch of looking at one place: the running average of the places
    /// measured, since when, and how many measurements went into it.
    /// </summary>
    private sealed class Stretch
    {
        public Stretch(string screenID, double u, double v, double now)
        {
            ScreenID = screenID;
            U = u;
            V = v;
            Since = now;
            last = now;
            Count = 1;
        }

        public string ScreenID { get; }
        public double U { get; private set; }
        public double V { get; private set; }
        public double Since { get; }
        public int Count { get; private set; }
        private double last;

        /// <summary>
        /// True when (u, v) lies within the steady radius of the average.
        /// tall is the display's height divided by its width, so that the
        /// radius is a circle on the display and not an ellipse.
        /// </summary>
        public bool Holds(double u, double v, double tall)
        {
            var du = u - U;
            var dv = (v - V) * tall;
            return Math.Sqrt(du * du + dv * dv) <= SteadyRadius;
        }

        public void Add(double u, double v, double now)
        {
            Count += 1;
            var dt = Numbers.Max(now - last, 0);
            // A plain average over the first few measurements, then one that
            // slowly forgets.
            var share = Numbers.Max(1 / (double)Count, dt / (SteadyMemory + dt));
            U += (u - U) * share;
            V += (v - V) * share;
            last = now;
        }
    }

    private readonly FeatureSmoother smoother = new();
    /// <summary>The stretch of looking at one place that is going on now.</summary>
    private Stretch? stretch;
    /// <summary>
    /// One measurement that fell outside the stretch. It may be a stray
    /// frame, or the first of a look at a new place: the next measurement
    /// tells which.
    /// </summary>
    private Stretch? rival;
    private (string ScreenID, double Value, double At)? height;
    /// <summary>The last estimate that was measured, and when.</summary>
    private (GazeReading Reading, double At)? kept;

    public void Reset()
    {
        smoother.Reset();
        ForgetLook();
    }

    /// <summary>
    /// First half of a step: the frame's measurements, smoothed. Kept apart
    /// from <see cref="Place"/> because the measurements may have to be
    /// corrected (a learned shift of the whole desk) between smoothing and placing.
    /// </summary>
    public double[] Smooth(IReadOnlyList<double> features, double time) => smoother.Smooth(features, time);

    /// <summary>
    /// Second half of a step with a usable frame: where the measurements fall
    /// on the display, which the user is clearly facing.
    /// </summary>
    public GazeReading? Place(
        IReadOnlyList<double> measurements, string screenID, PlaceModel places, ScreenLayout layout, double now)
    {
        if (places.Model(screenID) is not { } place
            || layout.ScreenWithID(screenID) is not { } screen
            || !(screen.Frame.Width > 0 && screen.Frame.Height > 0))
        {
            return Nothing(now);
        }

        var found = place.Model.Distance(measurements, place.Region);
        var u = found.U;
        var v = found.V;

        // Is this the place the user was already looking at?
        var steady = false;
        var tall = screen.Frame.Height / screen.Frame.Width;
        if (stretch is { } current && current.ScreenID == screenID)
        {
            if (current.Holds(u, v, tall))
            {
                current.Add(u, v, now);
                rival = null;
                steady = current.Count >= SteadySamples && now - current.Since >= SteadyTime;
                if (steady)
                {
                    // The average of the stretch is calmer than any one frame.
                    u = current.U;
                    v = current.V;
                }
            }
            else if (rival is { } second && second.ScreenID == screenID && second.Holds(u, v, tall))
            {
                // Two measurements in a row at a new place: the look has moved.
                second.Add(u, v, now);
                stretch = second;
                rival = null;
            }
            else
            {
                // One measurement elsewhere does not end the stretch, but
                // while it is unexplained the look does not count as steady.
                rival = new Stretch(screenID, u, v, now);
            }
        }
        else
        {
            stretch = new Stretch(screenID, u, v, now);
            rival = null;
        }

        // Whole points, a little inside the display, like a remembered cursor position.
        var exact = screen.Frame.Point(u, v);
        var whole = new ScreenPoint(Numbers.Round(exact.X), Numbers.Round(exact.Y));
        var point = screen.Frame.Clamped(whole, inset: EdgeInset);

        var free = place.Model.FreeHeight(measurements, place.Region) ?? found.V;
        if (height is { } smoothed && smoothed.ScreenID == screenID && now - smoothed.At <= HeightStale)
        {
            var dt = Numbers.Max(now - smoothed.At, 0);
            height = (screenID, smoothed.Value + (free - smoothed.Value) * (dt / (HeightMemory + dt)), now);
        }
        else
        {
            height = (screenID, free, now);
        }

        var reading = new GazeReading(
            new GazeEstimate(screenID, point, u, v, steady), Fresh: true, height?.Value ?? free);
        kept = (reading, now);
        return reading;
    }

    /// <summary>
    /// The user has turned away from the displays: nothing that was known
    /// about where they looked holds any longer.
    /// </summary>
    public void ForgetLook()
    {
        stretch = null;
        rival = null;
        height = null;
        kept = null;
    }

    /// <summary>A step with nothing to measure: the last estimate for a short while, then nothing.</summary>
    public GazeReading? Nothing(double now)
    {
        if (kept is not { } last || !(now - last.At <= GapTolerance))
        {
            // Too long ago to stand for where the user looks now.
            kept = null;
            stretch = null;
            rival = null;
            return null;
        }
        return last.Reading with { Fresh = false };
    }
}
