namespace Shared.Geometry;

/// <summary>
/// Pure geometry for create_hatch's "fill the area around this point": AutoCAD traces the edge of the area, and these checks make sure the
/// traced edge really is the area around that point before anything is drawn from it.
/// </summary>
public static partial class HatchMath
{
    /// <summary>How many straight pieces stand in for a full circle, and so for each arc in proportion to its sweep.</summary>
    public const int RingStepsPerCircle = 72;

    /// <summary>The corner points of a closed polyline as a ring, with every arc segment (a non-zero bulge) replaced by straight pieces.</summary>
    /// <param name="vertices">The polyline's vertices in order; <c>Bulge</c> belongs to the segment that STARTS at that vertex.</param>
    /// <returns>
    /// The ring without a repeated first point; empty when there are fewer than 2 vertices. Two vertices are enough when they are joined by arcs:
    /// AutoCAD traces a circle as a closed polyline of two vertices with a bulge of 1 each (two half circles). Two vertices joined by straight
    /// segments give a ring of only 2 points, which encloses nothing; callers check the ring has at least 3 points.
    /// </returns>
    public static IReadOnlyList<(double X, double Y)> SampleRing(IReadOnlyList<(double X, double Y, double Bulge)> vertices)
    {
        var ring = new List<(double X, double Y)>();
        if (vertices.Count < 2)
        {
            return ring;
        }

        for (var i = 0; i < vertices.Count; i++)
        {
            var from = vertices[i];
            var to = vertices[(i + 1) % vertices.Count];
            ring.Add((from.X, from.Y));

            if (Math.Abs(from.Bulge) < 1e-12 || !double.IsFinite(from.Bulge))
            {
                continue;
            }

            // A bulge is tan(sweep / 4): the arc's sweep is counter-clockwise when positive. The centre is on the chord's perpendicular bisector,
            // (1 - b^2) / (2b) half-chords from the middle, to the LEFT of the direction of travel for a positive bulge.
            var dx = to.X - from.X;
            var dy = to.Y - from.Y;
            var chord = Math.Sqrt(dx * dx + dy * dy);
            if (chord < 1e-12)
            {
                continue;
            }

            var b = from.Bulge;
            var sweep = 4.0 * Math.Atan(b);
            var offset = chord / 2.0 * (1.0 - b * b) / (2.0 * b);
            var centerX = (from.X + to.X) / 2.0 - dy / chord * offset;
            var centerY = (from.Y + to.Y) / 2.0 + dx / chord * offset;
            var start = Math.Atan2(from.Y - centerY, from.X - centerX);
            var radius = Math.Sqrt((from.X - centerX) * (from.X - centerX) + (from.Y - centerY) * (from.Y - centerY));

            var steps = Math.Max(2, (int)Math.Ceiling(Math.Abs(sweep) / (2.0 * Math.PI) * RingStepsPerCircle));
            for (var k = 1; k < steps; k++)
            {
                var angle = start + sweep * k / steps;
                ring.Add((centerX + radius * Math.Cos(angle), centerY + radius * Math.Sin(angle)));
            }
        }

        return ring;
    }

    /// <summary>A circle as a ring of <see cref="RingStepsPerCircle"/> points (counter-clockwise from angle 0).</summary>
    public static IReadOnlyList<(double X, double Y)> CircleRing(double centerX, double centerY, double radius)
    {
        var ring = new List<(double X, double Y)>(RingStepsPerCircle);
        for (var k = 0; k < RingStepsPerCircle; k++)
        {
            var angle = 2.0 * Math.PI * k / RingStepsPerCircle;
            ring.Add((centerX + radius * Math.Cos(angle), centerY + radius * Math.Sin(angle)));
        }

        return ring;
    }

    /// <summary>The area inside a ring (the shoelace formula); always positive, whichever way round the ring runs.</summary>
    public static double RingArea(IReadOnlyList<(double X, double Y)> ring)
    {
        var sum = 0.0;
        for (var i = 0; i < ring.Count; i++)
        {
            var a = ring[i];
            var b = ring[(i + 1) % ring.Count];
            sum += a.X * b.Y - b.X * a.Y;
        }

        return Math.Abs(sum) / 2.0;
    }

    /// <summary>True when the point lies strictly inside the ring (the even-odd rule). A point exactly on the edge may be either.</summary>
    public static bool PointInRing(IReadOnlyList<(double X, double Y)> ring, double x, double y)
    {
        var inside = false;
        for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
        {
            var (xi, yi) = ring[i];
            var (xj, yj) = ring[j];
            if ((yi > y) != (yj > y) && x < (xj - xi) * (y - yi) / (yj - yi) + xi)
            {
                inside = !inside;
            }
        }

        return inside;
    }

    /// <summary>
    /// Checks the traced rings against the point they were traced from. The largest ring is the outer edge and must contain the point; no other
    /// ring may (a point inside an island would have traced the island itself, as the outer edge). Rings are given in any order.
    /// </summary>
    /// <returns>The index of the outer ring, or null when the rings do not describe "the area around this point".</returns>
    public static int? OuterRingAround(IReadOnlyList<IReadOnlyList<(double X, double Y)>> rings, double x, double y)
    {
        if (rings.Count == 0)
        {
            return null;
        }

        var outer = 0;
        var outerArea = RingArea(rings[0]);
        for (var i = 1; i < rings.Count; i++)
        {
            var area = RingArea(rings[i]);
            if (area > outerArea)
            {
                outer = i;
                outerArea = area;
            }
        }

        if (!(outerArea > 0) || !PointInRing(rings[outer], x, y))
        {
            return null;
        }

        for (var i = 0; i < rings.Count; i++)
        {
            if (i != outer && PointInRing(rings[i], x, y))
            {
                return null;
            }
        }

        return outer;
    }
}
