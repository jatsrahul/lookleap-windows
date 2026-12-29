namespace LookLeap.Core;

/// <summary>
/// A named subset of the features. Calibration tries each one and keeps the
/// subset that predicts held-back calibration dots best for this user, camera
/// and lighting.
/// </summary>
public sealed class FeatureSet : IEquatable<FeatureSet>
{
    public FeatureSet(string name, IEnumerable<GazeFeature> features)
    {
        Name = name;
        Features = features.ToArray();
    }

    public string Name { get; }
    public IReadOnlyList<GazeFeature> Features { get; }

    /// <summary>
    /// In order of preference when two sets score the same: head direction is
    /// the steadiest signal a webcam gives, eye position the noisiest.
    /// </summary>
    public static readonly IReadOnlyList<FeatureSet> Candidates =
    [
        new("head", [GazeFeature.Yaw, GazeFeature.Pitch, GazeFeature.NoseX, GazeFeature.NoseY]),
        new("head+eyes", [GazeFeature.Yaw, GazeFeature.Pitch, GazeFeature.NoseX, GazeFeature.NoseY, GazeFeature.EyeX, GazeFeature.EyeY]),
        new("pose", [GazeFeature.Yaw, GazeFeature.Pitch]),
        new("landmarks", [GazeFeature.NoseX, GazeFeature.NoseY]),
        new("pose+eyes", [GazeFeature.Yaw, GazeFeature.Pitch, GazeFeature.EyeX, GazeFeature.EyeY]),
        new("landmarks+eyes", [GazeFeature.NoseX, GazeFeature.NoseY, GazeFeature.EyeX, GazeFeature.EyeY]),
    ];

    public bool Equals(FeatureSet? other) =>
        other is not null && Name == other.Name && Numbers.SameValues(Features, other.Features);

    public override bool Equals(object? obj) => Equals(obj as FeatureSet);
    public override int GetHashCode() => HashCode.Combine(Name, Numbers.Hash(Features));
}

/// <summary>
/// What "looking at this screen" looks like to the camera.
///
/// While the user looks from one edge of a screen to the other, each
/// measurement changes roughly in a straight line. So a screen is a flat patch
/// in measurement space: <see cref="Origin"/> is what the camera sees for the
/// top-left corner, <see cref="AlongU"/> what changes on the way to the right
/// edge and <see cref="AlongV"/> on the way to the bottom edge. All three are
/// fitted to the calibration dots of that screen only, so nothing is assumed
/// about how the displays are arranged or where the camera sits.
/// </summary>
public sealed class ScreenRegion : IEquatable<ScreenRegion>
{
    public ScreenRegion(
        string screenID, IReadOnlyList<double> origin, IReadOnlyList<double> alongU, IReadOnlyList<double> alongV,
        bool isPatch, IEnumerable<IReadOnlyList<double>> dots)
    {
        ScreenID = screenID;
        Origin = origin.ToArray();
        AlongU = alongU.ToArray();
        AlongV = alongV.ToArray();
        IsPatch = isPatch;
        Dots = dots.Select(dot => (IReadOnlyList<double>)dot.ToArray()).ToArray();
    }

    public string ScreenID { get; }
    public IReadOnlyList<double> Origin { get; }
    public IReadOnlyList<double> AlongU { get; }
    public IReadOnlyList<double> AlongV { get; }
    /// <summary>False when the screen had too few dots for a patch; <see cref="Dots"/> is used instead.</summary>
    public bool IsPatch { get; }
    public IReadOnlyList<IReadOnlyList<double>> Dots { get; }

    public bool Equals(ScreenRegion? other) =>
        other is not null && ScreenID == other.ScreenID && IsPatch == other.IsPatch
        && Numbers.SameValues(Origin, other.Origin) && Numbers.SameValues(AlongU, other.AlongU)
        && Numbers.SameValues(AlongV, other.AlongV) && Dots.Count == other.Dots.Count
        && Dots.Zip(other.Dots).All(pair => Numbers.SameValues(pair.First, pair.Second));

    public override bool Equals(object? obj) => Equals(obj as ScreenRegion);
    public override int GetHashCode() => HashCode.Combine(ScreenID, IsPatch, Numbers.Hash(Origin), Dots.Count);
}

