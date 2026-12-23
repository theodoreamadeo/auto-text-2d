namespace Shared.Geometry;

/// <summary>The kinds of dimension create_dimension can make.</summary>
public static class DimensionTypes
{
    public const string Horizontal = "horizontal";
    public const string Vertical = "vertical";
    public const string Aligned = "aligned";
    public const string Radius = "radius";
    public const string Diameter = "diameter";
    public const string Angular = "angular";

    /// <summary>The types that measure between two points; see <see cref="DimensionMath.Linear"/>.</summary>
    public static readonly IReadOnlyList<string> Linear = [Horizontal, Vertical, Aligned];

    /// <summary>Every type create_dimension makes.</summary>
    public static readonly IReadOnlyList<string> All = [Horizontal, Vertical, Aligned, Radius, Diameter, Angular];

    public static bool IsLinear(string type) => type is Horizontal or Vertical or Aligned;

    public static bool IsRadial(string type) => type is Radius or Diameter;

    /// <summary>The canonical name for <paramref name="text"/> (ignoring case and surrounding spaces), or false when it names no supported type.</summary>
    public static bool TryParse(string? text, out string type)
    {
        type = string.Empty;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var key = text.Trim().ToLowerInvariant();
        foreach (var known in All)
        {
            if (known == key)
            {
                type = known;
                return true;
            }
        }

        return false;
    }
}

/// <summary>Where a linear dimension goes.</summary>
/// <param name="RotationRad">Direction of the dimension line: 0 for horizontal, pi/2 for vertical, the direction start-to-end for aligned.</param>
/// <param name="DimLineX">A point ON the dimension line (the middle of it, between the extension lines).</param>
/// <param name="Measurement">What AutoCAD should measure, in drawing units.</param>
/// <param name="Offset">The signed offset actually used (the default when none was given).</param>
public readonly record struct LinearDimensionLayout(
    string Type, double RotationRad, double DimLineX, double DimLineY, double Measurement, double Offset);

/// <summary>Where a radius or diameter dimension goes on a circle or arc.</summary>
/// <param name="AngleDeg">Direction from the centre to the chord point, counter-clockwise from +X, in [0, 360).</param>
/// <param name="ChordX">The point on the circle the dimension touches (the arrow tip).</param>
/// <param name="FarChordX">The point diametrically opposite (used by a diameter dimension).</param>
/// <param name="LeaderLength">The leader length used (the default when none was given).</param>
/// <param name="Measurement">The radius for a radius dimension, the diameter for a diameter dimension.</param>
public readonly record struct RadialDimensionLayout(
    string Type,
    double CenterX,
    double CenterY,
    double Radius,
    double AngleDeg,
    double ChordX,
    double ChordY,
    double FarChordX,
    double FarChordY,
    double LeaderLength,
    double Measurement);

/// <summary>Where an angular dimension goes: the angle runs counter-clockwise from the first ray to the second.</summary>
/// <param name="ArcRadius">Distance from the vertex to the dimension arc (the default when none was given).</param>
/// <param name="ArcX">A point on the dimension arc, in the middle of the measured sector.</param>
/// <param name="SweepRad">The measured angle in radians, in (0, 2 pi).</param>
public readonly record struct AngularDimensionLayout(
    double VertexX, double VertexY, double ArcRadius, double ArcX, double ArcY, double SweepRad, double SweepDeg);

public static class DimensionMath
{
    /// <summary>The default offset when none is given, as a fraction of the measured length.</summary>
    public const double DefaultOffsetFraction = 0.1;

    /// <summary>The default leader angle on a full circle: up and to the right, where there is usually room.</summary>
    public const double DefaultCircleAngleDeg = 45;

    /// <summary>Degrees folded into [0, 360).</summary>
    public static double Mod360(double degrees)
    {
        var folded = degrees % 360.0;
        return folded < 0 ? folded + 360.0 : folded;
    }

    /// <summary>How far an arc runs, counter-clockwise from <paramref name="startDeg"/> to <paramref name="endDeg"/>, in (0, 360].</summary>
    public static double ArcSpanDeg(double startDeg, double endDeg)
    {
        var span = Mod360(endDeg - startDeg);
        return span < 1e-9 ? 360.0 : span;
    }

