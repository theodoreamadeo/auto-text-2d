namespace Shared.Geometry;

/// <summary>An end of a piece must lie at this distance along the ORIGINAL entity (measured from its start), at least this many times.</summary>
/// <param name="Distance">Distance along the original entity.</param>
/// <param name="MinEndpoints">How many piece ends must sit there: 1 for a gap's edge, 2 for a one-point split (two pieces meet).</param>
public sealed record BreakLanding(double Distance, int MinEndpoints);

/// <summary>Which end of an open entity a break point is at.</summary>
public enum BreakEnd
{
    None,
    Start,
    End,
}

/// <summary>What a BREAK must leave behind, as distances along the original entity: where pieces must end, and which stretches must be gone or still there.</summary>
/// <param name="RemovedSamples">One distance in the MIDDLE of the stretch that must be gone (none for a one-point split).</param>
/// <param name="KeptSamples">One distance in the middle of each stretch that must remain.</param>
/// <param name="Landings">Where a piece must end.</param>
public sealed record BreakPlan(
    IReadOnlyList<double> RemovedSamples,
    IReadOnlyList<double> KeptSamples,
    IReadOnlyList<BreakLanding> Landings);

/// <summary>
/// Pure rules for AutoCAD's BREAK. Given the entity's length and where the break points lie along it, says what the result must look
/// like, so the plugin can check AutoCAD's work instead of hoping: the points must be where pieces END, the stretch between them must
/// be gone, and everything else must still be there. All distances are measured from the entity's start. Throws
/// <see cref="ArgumentException"/> with a reason a person can act on for a request that makes no sense.
/// </summary>
public static class BreakPlanner
{
    /// <summary>
    /// How close to an end of an OPEN entity a break point counts as being AT that end. Coordinates the model reads back from
    /// get_entities are rounded to 4 decimals, so a point meant for an end can be a hair off it; sent as it is, AutoCAD would leave a
    /// useless sliver of that length behind. About 1.5e-4 or a millionth of the length, whichever is larger, but never more than 1% of it.
    /// </summary>
    public static double EndTolerance(double length) => Math.Min(Math.Max(1e-6 * Math.Max(1.0, length), 1.5e-4), 0.01 * length);

    /// <summary>Which end of an open entity of <paramref name="length"/> a point at <paramref name="distance"/> is at, if any.</summary>
    public static BreakEnd EndOf(double distance, double length)
    {
        var tolerance = EndTolerance(length);
        return distance <= tolerance ? BreakEnd.Start : distance >= length - tolerance ? BreakEnd.End : BreakEnd.None;
    }

    /// <summary>
    /// Plans a break of an OPEN entity (line, arc, open polyline) or a CLOSED one (circle, closed polyline).
    /// For an open entity the order of the two points does not matter. For a closed one the part removed runs FORWARD from the first
    /// point to the second (the entity's own direction: counter-clockwise for a circle).
    /// </summary>
    /// <param name="length">Total length of the entity.</param>
    /// <param name="closed">True for a circle or a closed polyline.</param>
    /// <param name="first">Distance of the first break point from the start.</param>
    /// <param name="second">Distance of the second break point; null = split at the first point alone, with no gap.</param>
    /// <param name="tolerance">Distances within this of an end are AT the end.</param>
    /// <param name="coincidence">Two points closer than this are the same point.</param>
    public static BreakPlan Plan(double length, bool closed, double first, double? second, double tolerance, double coincidence)
    {
        if (!double.IsFinite(length) || !(length > 0))
        {
            throw new ArgumentException("the entity has no length, so there is nothing to break.");
        }

        if (!double.IsFinite(first) || (second is { } s && !double.IsFinite(s)))
        {
            throw new ArgumentException("a break point is not a finite distance along the entity.");
        }

        return closed ? PlanClosed(length, first, second, coincidence) : PlanOpen(length, first, second, tolerance, coincidence);
    }

    private static BreakPlan PlanOpen(double length, double first, double? second, double tolerance, double coincidence)
    {
        first = Math.Clamp(first, 0, length);

        if (second is not { } secondRaw)
        {
            // Split at one point: it must be strictly inside, or there is nothing to split.
            if (first <= tolerance || first >= length - tolerance)
            {
                throw new ArgumentException(
                    "the point is at an end of the entity, so splitting there would change nothing. Give a point inside it, or two points to cut a piece out.");
            }

            return new BreakPlan([], [first / 2, (first + length) / 2], [new BreakLanding(first, 2)]);
        }

        var a = Math.Min(first, Math.Clamp(secondRaw, 0, length));
        var b = Math.Max(first, Math.Clamp(secondRaw, 0, length));

        if (b - a <= coincidence)
        {
            throw new ArgumentException(
                "the two points are the same place on the entity. To split it at one point, leave 'secondPoint' out; otherwise give two different points.");
        }

        var cutsStart = a <= tolerance;
        var cutsEnd = b >= length - tolerance;

        if (cutsStart && cutsEnd)
        {
            throw new ArgumentException(
                "the two points are at the two ends of the entity, so breaking would remove all of it. Use erase_entities to delete it instead.");
        }

        var kept = new List<double>();
        var landings = new List<BreakLanding>();

        if (!cutsStart)
        {
            kept.Add(a / 2);
            landings.Add(new BreakLanding(a, 1));
        }

        if (!cutsEnd)
        {
            kept.Add((b + length) / 2);
            landings.Add(new BreakLanding(b, 1));
        }

        return new BreakPlan([(a + b) / 2], kept, landings);
    }

    private static BreakPlan PlanClosed(double length, double first, double? second, double coincidence)
    {
        if (second is not { } secondRaw)
        {
            throw new ArgumentException(
                "a closed shape (a circle, or a closed polyline such as a rectangle) needs TWO points: the part between them is removed. " +
                "Splitting a closed shape at one point is not supported.");
        }

        var start = Wrap(first, length);
        var gap = Wrap(secondRaw - first, length);   // how far forward from the first point to the second

        if (gap <= coincidence || length - gap <= coincidence)
        {
            throw new ArgumentException("the two points are the same place on the shape, so there is nothing to remove. Give two different points.");
        }

        // The removed part runs forward from the first point to the second; the kept part is the rest of the way round.
        return new BreakPlan(
            [Wrap(start + gap / 2, length)],
            [Wrap(start + gap + (length - gap) / 2, length)],
            [new BreakLanding(Wrap(first, length), 1), new BreakLanding(Wrap(secondRaw, length), 1)]);
    }

    /// <summary>x folded into [0, length).</summary>
    private static double Wrap(double x, double length)
    {
        var r = x - Math.Floor(x / length) * length;
        return r >= length ? 0 : r;
    }
}
