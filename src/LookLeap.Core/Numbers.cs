namespace LookLeap.Core;

/// <summary>
/// Small numeric helpers shared by the engine.
///
/// The Mac engine is written in Swift and the two engines must give the same
/// answers down to the last bit. .NET's Math.Min, Math.Max and Math.Round do
/// not treat "not a number", negative zero and halves the way Swift's min, max
/// and rounded() do, so the engine uses these copies of the Swift rules.
/// </summary>
internal static class Numbers
{
    /// <summary>Swift's min: the second value only when it is strictly smaller.</summary>
    public static double Min(double x, double y) => y < x ? y : x;

    /// <summary>Swift's max: the second value when it is at least as large.</summary>
    public static double Max(double x, double y) => y >= x ? y : x;

    public static double Max(double x, double y, double z) => Max(Max(x, y), z);

    /// <summary>Swift's rounded(): to the nearest whole number, halves away from zero.</summary>
    public static double Round(double x) => Math.Round(x, MidpointRounding.AwayFromZero);

    /// <summary>The smallest value, or null for an empty list. The first one wins a tie.</summary>
    public static double? Smallest(IEnumerable<double> values)
    {
        double? result = null;
        foreach (var value in values)
        {
            if (result is not double current || value < current) result = value;
        }
        return result;
    }

    /// <summary>The largest value, or null for an empty list. The last one wins a tie.</summary>
    public static double? Largest(IEnumerable<double> values)
    {
        double? result = null;
        foreach (var value in values)
        {
            if (result is not double current || current < value) result = value;
        }
        return result;
    }

    public static double Median(IReadOnlyList<double> values)
    {
        if (values.Count == 0) return 0;
        var sorted = values.ToArray();
        Array.Sort(sorted);
        var mid = sorted.Length / 2;
        return sorted.Length % 2 == 0 ? (sorted[mid - 1] + sorted[mid]) / 2 : sorted[mid];
    }

    /// <summary>
    /// Solves a 3x3 linear system by Gaussian elimination with partial pivoting.
    /// Returns null when the system is singular (for example, dots on one line).
    /// </summary>
    public static double[]? Solve3(double[][] matrix, double[] rhs)
    {
        var a = matrix.Select(row => row.ToArray()).ToArray();
        var b = rhs.ToArray();
        for (var column = 0; column < 3; column++)
        {
            var pivot = column;
            for (var row = column + 1; row < 3; row++)
            {
                if (Math.Abs(a[row][column]) > Math.Abs(a[pivot][column])) pivot = row;
            }
            if (!(Math.Abs(a[pivot][column]) > 1e-9)) return null;
            (a[column], a[pivot]) = (a[pivot], a[column]);
            (b[column], b[pivot]) = (b[pivot], b[column]);
            for (var row = column + 1; row < 3; row++)
            {
                var factor = a[row][column] / a[column][column];
                for (var k = column; k < 3; k++) a[row][k] -= factor * a[column][k];
                b[row] -= factor * b[column];
            }
        }
        var x = new double[3];
        for (var row = 2; row >= 0; row--)
        {
            var sum = b[row];
            for (var k = row + 1; k < 3; k++) sum -= a[row][k] * x[k];
            x[row] = sum / a[row][row];
        }
        return x;
    }

    /// <summary>True when both lists hold the same values in the same order.</summary>
    public static bool SameValues<T>(IReadOnlyList<T> a, IReadOnlyList<T> b) => a.SequenceEqual(b);

    /// <summary>A hash that depends on every value of the list, in order.</summary>
    public static int Hash<T>(IReadOnlyList<T> values)
    {
        var hash = new HashCode();
        foreach (var value in values) hash.Add(value);
        return hash.ToHashCode();
    }
}
