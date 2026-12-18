using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Shared.Geometry;
using Shared.Tools;

namespace AutoCad.Plugin.Tools;

public static class ArcTools
{
    /// <summary>Creates an arc in the XY plane (elevation 0). Angles in <paramref name="spec"/> are radians, counter-clockwise.</summary>
    public static CreateArcResult CreateArc(ArcSpec spec, string? layer = null, int? color = null)
    {
        var center = new Point3d(spec.CenterX, spec.CenterY, 0);
        var added = EntityWriter.Append(
            () => new Arc(center, Vector3d.ZAxis, spec.Radius, spec.StartAngleRad, spec.EndAngleRad),
            layer,
            color);

        return new CreateArcResult(
            added.Handle,
            Num.Round([spec.CenterX, spec.CenterY]),
            Num.Round(spec.Radius),
            Num.Round(ShapeMath.RadToDeg(spec.StartAngleRad)),
            Num.Round(ShapeMath.RadToDeg(spec.EndAngleRad)),
            PointOnCircle(spec, spec.StartAngleRad),
            PointOnCircle(spec, spec.EndAngleRad),
            added.Layer);
    }

    private static double[] PointOnCircle(ArcSpec spec, double angleRad) => Num.Round(
    [
        spec.CenterX + spec.Radius * Math.Cos(angleRad),
        spec.CenterY + spec.Radius * Math.Sin(angleRad),
    ]);
}
