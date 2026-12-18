using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Shared.Geometry;
using Shared.Tools;

namespace AutoCad.Plugin.Tools;

/// <summary>
/// Creates lightweight polylines. Also the engine behind create_rectangle and create_polygon,
/// which are just closed polylines with computed vertices.
/// </summary>
public static class PolylineTools
{
    public static CreatePolylineResult CreatePolyline(
        IReadOnlyList<Vertex2> vertices, bool closed, string? layer = null, int? color = null)
    {
        var added = EntityWriter.Append(() => Build(vertices, closed), layer, color);

        return new CreatePolylineResult(
            added.Handle,
            vertices.Select(v => Num.Round(new double[] { v.X, v.Y, 0 })).ToArray(),
            closed,
            added.Layer);
    }

    private static Polyline Build(IReadOnlyList<Vertex2> vertices, bool closed)
    {
        var polyline = new Polyline();
        for (var i = 0; i < vertices.Count; i++)
        {
            var v = vertices[i];
            polyline.AddVertexAt(i, new Point2d(v.X, v.Y), v.Bulge, 0, 0);
        }

        polyline.Closed = closed;
        return polyline;
    }
}
