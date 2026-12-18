using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Shared.Geometry;
using Shared.Tools;

namespace AutoCad.Plugin.Tools;

public static class CircleTools
{
    public static CreateCircleResult CreateCircle(Point3d center, double radius, string? layer = null, int? color = null)
    {
        var added = EntityWriter.Append(() => new Circle(center, Vector3d.ZAxis, radius), layer, color);

        return new CreateCircleResult(
            added.Handle,
            Num.Round([center.X, center.Y, center.Z]),
            Num.Round(radius),
            added.Layer);
    }
}
