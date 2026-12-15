using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Shared.Tools;

namespace AutoCad.Plugin.Tools;

public static class LineTools
{
    public static CreateLineResult CreateLine(Point3d start, Point3d end, string? layer = null, int? color = null)
    {
        var added = EntityWriter.Append(() => new Line(start, end), layer, color);

        return new CreateLineResult(
            added.Handle,
            [start.X, start.Y, start.Z],
            [end.X, end.Y, end.Z],
            added.Layer);
    }
}
