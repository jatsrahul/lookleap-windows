namespace LookLeap.Core;

/// <summary>
/// The One Euro filter (Casiez, Roussel and Vogel, CHI 2012): a low-pass filter
/// whose cutoff rises with the speed of the signal, so that a resting head is
/// smoothed heavily while a deliberate turn passes through with little lag.
/// </summary>
public sealed class OneEuroFilter
{
    private double? lastTime;
    private double lastValue;
    private double lastDerivative;

    public OneEuroFilter(double minCutoff = 1.7, double beta = 4.0, double derivativeCutoff = 1.0)
    {
        MinCutoff = minCutoff;
        Beta = beta;
        DerivativeCutoff = derivativeCutoff;
    }

    public double MinCutoff { get; set; }
    public double Beta { get; set; }
    public double DerivativeCutoff { get; set; }

    private static double Alpha(double cutoff, double dt)
    {
        var tau = 1.0 / (2.0 * Math.PI * cutoff);
        return 1.0 / (1.0 + tau / dt);
    }

    public void Reset()
    {
        lastTime = null;
        lastValue = 0;
        lastDerivative = 0;
    }

    public double Filter(double value, double time)
    {
        if (lastTime is not double previous || !(time > previous))
        {
            lastTime = time;
            lastValue = value;
            lastDerivative = 0;
            return value;
        }
        var dt = time - previous;
        // After a long gap the old state says nothing about the present.
        if (dt > 1.0)
        {
            lastTime = time;
            lastValue = value;
            lastDerivative = 0;
            return value;
        }
        var rawDerivative = (value - lastValue) / dt;
        var aD = Alpha(DerivativeCutoff, dt);
        var derivative = aD * rawDerivative + (1 - aD) * lastDerivative;
        var cutoff = MinCutoff + Beta * Math.Abs(derivative);
        var a = Alpha(cutoff, dt);
        var filtered = a * value + (1 - a) * lastValue;
        lastTime = time;
        lastValue = filtered;
        lastDerivative = derivative;
        return filtered;
    }
}

/// <summary>One <see cref="OneEuroFilter"/> per feature.</summary>
public sealed class FeatureSmoother
{
    private readonly OneEuroFilter[] filters;

    public FeatureSmoother(double minCutoff = 1.7, double beta = 4.0)
    {
        filters = new OneEuroFilter[GazeFeatures.Count];
        for (var i = 0; i < filters.Length; i++) filters[i] = new OneEuroFilter(minCutoff, beta);
    }

    public void Reset()
    {
        foreach (var filter in filters) filter.Reset();
    }

    public double[] Smooth(IReadOnlyList<double> features, double time)
    {
        var result = features.ToArray();
        for (var i = 0; i < Math.Min(features.Count, filters.Length); i++)
        {
            result[i] = filters[i].Filter(features[i], time);
        }
        return result;
    }
}
