using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Shared.Geometry;
using Shared.Tools;

namespace AutoCad.Plugin.Tools;

/// <summary>
/// Describes an entity as plain, finite, rounded data for Claude. Two detail levels: lean (list_entities, no arrays)
/// and detailed (get_entities). Describing NEVER throws: whatever AutoCAD refuses to tell us is simply left out.
/// </summary>
public static class EntityDescriber
{
    private const int MaxVertices = 500;
    private const int MaxTextLength = 100;

    public static EntityInfo Describe(Entity entity, bool detailed)
    {
        var handle = Safe(() => entity.Handle.ToString(), "?");
        var kind = Safe(() => EntityKinds.FromDxfName(entity.GetRXClass().DxfName), EntityKinds.Other);
        var layer = Safe(() => entity.Layer, "?");
        var color = Safe(() => DescribeColor(entity.Color), "bylayer");
        var bbox = Safe<double[]?>(() => TryGetBox(entity) is { } box ? Num.R(box.ToArray()) : null, null);
        var properties = Safe<Dictionary<string, object?>?>(() => BuildProperties(entity, kind, detailed), null);

        return new EntityInfo(handle, kind, layer, color, bbox, properties is { Count: > 0 } ? properties : null);
    }

    /// <summary>Bounding box in XY, or null when AutoCAD cannot compute one (xlines, rays, proxies) or it is non-finite.</summary>
    public static Box? TryGetBox(Entity entity)
    {
        try
        {
            var extents = entity.GeometricExtents;
            var box = new Box(extents.MinPoint.X, extents.MinPoint.Y, extents.MaxPoint.X, extents.MaxPoint.Y);
            return box.IsFinite ? box : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>"bylayer", "byblock", "aci:&lt;1-255&gt;" or "#RRGGBB". Never leaks the raw 256 (ByLayer) / 0 (ByBlock) indices.</summary>
    public static string DescribeColor(Color color) => color.ColorMethod switch
    {
        ColorMethod.ByLayer => "bylayer",
        ColorMethod.ByBlock => "byblock",
        ColorMethod.ByAci => color.ColorIndex switch
        {
            >= 1 and <= 255 => $"aci:{color.ColorIndex}",
            0 => "byblock",
            _ => "bylayer",
        },
        ColorMethod.ByColor => $"#{color.Red:X2}{color.Green:X2}{color.Blue:X2}",
        _ => "bylayer",
    };

    private static Dictionary<string, object?> BuildProperties(Entity entity, string kind, bool detailed)
    {
        var p = new Dictionary<string, object?>();

        // Null means "unknown or non-finite": leave the key out rather than send null or risk a serialization failure.
        void Put(string key, object? value)
        {
            if (value is not null)
            {
                p[key] = value;
            }
        }

        // Like Put, but the value is read here, so an exception from AutoCAD drops only this one key.
        void PutSafe(string key, Func<object?> read)
        {
            try
            {
                Put(key, read());
            }
            catch
            {
                // Leave the key out.
            }
        }

        switch (entity)
        {
            case Line line:
                Put("start", Pt(line.StartPoint));
                Put("end", Pt(line.EndPoint));
                Put("length", Num.R(line.Length));
                if (detailed)
                {
                    Put("angleDeg", Num.R(AngleDeg(line.Angle)));
                }

                break;

            case Circle circle:
                Put("center", Pt(circle.Center));
                Put("radius", Num.R(circle.Radius));
                if (detailed)
                {
                    Put("circumference", Num.R(circle.Circumference));
                    Put("area", Num.R(circle.Area));
                }

                break;

            case Arc arc:
            {
                // Arc.StartAngle/EndAngle are relative to the arc's own plane. An arc whose normal points to -Z
                // (some mirror operations produce one) runs clockwise in world coordinates, so its world-space
                // counter-clockwise start is its EndPoint. Derive everything from the world-space points.
                var flipped = arc.Normal.Z < 0;
                var startPoint = flipped ? arc.EndPoint : arc.StartPoint;
                var endPoint = flipped ? arc.StartPoint : arc.EndPoint;
                var center = arc.Center;

                Put("center", Pt(center));
                Put("radius", Num.R(arc.Radius));
                Put("startAngleDeg", Num.R(AngleDeg(Math.Atan2(startPoint.Y - center.Y, startPoint.X - center.X))));
                Put("endAngleDeg", Num.R(AngleDeg(Math.Atan2(endPoint.Y - center.Y, endPoint.X - center.X))));
                Put("length", Num.R(arc.Length));
                if (detailed)
                {
                    Put("startPoint", Pt(startPoint));
                    Put("endPoint", Pt(endPoint));
                }

                break;
            }

            case Ellipse ellipse:
                Put("center", Pt(ellipse.Center));
                Put("majorRadius", Num.R(ellipse.MajorRadius));
                Put("minorRadius", Num.R(ellipse.MinorRadius));
                Put("majorAxisAngleDeg", Num.R(AngleDeg(Math.Atan2(ellipse.MajorAxis.Y, ellipse.MajorAxis.X))));
                if (detailed)
                {
                    var isArc = !ellipse.Closed;
                    Put("isArc", isArc);
                    if (isArc)
                    {
                        // Measured from the major axis (see majorAxisAngleDeg), as AutoCAD's LIST reports them.
                        Put("startAngleDeg", Num.R(AngleDeg(ellipse.StartAngle)));
                        Put("endAngleDeg", Num.R(AngleDeg(ellipse.EndAngle)));
                    }
                    else
                    {
                        Put("area", Num.R(ellipse.Area));
                    }

                    Put("length", CurveLength(ellipse));
                }

                break;

            case Polyline polyline:
                DescribePolyline(polyline, detailed, Put);
                break;

            case DBText text:
                // Every read is guarded on its own: one property AutoCAD refuses must not cost us the others.
                PutSafe("contents", () => Truncate(text.TextString));
                Put("multiline", false);
                // The justification point, which is what create_text's 'position' means, not the insertion point AutoCAD recomputes from it.
                PutSafe("position", () => Pt(text.IsDefaultAlignment ? text.Position : text.AlignmentPoint));
                PutSafe("height", () => Num.R(text.Height));
                PutSafe("rotationDeg", () => Num.R(AngleDeg(text.Rotation)));
                PutSafe("justify", () => TextJustifyNames.FromAutoCadName(text.Justify.ToString()));
                if (detailed)
                {
                    PutSafe("style", () => text.TextStyleName);
                    PutSafe("widthFactor", () => Math.Abs(text.WidthFactor - 1) > 1e-9 ? Num.R(text.WidthFactor) : null);
                    PutSafe("mirrored", () => text.IsMirroredInX || text.IsMirroredInY ? (object?)true : null);
                }

                break;

            case MText mtext:
                PutSafe("contents", () => Truncate(mtext.Text));
                Put("multiline", true);
                PutSafe("position", () => Pt(mtext.Location));
                PutSafe("height", () => Num.R(mtext.TextHeight));
                PutSafe("rotationDeg", () => Num.R(AngleDeg(Math.Atan2(mtext.Direction.Y, mtext.Direction.X))));
                PutSafe("justify", () => TextJustifyNames.FromAutoCadName(mtext.Attachment.ToString()));
                PutSafe("width", () => mtext.Width > 0 ? Num.R(mtext.Width) : null);
                if (detailed)
                {
                    PutSafe("style", () => mtext.TextStyleName);
                }

                break;

            case Dimension dim:
                PutSafe("dimensionType", () => DimensionTypeName(dim));
                // An angular dimension is measured in radians; Claude and the user speak degrees.
                PutSafe("measurement", () => Num.R(dim is Point3AngularDimension or LineAngularDimension2 ? dim.Measurement * 180.0 / Math.PI : dim.Measurement));
                PutSafe("text", () => DimensionTools.FormatShown(dim));
                // Stored MText-escaped; shown as it was typed, so Claude never escapes an override a second time when it reuses one.
                PutSafe("textOverride", () => string.IsNullOrEmpty(dim.DimensionText) ? null : Truncate(TextEscape.FromMText(dim.DimensionText)));
                PutSafe("textPosition", () => Pt(dim.TextPosition));
                PutSafe("style", () => dim.DimensionStyleName);
                switch (dim)
                {
                    case RotatedDimension rotated:
                        PutSafe("start", () => Pt(rotated.XLine1Point));
                        PutSafe("end", () => Pt(rotated.XLine2Point));
                        PutSafe("dimLinePoint", () => Pt(rotated.DimLinePoint));
                        break;

                    case AlignedDimension aligned:
                        PutSafe("start", () => Pt(aligned.XLine1Point));
                        PutSafe("end", () => Pt(aligned.XLine2Point));
                        PutSafe("dimLinePoint", () => Pt(aligned.DimLinePoint));
                        break;

                    case RadialDimension radial:
                        PutSafe("center", () => Pt(radial.Center));
                        PutSafe("chordPoint", () => Pt(radial.ChordPoint));
                        PutSafe("leaderLength", () => Num.R(radial.LeaderLength));
                        break;

                    case DiametricDimension diametric:
                        PutSafe("chordPoint", () => Pt(diametric.ChordPoint));
                        PutSafe("farChordPoint", () => Pt(diametric.FarChordPoint));
                        PutSafe("leaderLength", () => Num.R(diametric.LeaderLength));
                        break;

                    case Point3AngularDimension angular:
                        PutSafe("vertex", () => Pt(angular.CenterPoint));
                        PutSafe("start", () => Pt(angular.XLine1Point));
                        PutSafe("end", () => Pt(angular.XLine2Point));
                        PutSafe("arcPoint", () => Pt(angular.ArcPoint));
                        break;

                    case LineAngularDimension2 lines:
                        PutSafe("line1Start", () => Pt(lines.XLine1Start));
                        PutSafe("line1End", () => Pt(lines.XLine1End));
                        PutSafe("line2Start", () => Pt(lines.XLine2Start));
                        PutSafe("line2End", () => Pt(lines.XLine2End));
                        PutSafe("arcPoint", () => Pt(lines.ArcPoint));
                        break;
                }

                if (detailed)
                {
                    PutSafe("textHeight", () => DimensionTools.DrawnTextHeight(dim));
                }

                break;

            case Spline spline:
                // Every read is guarded on its own; a spline built from control points has no fit points, and that only drops those keys.
                PutSafe("closed", () => spline.Closed);
                PutSafe("degree", () => spline.Degree);
                PutSafe("fitPointCount", () => spline.HasFitData ? spline.NumFitPoints : null);
                PutSafe("length", () => CurveLength(spline));
                PutSafe("start", () => Pt(spline.StartPoint));
                PutSafe("end", () => Pt(spline.EndPoint));
                if (detailed)
                {
                    PutSafe("fitPoints", () =>
                    {
                        if (!spline.HasFitData)
                        {
                            return null;
                        }

                        var points = new List<double[]>();
                        for (var i = 0; i < Math.Min(spline.NumFitPoints, MaxVertices); i++)
                        {
                            if (Pt(spline.GetFitPointAt(i)) is not { } point)
                            {
                                return null;
                            }

                            points.Add(point);
                        }

                        return points.ToArray();
                    });
                }

                break;

            case Hatch hatch:
                // Every read is guarded on its own. A hatch is not linked to its boundary, whatever it was made from.
                PutSafe("pattern", () => hatch.PatternName);
                PutSafe("solid", () => hatch.IsSolidFill);
                PutSafe("scale", () => hatch.IsSolidFill ? null : Num.R(hatch.PatternScale));
                PutSafe("angleDeg", () => hatch.IsSolidFill ? null : Num.R(AngleDeg(hatch.PatternAngle)));
                PutSafe("area", () => Num.R(hatch.Area));
                PutSafe("loopCount", () => hatch.NumberOfLoops);
                PutSafe("associative", () => hatch.Associative);
                if (detailed)
                {
                    PutSafe("lineCount", () => hatch.IsSolidFill ? null : hatch.NumberOfHatchLines);
                }

                break;

            case MLeader leader:
                // The note, where it sits, and the point the arrowhead touches. Every read is guarded on its own.
                PutSafe("contents", () =>
                {
                    if (leader.ContentType != ContentType.MTextContent)
                    {
                        return null;
                    }

                    using var content = leader.MText;
                    return Truncate(content.Text);
                });
                PutSafe("position", () => Pt(leader.TextLocation));
                PutSafe("arrowPoint", () => Pt(leader.GetFirstVertex(0)));
                PutSafe("textHeight", () =>
                {
                    if (leader.ContentType != ContentType.MTextContent)
                    {
                        return null;
                    }

                    using var content = leader.MText;
                    return Num.R(content.TextHeight * leader.Scale);
                });
                if (detailed)
                {
                    PutSafe("leaderCount", () => leader.LeaderCount);
                }

                break;

            case BlockReference block:
                Put("blockName", block.Name);
                Put("position", Pt(block.Position));
                break;

            default:
                // Types we do not describe in detail: say exactly what AutoCAD calls them.
                if (kind is EntityKinds.Other or EntityKinds.Polyline)
                {
                    Put("dxfName", entity.GetRXClass().DxfName);
                }

                break;
        }

        return p;
    }

    /// <summary>What kind of dimension this is, in the words create_dimension uses where it has them.</summary>
    private static string DimensionTypeName(Dimension dim)
    {
        switch (dim)
        {
            case RotatedDimension rotated:
            {
                // Direction of the dimension line, folded into [0, pi): 0 is horizontal, pi/2 vertical, anything else a rotated dimension.
                var angle = ((rotated.Rotation % Math.PI) + Math.PI) % Math.PI;
                const double tolerance = 1e-6;
                if (angle < tolerance || Math.PI - angle < tolerance)
                {
                    return DimensionTypes.Horizontal;
                }

                return Math.Abs(angle - Math.PI / 2) < tolerance ? DimensionTypes.Vertical : "rotated";
            }

            case AlignedDimension:
                return DimensionTypes.Aligned;
            case RadialDimension:
                return "radius";
            case DiametricDimension:
                return "diameter";
            case Point3AngularDimension or LineAngularDimension2:
                return "angular";
            case ArcDimension:
                return "arc_length";
            case OrdinateDimension:
                return "ordinate";
            case RadialDimensionLarge:
                return "jogged_radius";
            default:
                return "other";
        }
    }

    private static void DescribePolyline(Polyline polyline, bool detailed, Action<string, object?> put)
    {
        var count = polyline.NumberOfVertices;

        var hasArcs = false;
        for (var i = 0; i < count; i++)
        {
            if (polyline.GetBulgeAt(i) != 0)
            {
                hasArcs = true;
                break;
            }
        }

        put("closed", polyline.Closed);
        put("vertexCount", count);
        put("hasArcs", hasArcs);
        put("length", Num.R(polyline.Length));
        if (polyline.Closed)
        {
            put("area", Num.R(polyline.Area));
        }

        if (!detailed)
        {
            return;
        }

        // Vertex arrays are the one thing that can get big, so cap them.
        var take = Math.Min(count, MaxVertices);

        var vertices = new double[take][];
        var allFinite = true;
        for (var i = 0; i < take; i++)
        {
            var point = polyline.GetPoint2dAt(i);
            var vertex = Num.R(new[] { point.X, point.Y });
            if (vertex is null)
            {
                allFinite = false;
                break;
            }

            vertices[i] = vertex;
        }

        if (allFinite)
        {
            put("vertices", vertices);
        }

        if (hasArcs)
        {
            var bulges = new double[take];
            for (var i = 0; i < take; i++)
            {
                bulges[i] = Num.R(polyline.GetBulgeAt(i)) ?? 0;
            }

            put("bulges", bulges);
        }

        if (count > take)
        {
            put("verticesTruncated", true);
        }
    }

    /// <summary>[x, y], or [x, y, z] only when z is not 0 (most drawings are flat, and this saves tokens).</summary>
    private static double[]? Pt(Point3d p) =>
        Math.Abs(p.Z) > 1e-9 ? Num.R(new[] { p.X, p.Y, p.Z }) : Num.R(new[] { p.X, p.Y });

    private static double AngleDeg(double radians) =>
        ShapeMath.RadToDeg(ShapeMath.NormalizeRad(radians));

    private static double? CurveLength(Curve curve)
    {
        try
        {
            return Num.R(curve.GetDistanceAtParameter(curve.EndParam));
        }
        catch
        {
            return null;
        }
    }

    private static string Truncate(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        return text.Length <= MaxTextLength ? text : text[..MaxTextLength] + "...";
    }

    private static T Safe<T>(Func<T> read, T fallback)
    {
        try
        {
            return read();
        }
        catch
        {
            return fallback;
        }
    }
}
