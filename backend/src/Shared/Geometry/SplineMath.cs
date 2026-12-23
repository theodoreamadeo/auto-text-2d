namespace Shared.Geometry;

/// <summary>Pure checks for create_spline's fit points.</summary>
public static class SplineMath
{
    /// <summary>Fewer than this and the curve is a straight line (use create_line) or does not exist.</summary>
    public const int MinPoints = 3;

    /// <summary>A guard against a runaway request, not a limit AutoCAD has.</summary>
    public const int MaxPoints = 500;

    private const double Tiny = 1e-9;

    /// <summary>
    /// Refuses fit points that cannot make a sensible spline: too few or too many, non-finite, two neighbours at the same place (a zero-length span
    /// distorts the curve), or, for a closed spline, the first point repeated at the end (closing joins them already).
    /// </summary>
    /// <exception cref="ArgumentException">With a message that names the problem and, where there is one, the point.</exception>
    public static void Validate(IReadOnlyList<(double X, double Y)> points, bool closed)
    {
        if (points.Count < MinPoints)
        {
            throw new ArgumentException(
                $"'points' needs at least {MinPoints} points (got {points.Count}); a curve through fewer is a straight line, so use create_line.");
        }

        if (points.Count > MaxPoints)
        {
            throw new ArgumentException($"'points' has {points.Count} points; at most {MaxPoints}.");
        }

        for (var i = 0; i < points.Count; i++)
        {
            if (!double.IsFinite(points[i].X) || !double.IsFinite(points[i].Y))
            {
                throw new ArgumentException($"point {i} must be finite numbers.");
            }
        }

        for (var i = 1; i < points.Count; i++)
        {
            if (Distance(points[i - 1], points[i]) < Tiny)
            {
                throw new ArgumentException($"points {i - 1} and {i} are the same point; remove one.");
            }
        }

        // AutoCAD reports a curve whose end meets its start as closed, so a repeated first point cannot make an open spline; it would come back
        // closed. Either way the repeated point is wrong: a closed curve joins the last point to the first itself.
        if (Distance(points[0], points[^1]) < Tiny)
        {
            throw new ArgumentException(
                closed
                    ? "the last point repeats the first. A closed spline joins them itself, so leave the repeated point out."
                    : "the last point repeats the first, which would make the curve a closed loop. For a closed loop set 'closed' to true and leave the repeated point out; for an open curve end somewhere else.");
        }
    }

    /// <summary>
    /// The length of the straight path through the points in order (plus the closing span when closed). A curve through the same points is never
    /// shorter, and a curve much longer than this has looped or overshot.
    /// </summary>
    public static double ChordLength(IReadOnlyList<(double X, double Y)> points, bool closed)
    {
        var total = 0.0;
        for (var i = 1; i < points.Count; i++)
        {
            total += Distance(points[i - 1], points[i]);
        }

        if (closed && points.Count > 1)
        {
            total += Distance(points[^1], points[0]);
        }

        return total;
    }

    private static double Distance((double X, double Y) a, (double X, double Y) b)
    {
        var dx = b.X - a.X;
        var dy = b.Y - a.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }
}