/// <summary>The answer for one camera frame.</summary>
/// <param name="Best">The screen the measurements are closest to.</param>
/// <param name="BestDistance">
/// Distance to that screen, in units of measurement noise. Close to zero while the user looks at it.
/// </param>
/// <param name="Separation">
/// How much nearer <paramref name="Best"/> is than the runner-up, in units of measurement noise.
/// Small at the bezel between two screens.
/// </param>
/// <param name="OnScreen">True when the measurements lie on <paramref name="Best"/> or within a small margin of it.</param>
/// <param name="Away">
/// True when the measurements are far from every screen: the user is looking at a phone,
/// the keyboard or someone else in the room.
/// </param>
public sealed record Classification(
    string Best, double BestDistance, string? Second, double SecondDistance,
    double Separation, bool OnScreen, bool Away);

/// <summary>What a finished calibration came to: a model with its grade, or the reason there is none.</summary>
public sealed class TrainingResult
{
    private TrainingResult(GazeModel? model, CalibrationQuality? quality, CalibrationError? error)
    {
        Model = model;
        Quality = quality;
        Error = error;
    }

    public GazeModel? Model { get; }
    public CalibrationQuality? Quality { get; }
    public CalibrationError? Error { get; }

    [System.Diagnostics.CodeAnalysis.MemberNotNullWhen(true, nameof(Model), nameof(Quality))]
    [System.Diagnostics.CodeAnalysis.MemberNotNullWhen(false, nameof(Error))]
    public bool IsSuccess => Error is null;

    public static TrainingResult Success(GazeModel model, CalibrationQuality quality) => new(model, quality, null);
    public static TrainingResult Failure(CalibrationError error) => new(null, null, error);
}

/// <summary>Decides which screen a set of measurements belongs to.</summary>
public sealed class GazeModel : IEquatable<GazeModel>
{
    internal GazeModel(
        IReadOnlyList<TargetStats> targets, IReadOnlyList<ScreenRegion> regions, IReadOnlyList<int> activeFeatures,
        IReadOnlyList<double> scale, string featureSetName, double typicalSpan)
    {
        Targets = targets.ToArray();
        Regions = regions.ToArray();
        ActiveFeatures = activeFeatures.ToArray();
        Scale = scale.ToArray();
        FeatureSetName = featureSetName;
        TypicalSpan = typicalSpan;
    }

    public IReadOnlyList<TargetStats> Targets { get; }
    public IReadOnlyList<ScreenRegion> Regions { get; }
    /// <summary>Numeric values of the <see cref="GazeFeature"/> cases in use.</summary>
    public IReadOnlyList<int> ActiveFeatures { get; }
    /// <summary>
    /// Measurement noise per feature, in <see cref="GazeFeature"/> order: how much each value
    /// wobbled while the user held still on a dot.
    /// </summary>
    public IReadOnlyList<double> Scale { get; }
    public string FeatureSetName { get; }
    /// <summary>Fallback size of a screen in noise units, for screens without a patch.</summary>
    public double TypicalSpan { get; }

    /// <summary>
    /// Lower bounds on the noise, in the feature's own unit. However still the
    /// user sat during calibration, a webcam is never steadier than this.
    /// </summary>
    internal static readonly double[] AbsoluteFloor = [0.02, 0.02, 0.02, 0.02, 0.02, 0.02];
    /// <summary>A frame counts as "on" a screen within this share of the screen's diagonal…</summary>
    internal const double OnScreenFraction = 0.10;
    /// <summary>…or within this many noise units, whichever is larger.</summary>
    internal const double OnScreenMinimum = 3.0;
    /// <summary>Beyond this share of the diagonal from every screen the user is looking away.</summary>
    internal const double AwayFraction = 0.35;
    internal const double AwayMinimum = 6.0;

    /// <summary>
    /// At most this many learned dots are kept per screen. A newer dot says
    /// more about how the user sits today than an older one, so the oldest go
    /// first. Calibration dots are never dropped.
    /// </summary>
    public const int LearnedDotsPerScreen = 30;

    public IReadOnlyList<string> ScreenIDs => Regions.Select(r => r.ScreenID).ToArray();

    // Fitting

