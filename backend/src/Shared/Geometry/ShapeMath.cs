namespace Shared.Geometry;

/// <summary>A polyline vertex. <see cref="Bulge"/> applies to the segment from this vertex to the next.</summary>
public readonly record struct Vertex2(double X, double Y, double Bulge = 0);

/// <summary>An arc in the XY plane. Angles are radians in [0, 2π); the arc always runs counter-clockwise start → end.</summary>
public readonly record struct ArcSpec(double CenterX, double CenterY, double Radius, double StartAngleRad, double EndAngleRad);

/// <summary>
/// An ellipse in AutoCAD's native form: major axis angle, radius ratio in (0, 1], and start/end angles.
/// Start/end are true geometric angles (the direction from the center to the point), measured counter-clockwise
/// from the major axis. They are NOT parametric: AutoCAD's Ellipse constructor takes angles, confirmed by LIST
/// output (a 200x100 ellipse given 45 degrees ends at (44.72, 44.72), not (70.71, 35.36)).
/// </summary>
public readonly record struct EllipseSpec(
    double MajorRadius,
    double MinorRadius,
    double MajorAxisAngleRad,
    double RadiusRatio,
    double StartAngleRad,
    double EndAngleRad);

/// <summary>
/// Pure 2D geometry for the shape tools. No AutoCAD types so it stays unit-testable outside AutoCAD.
/// All validation failures throw <see cref="ArgumentException"/> with a message safe to show to the model.
/// </summary>
public static class ShapeMath
{
    /// <summary>Bulge of a 90 degree arc: tan(90° / 4).</summary>
    public const double QuarterTurnBulge = 0.41421356237309503;

    public const int MaxPolygonSides = 1024;

    private const double Epsilon = 1e-9;
    private const double TwoPi = 2 * Math.PI;

    public static double DegToRad(double degrees) => degrees * Math.PI / 180.0;

    public static double RadToDeg(double radians) => radians * 180.0 / Math.PI;

    /// <summary>Normalizes an angle to [0, 2π).</summary>
    public static double NormalizeRad(double radians)
    {
        var r = radians % TwoPi;
        if (r < 0)
        {
            r += TwoPi;
        }

        return r >= TwoPi ? 0 : r;
    }

    // ---------------------------------------------------------------- arcs

    /// <summary>
    /// Arc passing through <paramref name="a"/> → <paramref name="b"/> → <paramref name="c"/> (start, a point on the arc, end).
    /// </summary>
    public static ArcSpec ThreePointArc(double ax, double ay, double bx, double by, double cx, double cy)
    {
        var abx = bx - ax;
        var aby = by - ay;
        var acx = cx - ax;
        var acy = cy - ay;
        var bcx = cx - bx;
        var bcy = cy - by;

        var lenAb = Math.Sqrt(abx * abx + aby * aby);
        var lenAc = Math.Sqrt(acx * acx + acy * acy);
        var lenBc = Math.Sqrt(bcx * bcx + bcy * bcy);
        if (lenAb < Epsilon || lenAc < Epsilon || lenBc < Epsilon)
        {
            throw new ArgumentException("the three arc points must be distinct.");
        }

        // z-component of (b - a) x (c - a). Its sign is the direction of travel a → b → c.
        var cross = abx * acy - aby * acx;
        if (Math.Abs(cross) / (lenAb * lenAc) < Epsilon)
        {
            throw new ArgumentException("the three arc points are collinear, so they do not define an arc.");
        }

        // Circumcenter, computed relative to point a for numerical stability.
        var d = 2 * cross;
        var abSq = abx * abx + aby * aby;
        var acSq = acx * acx + acy * acy;
        var ux = (acy * abSq - aby * acSq) / d;
        var uy = (abx * acSq - acx * abSq) / d;

        var centerX = ax + ux;
        var centerY = ay + uy;
        var radius = Math.Sqrt(ux * ux + uy * uy);

        var angleA = Math.Atan2(ay - centerY, ax - centerX);
        var angleC = Math.Atan2(cy - centerY, cx - centerX);

        // AutoCAD arcs are always counter-clockwise. If a → b → c travels clockwise, the same arc
        // runs counter-clockwise from c to a.
        var (start, end) = cross > 0 ? (angleA, angleC) : (angleC, angleA);

        return new ArcSpec(centerX, centerY, radius, NormalizeRad(start), NormalizeRad(end));
    }

