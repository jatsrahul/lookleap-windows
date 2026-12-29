namespace LookLeap.Core;

/// <summary>
/// Says where on a display a look falls. It is built from the same dots as
/// the calibration's <see cref="GazeModel"/>, but answers a different question,
/// and so weighs the measurements differently.
///
/// Every measurement counts for as much as it has earned: how much it wobbled
/// while the user held still, and how far the dots strayed from the flat
/// patches fitted to them. And whether the eyes take part is decided for each
/// display by trying it: each dot in turn is left out and placed with the help
/// of the others, once by the head alone and once by head and eyes. With some
/// cameras and some people the eyes make this clearly better, with others
/// (glasses, a camera far off, a coarse picture) clearly worse, so the head
/// alone is used unless the eyes prove themselves.
/// </summary>
internal sealed class PlaceModel
{
    /// <summary>The measurements of the head, and those of head and eyes.</summary>
    public static readonly IReadOnlyList<int> Head =
        [(int)GazeFeature.Yaw, (int)GazeFeature.Pitch, (int)GazeFeature.NoseX, (int)GazeFeature.NoseY];
    public static readonly IReadOnlyList<int> HeadAndEyes = GazeFeatures.AllCases.Select(f => (int)f).ToArray();
    /// <summary>The eyes take part only when they bring the error below this share of the head's alone.</summary>
    public const double EyesMustReach = 0.9;
    /// <summary>Fewer dots than this cannot show whether the eyes help.</summary>
    public const int DotsToTryTheEyes = 9;

    /// <summary>One single-display model for each display of the calibration.</summary>
    private readonly Dictionary<string, GazeModel> models = new();

    public PlaceModel(GazeModel model)
    {
        const int count = GazeFeatures.Count;
        // How far the dots stray from the patches, over all displays together:
        // the few dots of one display alone would say too little about it.
        var strayed = new double[count];
        var free = 0;
        var dotsOf = new Dictionary<string, TargetStats[]>();
        foreach (var region in model.Regions)
        {
            if (!region.IsPatch) continue;
            var dots = model.Targets.Where(t => t.ScreenID == region.ScreenID && !t.Learned).ToArray();
            if (dots.Length <= 3) continue;
            dotsOf[region.ScreenID] = dots;
            free += dots.Length - 3;
            foreach (var dot in dots)
            {
                for (var i = 0; i < count; i++)
                {
                    var expected = region.Origin[i] + dot.U * region.AlongU[i] + dot.V * region.AlongV[i];
                    strayed[i] += (dot.Mean[i] - expected) * (dot.Mean[i] - expected);
                }
            }
        }
        if (free <= 0) return;
        var scale = model.Scale.ToArray();
        var usable = new bool[count];
        for (var i = 0; i < count; i++)
        {
            scale[i] = Math.Sqrt(model.Scale[i] * model.Scale[i] + strayed[i] / free);
            // Coming in coarse steps (see GazeModel.Fit): of no use here either.
            var frozen = model.Targets.Count(t => t.Count > 1 && t.Variance[i] < 1e-12);
            usable[i] = frozen * 2 <= model.Targets.Count;
        }

        foreach (var region in model.Regions)
        {
            if (!dotsOf.TryGetValue(region.ScreenID, out var dots)) continue;
            GazeModel Own(IEnumerable<int> wanted) => new(
                model.Targets, [region], wanted.Where(i => usable[i]).ToArray(), scale,
                model.FeatureSetName, model.TypicalSpan);
            var own = Own(Head);
            if (own.ActiveFeatures.Count == 0) own = Own(model.ActiveFeatures);
            if (dots.Length >= DotsToTryTheEyes)
            {
                var both = Own(HeadAndEyes);
                if (Error(own, dots) is { } alone && Error(both, dots) is { } together
                    && together < EyesMustReach * alone)
                {
                    own = both;
                }
            }
            if (own.ActiveFeatures.Count > 0) models[region.ScreenID] = own;
        }
    }

    /// <summary>The model for one display and its patch, or null when the display has none.</summary>
    public (GazeModel Model, ScreenRegion Region)? Model(string screenID) =>
        models.TryGetValue(screenID, out var model) && model.Regions.Count > 0 ? (model, model.Regions[0]) : null;

    /// <summary>True when the eyes take part on this display.</summary>
    public bool UsesEyes(string screenID) =>
        models.TryGetValue(screenID, out var model) && model.ActiveFeatures.Contains((int)GazeFeature.EyeX);

    /// <summary>
    /// How far off dots are placed that the patch was not shown, as a share
    /// of the display (root mean square, across and down together).
    /// </summary>
    public static double? Error(GazeModel model, IReadOnlyList<TargetStats> dots)
    {
        if (dots.Count <= 3) return null;
        var sum = 0.0;
        for (var i = 0; i < dots.Count; i++)
        {
            var dot = dots[i];
            var others = dots.ToList();
            others.RemoveAt(i);
            var region = GazeModel.RegionFor(dot.ScreenID, others);
            if (!region.IsPatch) return null;
            var found = model.Distance(dot.Mean, region);
            sum += (found.U - dot.U) * (found.U - dot.U) + (found.V - dot.V) * (found.V - dot.V);
        }
        return Math.Sqrt(sum / dots.Count);
    }
}