    /// <summary>
    /// Builds a model from per-dot statistics. Returns null when the dots do not
    /// cover at least two screens or no feature tells the dots apart.
    /// </summary>
    public static GazeModel? Fit(IReadOnlyList<TargetStats> targets, FeatureSet featureSet)
    {
        var order = new List<string>();
        foreach (var t in targets)
        {
            if (!order.Contains(t.ScreenID)) order.Add(t.ScreenID);
        }
        if (order.Count < 2) return null;

        const int n = GazeFeatures.Count;
        var scale = new double[n];
        Array.Fill(scale, 1.0);
        var active = new List<int>();
        var degrees = 0;
        foreach (var t in targets) degrees += Math.Max(t.Count - 1, 0);
        for (var i = 0; i < n; i++)
        {
            var pooled = 0.0;
            if (degrees > 0)
            {
                foreach (var t in targets) pooled += (double)Math.Max(t.Count - 1, 0) * t.Variance[i];
                pooled /= degrees;
            }
            var noise = Math.Sqrt(pooled);
            var means = targets.Select(t => t.Mean[i]).ToArray();
            var range = (Numbers.Largest(means) ?? 0) - (Numbers.Smallest(means) ?? 0);
            scale[i] = Numbers.Max(noise, AbsoluteFloor[i]);
            // A feature whose dots differ by less than its own noise only adds noise.
            var carriesSignal = range > 1e-9 && range >= noise;
            // A real measurement always wobbles a little. One that is exactly
            // constant on most dots while differing between dots is coming in
            // coarse steps (some detector versions report head pose that way)
            // and would put screen borders where the steps are.
            var frozen = targets.Count(t => t.Count > 1 && t.Variance[i] < 1e-12);
            var comesInSteps = range > 1e-9 && frozen * 2 > targets.Count;
            if (carriesSignal && !comesInSteps && featureSet.Features.Any(f => (int)f == i))
            {
                active.Add(i);
            }
        }
        if (active.Count == 0) return null;

        var regions = new List<ScreenRegion>();
        foreach (var id in order)
        {
            regions.Add(RegionFor(id, targets.Where(t => t.ScreenID == id).ToArray()));
        }

        double typicalSpan;
        var spans = regions.Where(r => r.IsPatch).Select(r => SpanOf(r, active, scale, 0)).ToArray();
        if (spans.Length > 0)
        {
            typicalSpan = Numbers.Median(spans);
        }
        else
        {
            // Dots only (one dot per screen): use the spacing between screens.
            var nearest = new List<double>();
            for (var i = 0; i < targets.Count; i++)
            {
                var best = double.PositiveInfinity;
                for (var j = 0; j < targets.Count; j++)
                {
                    if (i == j) continue;
                    best = Numbers.Min(best, ScaledDistance(targets[i].Mean, targets[j].Mean, active, scale));
                }
                if (double.IsFinite(best)) nearest.Add(best);
            }
            typicalSpan = Numbers.Median(nearest);
        }
        return new GazeModel(targets, regions, active, scale, featureSet.Name, typicalSpan);
    }

    /// <summary>Least-squares plane through the dots of one screen, feature by feature.</summary>
    internal static ScreenRegion RegionFor(string id, IReadOnlyList<TargetStats> dots)
    {
        const int n = GazeFeatures.Count;
        var fallback = new ScreenRegion(
            id, new double[n], new double[n], new double[n], isPatch: false, dots.Select(d => d.Mean));
        if (dots.Count < 3) return fallback;
        // Normal equations for value = a + b*u + c*v.
        var m = new[] { new double[3], new double[3], new double[3] };
        foreach (var d in dots)
        {
            double[] x = [1.0, d.U, d.V];
            for (var r = 0; r < 3; r++)
            {
                for (var c = 0; c < 3; c++) m[r][c] += x[r] * x[c];
            }
        }
        var origin = new double[n];
        var alongU = new double[n];
        var alongV = new double[n];
        for (var i = 0; i < n; i++)
        {
            double[] rhs = [0.0, 0.0, 0.0];
            foreach (var d in dots)
            {
                rhs[0] += d.Mean[i];
                rhs[1] += d.U * d.Mean[i];
                rhs[2] += d.V * d.Mean[i];
            }
            var solution = Numbers.Solve3(m, rhs);
            if (solution is null) return fallback;
            origin[i] = solution[0];
            alongU[i] = solution[1];
            alongV[i] = solution[2];
        }
        return new ScreenRegion(id, origin, alongU, alongV, isPatch: true, dots.Select(d => d.Mean));
    }

