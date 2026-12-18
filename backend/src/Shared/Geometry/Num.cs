namespace Shared.Geometry;

/// <summary>
/// Number hygiene for everything Claude reads back. Results stay in the chat history for the whole session,
/// so long floats cost tokens, and System.Text.Json THROWS when asked to write NaN or +/-Infinity
/// (xlines, rays and some splines produce non-finite lengths, areas and extents).
/// </summary>
public static class Num
{
    public const int Decimals = 4;

    /// <summary>Rounds to <see cref="Decimals"/> places. Returns null for NaN/Infinity so serialization can never throw.</summary>
    public static double? R(double value) => double.IsFinite(value) ? Clean(Math.Round(value, Decimals)) : null;

    /// <summary>Rounds every element. Returns null if the list is null or ANY element is non-finite.</summary>
    public static double[]? R(IReadOnlyList<double>? values)
    {
        if (values is null)
        {
            return null;
        }

        var result = new double[values.Count];
        for (var i = 0; i < values.Count; i++)
        {
            if (!double.IsFinite(values[i]))
            {
                return null;
            }

            result[i] = Clean(Math.Round(values[i], Decimals));
        }

        return result;
    }

    /// <summary>
    /// Rounds a value that is known to be finite (echoes of validated input). A non-finite value is returned
    /// unchanged; callers must not use this for values AutoCAD computed.
    /// </summary>
    public static double Round(double value) => double.IsFinite(value) ? Clean(Math.Round(value, Decimals)) : value;

    /// <summary>Rounds each element of an array of known-finite values.</summary>
    public static double[] Round(double[] values) => values.Select(Round).ToArray();

    /// <summary>Turns -0 into 0 so rounding tiny negatives does not print "-0".</summary>
    private static double Clean(double value) => value == 0 ? 0 : value;
}