    /// <summary>Arc from a center, radius and start/end angles in degrees (counter-clockwise from +X).</summary>
    public static ArcSpec ArcFromCenterAngles(double centerX, double centerY, double radius, double startDeg, double endDeg)
    {
        if (!(radius > 0))
        {
            throw new ArgumentException("radius must be greater than 0.");
        }

        var start = NormalizeRad(DegToRad(startDeg));
        var end = NormalizeRad(DegToRad(endDeg));
        if (Math.Abs(start - end) < Epsilon)
        {
            throw new ArgumentException(
                "startAngleDeg and endAngleDeg describe an empty or full circle; use create_circle for a full circle.");
        }

        return new ArcSpec(centerX, centerY, radius, start, end);
    }

    // ------------------------------------------------------------- ellipses

    /// <summary>
    /// Converts width/height/rotation into AutoCAD's ellipse form. AutoCAD requires the major axis to be the
    /// longer one (ratio in (0, 1]), so a tall ellipse is expressed by rotating the major axis by 90 degrees.
    /// Optional start/end are true geometric angles (direction from the center), measured counter-clockwise
    /// from the end of the width axis, as in AutoCAD's ELLIPSE Arc command.
    /// </summary>
    public static EllipseSpec Ellipse(double width, double height, double rotationDeg, double? startDeg, double? endDeg)
    {
        if (!(width > 0) || !(height > 0))
        {
            throw new ArgumentException("width and height must both be greater than 0.");
        }

        if ((startDeg is null) != (endDeg is null))
        {
            throw new ArgumentException("provide both startAngleDeg and endAngleDeg for an elliptical arc, or neither for a full ellipse.");
        }

        var swapped = height > width;
        var major = Math.Max(width, height) / 2;
        var minor = Math.Min(width, height) / 2;
        var ratio = minor / major;
        if (ratio < 1e-6)
        {
            throw new ArgumentException("the ellipse is too thin: width and height differ by more than a factor of 1,000,000.");
        }

        var axisAngle = DegToRad(rotationDeg) + (swapped ? Math.PI / 2 : 0);

        double startAngle = 0;
        double endAngle = TwoPi;
        if (startDeg is { } s && endDeg is { } e)
        {
            // Angles are given relative to the width axis, but AutoCAD measures them from the major axis.
            // When the axes were swapped the major axis is the width axis rotated by +90 degrees, so every
            // angle is 90 degrees smaller when measured from it.
            var shift = swapped ? Math.PI / 2 : 0;
            startAngle = NormalizeRad(DegToRad(s) - shift);
            endAngle = NormalizeRad(DegToRad(e) - shift);
            if (Math.Abs(startAngle - endAngle) < Epsilon)
            {
                throw new ArgumentException("startAngleDeg and endAngleDeg are the same; omit both for a full ellipse.");
            }
        }

        return new EllipseSpec(major, minor, axisAngle, ratio, startAngle, endAngle);
    }

    // ---------------------------------------------------------- polylines