    // Distances

    private static double ScaledDistance(
        IReadOnlyList<double> a, IReadOnlyList<double> b, IReadOnlyList<int> active, IReadOnlyList<double> scale)
    {
        var sum = 0.0;
        foreach (var i in active)
        {
            var d = (a[i] - b[i]) / scale[i];
            sum += d * d;
        }
        return Math.Sqrt(sum);
    }

    private static double SpanOf(
        ScreenRegion region, IReadOnlyList<int> active, IReadOnlyList<double> scale, double typicalSpan)
    {
        if (!region.IsPatch) return typicalSpan;
        var plus = 0.0;
        var minus = 0.0;
        foreach (var i in active)
        {
            var u = region.AlongU[i] / scale[i];
            var v = region.AlongV[i] / scale[i];
            plus += (u + v) * (u + v);
            minus += (u - v) * (u - v);
        }
        return Math.Sqrt(Numbers.Max(plus, minus));
    }

    internal double ScaledDistance(IReadOnlyList<double> a, IReadOnlyList<double> b) =>
        ScaledDistance(a, b, ActiveFeatures, Scale);

    /// <summary>The diagonal of a screen's patch, in noise units.</summary>
    internal double SpanOf(ScreenRegion region) => SpanOf(region, ActiveFeatures, Scale, TypicalSpan);

    /// <summary>
    /// How far from a screen, in noise units, a frame may lie and still count
    /// as "on" it.
    /// </summary>
    internal double OnScreenLimit(ScreenRegion region) =>
        Numbers.Max(OnScreenFraction * SpanOf(region), OnScreenMinimum);

    /// <summary>
    /// What the camera is expected to measure while the user looks at
    /// position (u, v) of a screen, or null for a screen without a patch.
    /// </summary>
    internal double[]? Expected(ScreenRegion region, double u, double v)
    {
        if (!region.IsPatch) return null;
        var values = new double[GazeFeatures.Count];
        for (var i = 0; i < values.Length; i++)
        {
            values[i] = region.Origin[i] + u * region.AlongU[i] + v * region.AlongV[i];
        }
        return values;
    }

    /// <summary>
    /// How far down a display's patch the measurements fall when the answer is
    /// free to lie beyond the top or the bottom edge (below 0 or above 1).
    /// <see cref="Distance"/> answers the same question but stops at the edges.
    /// Null for a display without a patch, or one whose patch is so thin that
    /// across and down cannot be told apart.
    /// </summary>
    internal double? FreeHeight(IReadOnlyList<double> features, ScreenRegion region)
    {
        if (!region.IsPatch) return null;
        // The same least-squares problem as in Distance, solved without the
        // limits of the unit square.
        double gu = 0.0, gv = 0.0, suu = 0.0, svv = 0.0, suv = 0.0;
        foreach (var i in ActiveFeatures)
        {
            var g = (features[i] - region.Origin[i]) / Scale[i];
            var bu = region.AlongU[i] / Scale[i];
            var bv = region.AlongV[i] / Scale[i];
            gu += g * bu;
            gv += g * bv;
            suu += bu * bu;
            svv += bv * bv;
            suv += bu * bv;
        }
        var det = suu * svv - suv * suv;
        if (!(det > 1e-9 * Numbers.Max(suu * svv, 1e-12))) return null;
        return (gv * suu - gu * suv) / det;
    }

    /// <summary>
    /// How different the camera's measurements are for two places on one
    /// display, in units of measurement noise. A display that fills little
    /// of what the camera can tell apart (a small or distant one) gives small
    /// numbers even for places far apart on it. Null for a display without a patch.
    /// </summary>
    internal double? NoiseUnits((double U, double V) a, (double U, double V) b, ScreenRegion region)
    {
        if (!region.IsPatch) return null;
        var sum = 0.0;
        foreach (var i in ActiveFeatures)
        {
            var d = ((a.U - b.U) * region.AlongU[i] + (a.V - b.V) * region.AlongV[i]) / Scale[i];
            sum += d * d;
        }
        return Math.Sqrt(sum);
    }

