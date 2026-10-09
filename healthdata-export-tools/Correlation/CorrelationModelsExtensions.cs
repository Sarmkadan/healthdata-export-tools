#nullable enable

// Author: Vladyslav Zaiets

/// <summary>
/// Helper methods for the correlation model types declared in <c>CorrelationModels.cs</c>.
/// </summary>
public static class CorrelationModelsExtensions
{
    /// <summary>
    /// Maps a correlation coefficient to a <see cref="CorrelationStrength"/> band using absolute value
    /// thresholds 0.10, 0.30, 0.50 and 0.70.
    /// </summary>
    /// <param name="coefficient">Pearson-style coefficient in the range [-1, 1].</param>
    /// <returns>The strength band for <paramref name="coefficient"/>.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when the value is NaN or outside [-1, 1].</exception>
    public static CorrelationStrength GetStrength(this double coefficient)
    {
        if (double.IsNaN(coefficient) || coefficient < -1.0 || coefficient > 1.0)
        {
            throw new ArgumentOutOfRangeException(nameof(coefficient), coefficient, "Coefficient must be within [-1, 1].");
        }

        double magnitude = Math.Abs(coefficient);

        if (magnitude < 0.10)
        {
            return CorrelationStrength.Negligible;
        }

        if (magnitude < 0.30)
        {
            return CorrelationStrength.Weak;
        }

        if (magnitude < 0.50)
        {
            return CorrelationStrength.Moderate;
        }

        if (magnitude < 0.70)
        {
            return CorrelationStrength.Strong;
        }

        return CorrelationStrength.VeryStrong;
    }

    /// <summary>
    /// Returns the direction of a coefficient. Values whose absolute value is below
    /// <paramref name="noiseThreshold"/> are reported as <see cref="CorrelationDirection.None"/>.
    /// </summary>
    /// <param name="coefficient">Correlation coefficient in the range [-1, 1].</param>
    /// <param name="noiseThreshold">Absolute value below which the relationship is treated as absent. Must be in [0, 1).</param>
    /// <returns>The direction of the relationship.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when the coefficient or threshold is out of range.</exception>
    public static CorrelationDirection GetDirection(this double coefficient, double noiseThreshold = 0.10)
    {
        if (double.IsNaN(noiseThreshold) || noiseThreshold < 0.0 || noiseThreshold >= 1.0)
        {
            throw new ArgumentOutOfRangeException(nameof(noiseThreshold), noiseThreshold, "Threshold must be within [0, 1).");
        }

        // Validates the coefficient range as well.
        _ = coefficient.GetStrength();

        if (Math.Abs(coefficient) < noiseThreshold)
        {
            return CorrelationDirection.None;
        }

        return coefficient > 0 ? CorrelationDirection.Positive : CorrelationDirection.Negative;
    }

    /// <summary>
    /// Returns the strength band of a lagged correlation result based on its absolute coefficient.
    /// </summary>
    /// <param name="result">The lagged correlation result.</param>
    /// <returns>The strength band of <see cref="LaggedCorrelationResult.Coefficient"/>.</returns>
    public static CorrelationStrength GetStrength(this LaggedCorrelationResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return result.Coefficient.GetStrength();
    }

    /// <summary>
    /// Returns a pair with metric names ordered ordinally, so that (A, B) and (B, A) compare equal
    /// as dictionary or set keys.
    /// </summary>
    /// <param name="pair">The pair to normalize.</param>
    /// <returns>A pair where <see cref="CorrelationPair.MetricA"/> sorts before or equal to <see cref="CorrelationPair.MetricB"/>.</returns>
    public static CorrelationPair Normalized(this CorrelationPair pair)
    {
        return string.CompareOrdinal(pair.MetricA, pair.MetricB) <= 0
            ? pair
            : new CorrelationPair(pair.MetricB, pair.MetricA);
    }

    /// <summary>
    /// Aligns two series by date and returns the values for dates present in both.
    /// Duplicate dates within a series keep the last value. Output is in ascending date order.
    /// </summary>
    /// <param name="first">First series.</param>
    /// <param name="second">Second series.</param>
    /// <returns>Parallel arrays of values for the shared dates.</returns>
    public static (double[] First, double[] Second) AlignWith(this MetricTimeSeries first, MetricTimeSeries second)
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(second);

        var secondByDate = new Dictionary<DateOnly, double>();
        foreach (var (date, value) in second.DataPoints)
        {
            secondByDate[date] = value;
        }

        var firstByDate = new Dictionary<DateOnly, double>();
        foreach (var (date, value) in first.DataPoints)
        {
            firstByDate[date] = value;
        }

        var sharedDates = firstByDate.Keys
            .Where(secondByDate.ContainsKey)
            .OrderBy(d => d)
            .ToArray();

        var firstValues = new double[sharedDates.Length];
        var secondValues = new double[sharedDates.Length];

        for (int i = 0; i < sharedDates.Length; i++)
        {
            firstValues[i] = firstByDate[sharedDates[i]];
            secondValues[i] = secondByDate[sharedDates[i]];
        }

        return (firstValues, secondValues);
    }
}
