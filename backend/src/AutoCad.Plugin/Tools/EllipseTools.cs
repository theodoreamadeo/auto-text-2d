using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Shared.Geometry;
using Shared.Tools;

namespace AutoCad.Plugin.Tools;

public static class EllipseTools
{
    /// <summary>Creates an ellipse (or elliptical arc) in the XY plane at elevation 0.</summary>
    public static CreateEllipseResult CreateEllipse(double centerX, double centerY, EllipseSpec spec, string? layer = null, int? color = null)
    {
        var center = new Point3d(centerX, centerY, 0);
        var majorAxis = new Vector3d(
            spec.MajorRadius * Math.Cos(spec.MajorAxisAngleRad),
            spec.MajorRadius * Math.Sin(spec.MajorAxisAngleRad),
            0);

        var added = EntityWriter.Append(
            () => new Ellipse(center, Vector3d.ZAxis, majorAxis, spec.RadiusRatio, spec.StartAngleRad, spec.EndAngleRad),
            layer,
            color);

        return new CreateEllipseResult(
            added.Handle,
            Num.Round([centerX, centerY]),
            Num.Round(spec.MajorRadius),
            Num.Round(spec.MinorRadius),
            Num.Round(ShapeMath.RadToDeg(spec.MajorAxisAngleRad)),
            added.Layer);
    }
}