    /// <summary>
    /// Distance from the measurements to the nearest point of the screen, in
    /// noise units, and where on the screen (u, v in 0...1) that point is.
    /// </summary>
    internal (double Distance, double U, double V) Distance(IReadOnlyList<double> features, ScreenRegion region)
    {
        if (!region.IsPatch)
        {
            var nearest = double.PositiveInfinity;
            foreach (var dot in region.Dots) nearest = Numbers.Min(nearest, ScaledDistance(features, dot));
            return (nearest, 0.5, 0.5);
        }
        // Minimise |g - bu*u - bv*v|^2 over the unit square.
        double gg = 0.0, gu = 0.0, gv = 0.0, suu = 0.0, svv = 0.0, suv = 0.0;
        foreach (var i in ActiveFeatures)
        {
            var g = (features[i] - region.Origin[i]) / Scale[i];
            var bu = region.AlongU[i] / Scale[i];
            var bv = region.AlongV[i] / Scale[i];
            gg += g * g;
            gu += g * bu;
            gv += g * bv;
            suu += bu * bu;
            svv += bv * bv;
            suv += bu * bv;
        }
        double Cost(double u, double v) =>
            gg - 2 * u * gu - 2 * v * gv + u * u * suu + 2 * u * v * suv + v * v * svv;
        static double Clamp(double x) => Numbers.Min(Numbers.Max(x, 0), 1);

        var bestCost = double.PositiveInfinity;
        var bestU = 0.5;
        var bestV = 0.5;
        void Consider(double u, double v)
        {
            var c = Cost(u, v);
            if (c < bestCost)
            {
                bestCost = c;
                bestU = u;
                bestV = v;
            }
        }
        var det = suu * svv - suv * suv;
        if (det > 1e-9 * Numbers.Max(suu * svv, 1e-12))
        {
            var u = (gu * svv - gv * suv) / det;
            var v = (gv * suu - gu * suv) / det;
            if (u >= 0 && u <= 1 && v >= 0 && v <= 1) Consider(u, v);
        }
        if (!double.IsFinite(bestCost))
        {
            // The nearest point lies on an edge of the square.
            foreach (var u0 in new[] { 0.0, 1.0 })
            {
                Consider(u0, svv > 1e-12 ? Clamp((gv - suv * u0) / svv) : 0.5);
            }
            foreach (var v0 in new[] { 0.0, 1.0 })
            {
                Consider(suu > 1e-12 ? Clamp((gu - suv * v0) / suu) : 0.5, v0);
            }
        }
        return (Math.Sqrt(Numbers.Max(bestCost, 0)), bestU, bestV);
    }

    /// <summary>Distance from <paramref name="features"/> to every screen, in the order of <see cref="ScreenIDs"/>.</summary>
    public IReadOnlyList<(string ScreenID, double Distance)> Distances(IReadOnlyList<double> features) =>
        Regions.Select(r => (r.ScreenID, Distance(features, r).Distance)).ToArray();

    public Classification? Classify(IReadOnlyList<double> features)
    {
        var ranked = Regions.Select(r => (Region: r, Distance: Distance(features, r).Distance)).ToList();
        // Nearest first. Screens at exactly the same distance keep their order,
        // as they do in the Mac engine.
        for (var i = 1; i < ranked.Count; i++)
        {
            var item = ranked[i];
            var j = i - 1;
            while (j >= 0 && item.Distance < ranked[j].Distance)
            {
                ranked[j + 1] = ranked[j];
                j--;
            }
            ranked[j + 1] = item;
        }
        if (ranked.Count == 0 || !double.IsFinite(ranked[0].Distance)) return null;
        var first = ranked[0];
        var d1 = first.Distance;
        var d2 = ranked.Count > 1 ? ranked[1].Distance : double.PositiveInfinity;
        var size = SpanOf(first.Region);
        var onScreen = d1 <= OnScreenLimit(first.Region);
        var away = d1 > Numbers.Max(AwayFraction * size, AwayMinimum);
        return new Classification(
            first.Region.ScreenID, d1, ranked.Count > 1 ? ranked[1].Region.ScreenID : null, d2,
            d2 - d1, onScreen, away);
    }