    /// <summary>The direction halfway along an arc that runs counter-clockwise from start to end.</summary>
    public static double ArcMidAngleDeg(double startDeg, double endDeg) =>
        Mod360(startDeg + ArcSpanDeg(startDeg, endDeg) / 2);

    /// <summary>True when the direction <paramref name="angleDeg"/> from the centre falls within the arc (the ends count).</summary>
    public static bool AngleWithinArc(double startDeg, double endDeg, double angleDeg, double toleranceDeg = 1e-6)
    {
        var span = ArcSpanDeg(startDeg, endDeg);
        var relative = Mod360(angleDeg - startDeg);
        return relative <= span + toleranceDeg || relative >= 360.0 - toleranceDeg;
    }

    /// <summary>
    /// Places a radius or diameter dimension on a circle or arc: the dimension touches the circle at <paramref name="angleDeg"/> and, for a
    /// diameter, runs through the centre to the opposite side. A leader of <paramref name="leaderLength"/> carries the text; when none is given it
    /// is half the radius, but never less than <paramref name="minLeaderLength"/> (so the text clears the arrowhead on a small circle).
    /// </summary>
    /// <exception cref="ArgumentException">Unknown type or a number that is not finite or not positive.</exception>
    public static RadialDimensionLayout Radial(
        string type, double cx, double cy, double radius, double angleDeg, double? leaderLength, double minLeaderLength = 0)
    {
        if (!DimensionTypes.IsRadial(type))
        {
            throw new ArgumentException($"'type' must be radius or diameter here (got '{type}').");
        }

        if (!double.IsFinite(cx) || !double.IsFinite(cy) || !double.IsFinite(radius) || !(radius > 0))
        {
            throw new ArgumentException("The circle needs a finite centre and a radius greater than 0.");
        }

        if (!double.IsFinite(angleDeg))
        {
            throw new ArgumentException("'angleDeg' must be a finite number of degrees.");
        }

        if (leaderLength is { } given && (!double.IsFinite(given) || !(given > 0)))
        {
            throw new ArgumentException("'leaderLength' must be a number greater than 0.");
        }

        var angle = Mod360(angleDeg);
        var rad = angle * Math.PI / 180.0;
        var ux = Math.Cos(rad);
        var uy = Math.Sin(rad);
        var leader = leaderLength ?? Math.Max(0.5 * radius, Math.Max(0, minLeaderLength));
        var measurement = type == DimensionTypes.Radius ? radius : 2 * radius;

        return new RadialDimensionLayout(
            type, cx, cy, radius, angle, cx + radius * ux, cy + radius * uy, cx - radius * ux, cy - radius * uy, leader, measurement);
    }

    /// <summary>
    /// Places an angular dimension at <paramref name="vx"/>, <paramref name="vy"/> between the ray towards (sx, sy) and the ray towards (ex, ey).
    /// The angle measured is the one that runs COUNTER-CLOCKWISE from the first ray to the second (swap the points for the other one, which is how
    /// a reflex angle is asked for); the dimension arc sits halfway through that sector at <paramref name="arcRadius"/>, which defaults to half the
    /// shorter ray.
    /// </summary>
    /// <exception cref="ArgumentException">A ray of length 0, two rays that point the same way, or a number that is not finite or not positive.</exception>
    public static AngularDimensionLayout Angular(
        double vx, double vy, double sx, double sy, double ex, double ey, double? arcRadius)
    {
        if (!double.IsFinite(vx) || !double.IsFinite(vy) || !double.IsFinite(sx) || !double.IsFinite(sy) || !double.IsFinite(ex) || !double.IsFinite(ey))
        {
            throw new ArgumentException("The points must be finite numbers.");
        }

        if (arcRadius is { } given && (!double.IsFinite(given) || !(given > 0)))
        {
            throw new ArgumentException("'arcRadius' must be a number greater than 0.");
        }

        const double tiny = 1e-9;
        var d1 = Math.Sqrt((sx - vx) * (sx - vx) + (sy - vy) * (sy - vy));
        var d2 = Math.Sqrt((ex - vx) * (ex - vx) + (ey - vy) * (ey - vy));
        if (!(d1 > tiny) || !(d2 > tiny))
        {
            throw new ArgumentException("'start' and 'end' must both differ from 'vertex': each is a point on one side of the angle.");
        }

        var a1 = Math.Atan2(sy - vy, sx - vx);
        var a2 = Math.Atan2(ey - vy, ex - vx);
        var sweep = (a2 - a1) % (2 * Math.PI);
        if (sweep < 0)
        {
            sweep += 2 * Math.PI;
        }

        if (sweep < 1e-9 || 2 * Math.PI - sweep < 1e-9)
        {
            throw new ArgumentException("'start' and 'end' lie in the same direction from 'vertex', so there is no angle to measure.");
        }

        var radius = arcRadius ?? 0.5 * Math.Min(d1, d2);
        var mid = a1 + sweep / 2;
        return new AngularDimensionLayout(
            vx, vy, radius, vx + radius * Math.Cos(mid), vy + radius * Math.Sin(mid), sweep, sweep * 180.0 / Math.PI);
    }

