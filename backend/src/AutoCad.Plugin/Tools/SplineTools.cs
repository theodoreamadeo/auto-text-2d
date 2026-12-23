using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Shared.Geometry;
using Shared.Tools;

namespace AutoCad.Plugin.Tools;

/// <summary>create_spline: a smooth curve through fit points.</summary>
public static class SplineTools
{
    private const int CubicDegree = 3;

    /// <summary>A curve this many times longer than the straight path through its points has looped or overshot, and is reported.</summary>
    private const double OvershootRatio = 3.0;

    public static CreateSplineResult CreateSpline(IReadOnlyList<(double X, double Y)> points, bool closed, string? layer, int? color)
    {
        const string tool = "create_spline";
        var chord = SplineMath.ChordLength(points, closed);

        var degree = 0;
        double? length = null;
        double[]? bbox = null;
        var start = new Point3d(points[0].X, points[0].Y, 0);
        var end = start;
        var notes = new List<string>();

        var added = EntityWriter.Append(
            () => Build(tool, points, closed),
            layer,
            color,
            (entity, _) =>
            {
                var spline = (Spline)entity;
                Verify(tool, spline, points, closed);

                degree = spline.Degree;
                start = spline.StartPoint;
                end = spline.EndPoint;

                var measured = spline.GetDistanceAtParameter(spline.EndParam);
                if (!double.IsFinite(measured) || measured < chord * (1 - 1e-6))
                {
                    throw new InvalidOperationException(
                        $"{tool}: AutoCAD built a curve of length {Num.Round(measured)}, shorter than the {Num.Round(chord)} of the straight path through " +
                        "the points, so it is not the curve that was asked for. Nothing was added.");
                }

                length = Num.R(measured);
                if (measured > OvershootRatio * chord)
                {
                    notes.Add(
                        $"The curve is {Num.Round(measured / chord)} times longer than the straight path through the points, so it loops or overshoots. " +
                        "Spread the points more evenly, or add points where the shape turns sharply, and redo it.");
                }

                bbox = EntityDescriber.TryGetBox(spline) is { } box ? Num.R(box.ToArray()) : null;
            });

        return new CreateSplineResult(
            added.Handle,
            points.Count,
            closed,
            degree,
            length,
            Num.Round([start.X, start.Y]),
            Num.Round([end.X, end.Y]),
            added.Layer,
            bbox,
            notes.Count > 0 ? string.Join(" ", notes) : null);
    }

    /// <summary>
    /// A cubic through the fit points, with centripetal (square-root chord) knot spacing: it overshoots less than plain chord spacing when the
    /// points are unevenly spaced, which hand-given coordinates usually are. Three points may not support a cubic, so that case falls back to degree 2.
    /// </summary>
    private static Spline Build(string tool, IReadOnlyList<(double X, double Y)> points, bool closed)
    {
        var fit = new Point3dCollection();
        foreach (var (x, y) in points)
        {
            fit.Add(new Point3d(x, y, 0));
        }

        try
        {
            return Make(fit, closed, CubicDegree);
        }
        catch (Autodesk.AutoCAD.Runtime.Exception) when (points.Count <= 3)
        {
            try
            {
                return Make(fit, closed, 2);
            }
            catch (Autodesk.AutoCAD.Runtime.Exception ex)
            {
                throw Refused(tool, ex);
            }
        }
        catch (Autodesk.AutoCAD.Runtime.Exception ex)
        {
            throw Refused(tool, ex);
        }
    }

    private static Spline Make(Point3dCollection fit, bool closed, int degree) => closed
        ? new Spline(fit, true, KnotParameterizationEnum.SqrtChord, degree, 0.0)
        : new Spline(fit, KnotParameterizationEnum.SqrtChord, degree, 0.0);

    private static InvalidOperationException Refused(string tool, Autodesk.AutoCAD.Runtime.Exception ex) =>
        new($"{tool}: AutoCAD could not build the spline ({ex.ErrorStatus}: {ex.Message}). Nothing was added.");

    /// <summary>
    /// The self-check that makes "passes exactly through your points" true: the curve must be closed when asked, keep the fit points, and run
    /// through every one of them. Anything else means the build did not do what it was meant to, so nothing is added.
    /// </summary>
    private static void Verify(string tool, Spline spline, IReadOnlyList<(double X, double Y)> points, bool closed)
    {
        if (spline.Closed != closed)
        {
            throw new InvalidOperationException(
                $"{tool}: AutoCAD made {(spline.Closed ? "a closed" : "an open")} spline where {(closed ? "a closed" : "an open")} one was asked for. Nothing was added.");
        }

        // A periodic fit spline may count the first point again at the end, so one more than given is accepted.
        if (!spline.HasFitData || spline.NumFitPoints < points.Count || spline.NumFitPoints > points.Count + 1)
        {
            throw new InvalidOperationException(
                $"{tool}: AutoCAD kept {(spline.HasFitData ? spline.NumFitPoints.ToString() : "no")} fit points of the {points.Count} given. Nothing was added.");
        }

        var minX = points.Min(p => p.X);
        var maxX = points.Max(p => p.X);
        var minY = points.Min(p => p.Y);
        var maxY = points.Max(p => p.Y);
        var tolerance = 1e-6 * Math.Max(1, Math.Max(maxX - minX, maxY - minY));

        for (var i = 0; i < points.Count; i++)
        {
            var wanted = new Point3d(points[i].X, points[i].Y, 0);
            var miss = spline.GetClosestPointTo(wanted, false).DistanceTo(wanted);
            if (!(miss <= tolerance))
            {
                throw new InvalidOperationException(
                    $"{tool}: the curve AutoCAD built misses point {i} ({Num.Round(points[i].X)}, {Num.Round(points[i].Y)}) by {Num.Round(miss)}. Nothing was added.");
            }
        }
    }
}