    // Training

    /// <summary>
    /// Fits a model to a finished calibration and grades it.
    ///
    /// Each candidate feature set is graded on dots it has not seen: one dot at
    /// a time is left out, the model is fitted to the others, and the camera
    /// frames recorded for the left-out dot are classified. A feature that does
    /// not change smoothly across a screen (a noisy pupil estimate, a pose that
    /// comes in coarse steps) predicts the left-out dots badly and loses. The
    /// winner is refitted on every dot. The grade is the winner's score, so it
    /// reflects places on the screens the model was not shown.
    /// </summary>
    public static TrainingResult Train(CalibrationRecorder recorder)
    {
        var points = recorder.Points;
        if (points.Select(p => p.ScreenID).Distinct().Count() < 2)
        {
            return TrainingResult.Failure(CalibrationError.NeedsTwoScreens);
        }
        for (var index = 0; index < points.Count; index++)
        {
            if (!recorder.HasEnoughForPoint(index))
            {
                return TrainingResult.Failure(CalibrationError.NotEnoughSamples(index));
            }
        }
        var all = new List<TargetStats>();
        for (var i = 0; i < points.Count; i++)
        {
            var stats = TargetStats.Summarise(points[i], recorder.Samples[i]);
            if (stats is not null) all.Add(stats);
        }
        if (all.Count != points.Count) return TrainingResult.Failure(CalibrationError.ScreensLookTheSame);

        var canLeaveOneOut = points.GroupBy(p => p.ScreenID).All(group => group.Count() >= 4);

        Score? Evaluate(FeatureSet set)
        {
            if (Fit(all, set) is null) return null;
            var right = new Dictionary<string, int>();
            var total = new Dictionary<string, int>();
            var separationSum = 0.0;
            var count = 0;
            for (var i = 0; i < points.Count; i++)
            {
                var point = points[i];
                GazeModel? model;
                if (canLeaveOneOut)
                {
                    var others = all.ToList();
                    others.RemoveAt(i);
                    model = Fit(others, set);
                }
                else
                {
                    // One dot per screen: nothing can be held back, so this
                    // only measures how far apart the screens are.
                    model = Fit(all, set);
                }
                if (model is null) return null;
                foreach (var frame in recorder.Samples[i])
                {
                    var ranked = model.Distances(frame);
                    var own = double.PositiveInfinity;
                    foreach (var entry in ranked)
                    {
                        if (entry.ScreenID == point.ScreenID)
                        {
                            own = entry.Distance;
                            break;
                        }
                    }
                    var other = Numbers.Smallest(
                        ranked.Where(entry => entry.ScreenID != point.ScreenID).Select(entry => entry.Distance))
                        ?? double.PositiveInfinity;
                    total[point.ScreenID] = total.GetValueOrDefault(point.ScreenID) + 1;
                    if (own < other) right[point.ScreenID] = right.GetValueOrDefault(point.ScreenID) + 1;
                    if (double.IsFinite(own) && double.IsFinite(other)) separationSum += other - own;
                    count += 1;
                }
            }
            if (count == 0) return null;
            var accuracy = (double)right.Values.Sum() / count;
            var perScreen = new Dictionary<string, double>();
            foreach (var (id, t) in total) perScreen[id] = (double)right.GetValueOrDefault(id) / t;
            return new Score(set, accuracy, perScreen, separationSum / count);
        }

        // Candidates are tried in order of preference. A later one replaces
        // the current choice only if it is clearly more accurate, or about as
        // accurate while keeping the screens clearly further apart.
        Score? best = null;
        foreach (var set in FeatureSet.Candidates)
        {
            var score = Evaluate(set);
            if (score is null) continue;
            if (best is null)
            {
                best = score;
                continue;
            }
            var moreAccurate = score.Accuracy > best.Accuracy + 0.005;
            var asAccurate = score.Accuracy >= best.Accuracy - 0.005;
            var furtherApart = score.Separation > 1.10 * best.Separation;
            if (moreAccurate || (asAccurate && furtherApart)) best = score;
        }
        var chosen = best is null ? null : Fit(all, best.Set);
        if (best is null || chosen is null) return TrainingResult.Failure(CalibrationError.ScreensLookTheSame);

        // The middle of each screen must sit clearly outside every other
        // screen, or every frame is a coin toss.
        foreach (var region in chosen.Regions)
        {
            IReadOnlyList<double> centre;
            if (region.IsPatch)
            {
                var middle = new double[GazeFeatures.Count];
                for (var i = 0; i < middle.Length; i++)
                {
                    middle[i] = region.Origin[i] + 0.5 * region.AlongU[i] + 0.5 * region.AlongV[i];
                }
                centre = middle;
            }
            else
            {
                if (region.Dots.Count == 0) return TrainingResult.Failure(CalibrationError.ScreensLookTheSame);
                centre = region.Dots[0];
            }
            foreach (var other in chosen.Regions)
            {
                if (other.ScreenID == region.ScreenID) continue;
                if (chosen.Distance(centre, other).Distance < 3.0)
                {
                    return TrainingResult.Failure(CalibrationError.ScreensLookTheSame);
                }
            }
        }
        var quality = new CalibrationQuality(best.Accuracy, best.PerScreen, best.Set.Name);
        return TrainingResult.Success(chosen, quality);
    }