    /// <summary>
    /// Works out the dimension line for a horizontal, vertical or aligned dimension between two points.
    /// <para>
    /// Sign of <paramref name="offset"/> (positive when omitted): horizontal, positive puts the line ABOVE the higher point and negative BELOW the
    /// lower point; vertical, positive puts it RIGHT of the right-most point and negative LEFT of the left-most; aligned, positive puts it to the
    /// LEFT of the direction start-to-end and negative to the right. Measured from the points themselves (not their midpoint), so the extension
    /// lines never cross when the points differ in the other coordinate.
    /// </para>
    /// </summary>
    /// <exception cref="ArgumentException">Unknown type, a non-finite number, or a zero measurement (which AutoCAD would draw as an empty dimension).</exception>
    public static LinearDimensionLayout Linear(string type, double x1, double y1, double x2, double y2, double? offset)
    {
        if (!double.IsFinite(x1) || !double.IsFinite(y1) || !double.IsFinite(x2) || !double.IsFinite(y2))
        {
            throw new ArgumentException("The points must be finite numbers.");
        }

        if (offset is { } given && !double.IsFinite(given))
        {
            throw new ArgumentException("'offset' must be a finite number.");
        }

        const double tiny = 1e-9;
        var dx = x2 - x1;
        var dy = y2 - y1;
        var midX = (x1 + x2) / 2;
        var midY = (y1 + y2) / 2;

        switch (type)
        {
            case DimensionTypes.Horizontal:
            {
                var length = Math.Abs(dx);
                if (!(length > tiny))
                {
                    throw new ArgumentException(
                        "start and end have the same x, so a horizontal dimension would measure 0. Use type 'vertical' or 'aligned'.");
                }

                var used = offset ?? DefaultOffsetFraction * length;
                var y = used >= 0 ? Math.Max(y1, y2) + used : Math.Min(y1, y2) + used;
                return new LinearDimensionLayout(type, 0, midX, y, length, used);
            }

            case DimensionTypes.Vertical:
            {
                var length = Math.Abs(dy);
                if (!(length > tiny))
                {
                    throw new ArgumentException(
                        "start and end have the same y, so a vertical dimension would measure 0. Use type 'horizontal' or 'aligned'.");
                }

                var used = offset ?? DefaultOffsetFraction * length;
                var x = used >= 0 ? Math.Max(x1, x2) + used : Math.Min(x1, x2) + used;
                return new LinearDimensionLayout(type, Math.PI / 2, x, midY, length, used);
            }

            case DimensionTypes.Aligned:
            {
                var length = Math.Sqrt(dx * dx + dy * dy);
                if (!(length > tiny))
                {
                    throw new ArgumentException("start and end are the same point, so there is nothing to measure.");
                }

                var used = offset ?? DefaultOffsetFraction * length;

                // Left-hand normal of the direction start-to-end.
                var nx = -dy / length;
                var ny = dx / length;
                return new LinearDimensionLayout(
                    type, Math.Atan2(dy, dx), midX + nx * used, midY + ny * used, length, used);
            }

            default:
                throw new ArgumentException(
                    $"'type' must be one of {string.Join(", ", DimensionTypes.Linear)} (got '{type}').");
        }
    }
}
