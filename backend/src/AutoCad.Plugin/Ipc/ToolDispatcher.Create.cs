using System.Text.Json;
using AutoCad.Plugin.Tools;
using Shared.Geometry;
using Shared.Tools;

namespace AutoCad.Plugin.Ipc;

public static partial class ToolDispatcher
{
    private static CreateLineResult DispatchCreateLine(JsonElement args)
    {
        const string tool = "create_line";
        var parsed = ParseArgs<CreateLineArgs>(args, tool);

        var start = RequirePoint3d(parsed.Start, tool, "start");
        var end = RequirePoint3d(parsed.End, tool, "end");

        return LineTools.CreateLine(start, end, parsed.Layer, parsed.Color);
    }

    private static CreateCircleResult DispatchCreateCircle(JsonElement args)
    {
        const string tool = "create_circle";
        var parsed = ParseArgs<CreateCircleArgs>(args, tool);

        var center = RequirePoint3d(parsed.Center, tool, "center");
        if (!(parsed.Radius > 0))
        {
            throw new InvalidOperationException($"{tool}: 'radius' must be greater than 0.");
        }

        return CircleTools.CreateCircle(center, parsed.Radius, parsed.Layer, parsed.Color);
    }

    private static CreatePolylineResult DispatchCreatePolyline(JsonElement args)
    {
        const string tool = "create_polyline";
        var parsed = ParseArgs<CreatePolylineArgs>(args, tool);

        if (parsed.Vertices is null || parsed.Vertices.Length < 2)
        {
            throw new InvalidOperationException($"{tool}: 'vertices' needs at least 2 points.");
        }

        var bulges = parsed.Bulges;
        if (bulges is not null)
        {
            if (bulges.Length != parsed.Vertices.Length)
            {
                throw new InvalidOperationException(
                    $"{tool}: 'bulges' must have exactly one entry per vertex ({parsed.Vertices.Length}), got {bulges.Length}.");
            }

            if (!parsed.Closed && bulges[^1] != 0)
            {
                throw new InvalidOperationException(
                    $"{tool}: the last bulge shapes the closing segment, so it must be 0 for an open polyline (or set 'closed' to true).");
            }
        }

        if (parsed.Closed && parsed.Vertices.Length < 3 && (bulges is null || bulges.All(b => b == 0)))
        {
            throw new InvalidOperationException(
                $"{tool}: a closed polyline with straight segments needs at least 3 vertices.");
        }

        // A lightweight polyline is planar, so only X and Y are used (Z stays 0).
        var vertices = new Vertex2[parsed.Vertices.Length];
        for (var i = 0; i < parsed.Vertices.Length; i++)
        {
            var vertex = parsed.Vertices[i];
            if (vertex is null || vertex.Length < 2)
            {
                throw new InvalidOperationException($"{tool}: vertex {i} needs at least [x, y].");
            }

            var bulge = bulges?[i] ?? 0.0;
            if (!double.IsFinite(bulge))
            {
                throw new InvalidOperationException($"{tool}: bulge {i} is not a finite number.");
            }

            vertices[i] = new Vertex2(vertex[0], vertex[1], bulge);
        }

        return PolylineTools.CreatePolyline(vertices, parsed.Closed, parsed.Layer, parsed.Color);
    }

    private static CreateArcResult DispatchCreateArc(JsonElement args)
    {
        const string tool = "create_arc";
        var parsed = ParseArgs<CreateArcArgs>(args, tool);

        var mode = parsed.Mode?.Trim().ToLowerInvariant();
        ArcSpec spec;
        switch (mode)
        {
            case "three_point":
            {
                var start = RequirePoint2d(parsed.Start, tool, "start");
                var through = RequirePoint2d(parsed.Through, tool, "through");
                var end = RequirePoint2d(parsed.End, tool, "end");
                spec = Guard(tool, () => ShapeMath.ThreePointArc(start.X, start.Y, through.X, through.Y, end.X, end.Y));
                break;
            }

            case "center_angles":
            {
                var center = RequirePoint2d(parsed.Center, tool, "center");
                if (parsed.Radius is not { } radius || parsed.StartAngleDeg is not { } startDeg || parsed.EndAngleDeg is not { } endDeg)
                {
                    throw new InvalidOperationException(
                        $"{tool}: mode 'center_angles' requires 'center', 'radius', 'startAngleDeg' and 'endAngleDeg'.");
                }

                spec = Guard(tool, () => ShapeMath.ArcFromCenterAngles(center.X, center.Y, radius, startDeg, endDeg));
                break;
            }

            default:
                throw new InvalidOperationException(
                    $"{tool}: 'mode' must be 'three_point' or 'center_angles' (got '{parsed.Mode}').");
        }

        return ArcTools.CreateArc(spec, parsed.Layer, parsed.Color);
    }

    private static CreateEllipseResult DispatchCreateEllipse(JsonElement args)
    {
        const string tool = "create_ellipse";
        var parsed = ParseArgs<CreateEllipseArgs>(args, tool);

        var center = RequirePoint2d(parsed.Center, tool, "center");
        var spec = Guard(tool, () => ShapeMath.Ellipse(
            parsed.Width, parsed.Height, parsed.RotationDeg, parsed.StartAngleDeg, parsed.EndAngleDeg));

        return EllipseTools.CreateEllipse(center.X, center.Y, spec, parsed.Layer, parsed.Color);
    }

    private static CreatePolylineResult DispatchCreateRectangle(JsonElement args)
    {
        const string tool = "create_rectangle";
        var parsed = ParseArgs<CreateRectangleArgs>(args, tool);

        var corner = RequirePoint2d(parsed.Corner, tool, "corner");
        var vertices = Guard(tool, () => ShapeMath.Rectangle(
            corner.X, corner.Y, parsed.Width, parsed.Height, parsed.RotationDeg, parsed.CornerRadius));

        return PolylineTools.CreatePolyline(vertices, closed: true, parsed.Layer, parsed.Color);
    }

    private static CreatePolylineResult DispatchCreatePolygon(JsonElement args)
    {
        const string tool = "create_polygon";
        var parsed = ParseArgs<CreatePolygonArgs>(args, tool);

        var center = RequirePoint2d(parsed.Center, tool, "center");

        var mode = string.IsNullOrWhiteSpace(parsed.Mode) ? "inscribed" : parsed.Mode.Trim().ToLowerInvariant();
        if (mode is not ("inscribed" or "circumscribed"))
        {
            throw new InvalidOperationException(
                $"{tool}: 'mode' must be 'inscribed' or 'circumscribed' (got '{parsed.Mode}').");
        }

        var vertices = Guard(tool, () => ShapeMath.Polygon(
            center.X, center.Y, parsed.Sides, parsed.Radius, circumscribed: mode == "circumscribed", parsed.RotationDeg));

        return PolylineTools.CreatePolyline(vertices, closed: true, parsed.Layer, parsed.Color);
    }
}
