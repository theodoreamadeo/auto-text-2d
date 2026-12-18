namespace Shared.Geometry;

/// <summary>
/// The AutoCAD-free bookkeeping behind trim_entity: tidying the cut parameters where boundary curves cross the entity,
/// and deciding which piece holds the pick point. Parameters are AutoCAD curve parameters (distance along a line,
/// angle for an arc, vertex index for a polyline); this class only needs them to increase along the curve.
/// </summary>
public static class TrimMath
{
    private const double TwoPi = 2 * Math.PI;

    /// <summary>
    /// How close two parameters must be to count as the same point. Relative to the curve's parameter range, but never
    /// finer than 1e-8: AutoCAD's own intersection accuracy is far better than that.
    /// </summary>
    public static double ParamTolerance(double startParam, double endParam) =>
        1e-8 * Math.Max(1.0, Math.Abs(endParam - startParam));

    /// <summary>
    /// An arc that crosses 0 degrees can report a point past the crossing with a parameter BELOW its start parameter
    /// (the angle wrapped around). Adding a full turn puts it back on the arc's own scale.
    /// </summary>
    public static double Unwrap(double param, double startParam, double tolerance) =>
        param < startParam - tolerance ? param + TwoPi : param;

    /// <summary>
    /// Cleans raw cut parameters: keeps only finite ones strictly inside the curve (a cut at an end splits nothing),
    /// sorts them, and merges ones closer than <paramref name="tolerance"/> (a polyline vertex hit can be reported twice).
    /// </summary>
    public static List<double> CleanCuts(IEnumerable<double> raw, double startParam, double endParam, double tolerance)
    {
        var inside = raw
            .Where(c => double.IsFinite(c) && c > startParam + tolerance && c < endParam - tolerance)
            .OrderBy(c => c)
            .ToList();

        var result = new List<double>(inside.Count);
        foreach (var cut in inside)
        {
            if (result.Count == 0 || cut - result[^1] > tolerance)
            {
                result.Add(cut);
            }
        }

        return result;
    }

    /// <summary>
    /// Index (0 to cuts.Count) of the piece that holds <paramref name="pickParam"/>: the number of cuts below it.
    /// A pick exactly on a cut belongs to neither neighbour, so it is rejected as ambiguous.
    /// </summary>
    public static int PieceIndex(IReadOnlyList<double> cuts, double pickParam, double tolerance)
    {
        var below = 0;
        foreach (var cut in cuts)
        {
            if (Math.Abs(cut - pickParam) <= tolerance)
            {
                throw new ArgumentException(
                    "pickPoint lies exactly on a point where the entity is cut, so it is unclear which piece to remove. " +
                    "Pick a point clearly inside the piece you want to remove.");
            }

            if (cut < pickParam)
            {
                below++;
            }
        }

        return below;
    }
}