    /// <summary>How one candidate feature set did on the held-back frames.</summary>
    /// <param name="Separation">
    /// Mean of (distance to the nearest other screen - distance to the right screen)
    /// over the held-back frames, in noise units.
    /// </param>
    private sealed record Score(
        FeatureSet Set, double Accuracy, Dictionary<string, double> PerScreen, double Separation);

    // Learned dots

    /// <summary>
    /// The feature set the calibration chose, without the features it then
    /// left out for carrying no signal or coming in coarse steps. Fitting with
    /// this set after a dot was added uses exactly the features in use before:
    /// "comes in steps" is judged by the share of dots that never wobbled, and
    /// learned dots would water that share down until a measurement the
    /// calibration rejected crept back in.
    /// </summary>
    internal FeatureSet FittedFeatureSet
    {
        get
        {
            var chosen = FeatureSet.Candidates.FirstOrDefault(set => set.Name == FeatureSetName)?.Features
                ?? GazeFeatures.AllCases;
            return new FeatureSet(FeatureSetName, chosen.Where(f => ActiveFeatures.Contains((int)f)));
        }
    }

    /// <summary>
    /// This model with one learned dot added for <paramref name="screenID"/>:
    /// <paramref name="mean"/> is what the camera measured while the user worked
    /// at position (u, v) of that screen. Returns null when the dots can no
    /// longer be fitted; the caller then keeps the model it has.
    /// </summary>
    public GazeModel? AddingLearnedDot(IReadOnlyList<double> mean, string screenID, double u, double v)
    {
        var all = Targets.ToList();
        // The dot is given the ordinary amount of wobble, and a count of one
        // keeps it out of the noise estimate, which stays what the
        // calibration measured.
        all.Add(new TargetStats(
            screenID, u, v, mean, Scale.Select(s => s * s).ToArray(), count: 1, learned: true));
        var learnedHere = new List<int>();
        for (var i = 0; i < all.Count; i++)
        {
            if (all[i].Learned && all[i].ScreenID == screenID) learnedHere.Add(i);
        }
        var surplus = learnedHere.Count - LearnedDotsPerScreen;
        // Dots are kept in the order they were learned, so the first are the oldest.
        for (var k = surplus - 1; k >= 0; k--) all.RemoveAt(learnedHere[k]);
        return Fit(all, FittedFeatureSet);
    }

    public bool Equals(GazeModel? other) =>
        other is not null && Numbers.SameValues(Targets, other.Targets) && Numbers.SameValues(Regions, other.Regions)
        && Numbers.SameValues(ActiveFeatures, other.ActiveFeatures) && Numbers.SameValues(Scale, other.Scale)
        && FeatureSetName == other.FeatureSetName && TypicalSpan == other.TypicalSpan;

    public override bool Equals(object? obj) => Equals(obj as GazeModel);
    public override int GetHashCode() =>
        HashCode.Combine(Targets.Count, Regions.Count, Numbers.Hash(Scale), FeatureSetName, TypicalSpan);
}