    /// <summary>
    /// Closed rectangle as polyline vertices, counter-clockwise from the corner, rotated about the corner.
    /// With <paramref name="cornerRadius"/> &gt; 0 the corners become 90 degree arcs (bulge segments).
    /// </summary>
    public static Vertex2[] Rectangle(
        double cornerX, double cornerY, double width, double height, double rotationDeg, double cornerRadius = 0)
    {
        if (!(width > 0) || !(height > 0))
        {
            throw new ArgumentException("width and height must both be greater than 0.");
        }

        if (cornerRadius < 0)
        {
            throw new ArgumentException("cornerRadius cannot be negative.");
        }

        var maxRadius = Math.Min(width, height) / 2;
        if (cornerRadius > maxRadius + Epsilon)
        {
            throw new ArgumentException(
                $"cornerRadius ({cornerRadius}) cannot exceed half of the smaller side ({maxRadius}).");
        }

        Vertex2[] local;
        if (cornerRadius <= Epsilon)
        {
            local =
            [
                new(0, 0), new(width, 0), new(width, height), new(0, height),
            ];
        }
        else
        {
            var r = cornerRadius;
            var b = QuarterTurnBulge;
            // Counter-clockwise from the bottom edge; each arc corner is counter-clockwise, so its bulge is positive.
            local =
            [
                new(r, 0),                new(width - r, 0, b),
                new(width, r),            new(width, height - r, b),
                new(width - r, height),   new(r, height, b),
                new(0, height - r),       new(0, r, b),
            ];
            local = DropZeroLengthStraightSegments(local);
        }

        var cos = Math.Cos(DegToRad(rotationDeg));
        var sin = Math.Sin(DegToRad(rotationDeg));
        var result = new Vertex2[local.Length];
        for (var i = 0; i < local.Length; i++)
        {
            var v = local[i];
            result[i] = new Vertex2(
                cornerX + v.X * cos - v.Y * sin,
                cornerY + v.X * sin + v.Y * cos,
                v.Bulge);
        }

        return result;
    }

    /// <summary>
    /// Regular polygon vertices, counter-clockwise. Like AutoCAD's POLYGON command: for an inscribed polygon
    /// <paramref name="radius"/> is the circumradius and <paramref name="rotationDeg"/> is the direction from the
    /// center to the first vertex; for a circumscribed polygon <paramref name="radius"/> is the apothem and
    /// <paramref name="rotationDeg"/> is the direction from the center to the midpoint of the first edge.
    /// </summary>
    public static Vertex2[] Polygon(
        double centerX, double centerY, int sides, double radius, bool circumscribed, double rotationDeg)
    {
        if (sides < 3 || sides > MaxPolygonSides)
        {
            throw new ArgumentException($"sides must be between 3 and {MaxPolygonSides}.");
        }

        if (!(radius > 0))
        {
            throw new ArgumentException("radius must be greater than 0.");
        }

        var step = TwoPi / sides;
        var vertexRadius = circumscribed ? radius / Math.Cos(Math.PI / sides) : radius;
        var firstAngle = DegToRad(rotationDeg) - (circumscribed ? Math.PI / sides : 0);

        var result = new Vertex2[sides];
        for (var i = 0; i < sides; i++)
        {
            var angle = firstAngle + i * step;
            result[i] = new Vertex2(
                centerX + vertexRadius * Math.Cos(angle),
                centerY + vertexRadius * Math.Sin(angle));
        }

        return result;
    }

    /// <summary>
    /// When the corner radius is exactly half a side, the straight segment between two arcs has zero length.
    /// Drop its start vertex: the previous arc then ends at the same point, so the shape is unchanged.
    /// </summary>
    private static Vertex2[] DropZeroLengthStraightSegments(Vertex2[] closedLoop)
    {
        var keep = new List<Vertex2>(closedLoop.Length);
        for (var i = 0; i < closedLoop.Length; i++)
        {
            var current = closedLoop[i];
            var next = closedLoop[(i + 1) % closedLoop.Length];
            var zeroLength = Math.Abs(current.X - next.X) < Epsilon && Math.Abs(current.Y - next.Y) < Epsilon;
            if (current.Bulge == 0 && zeroLength)
            {
                continue;
            }

            keep.Add(current);
        }

        return [.. keep];
    }
}
