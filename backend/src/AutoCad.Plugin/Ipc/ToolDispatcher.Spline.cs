using System.Text.Json;
using AutoCad.Plugin.Tools;
using Shared.Geometry;
using Shared.Tools;

namespace AutoCad.Plugin.Ipc;

public static partial class ToolDispatcher
{
    private static CreateSplineResult DispatchCreateSpline(JsonElement args)
    {
        const string tool = "create_spline";
        var parsed = ParseArgs<CreateSplineArgs>(args, tool);

        if (parsed.Points is null)
        {
            throw new InvalidOperationException($"{tool}: 'points' is required: the points the curve passes through, as [[x, y], [x, y], ...].");
        }

        if (parsed.Points.Length > SplineMath.MaxPoints)
        {
            throw new InvalidOperationException($"{tool}: 'points' has {parsed.Points.Length} points; at most {SplineMath.MaxPoints}.");
        }

        // A spline here is planar, so only X and Y are used (Z stays 0), as for polylines.
        var points = new List<(double X, double Y)>(parsed.Points.Length);
        for (var i = 0; i < parsed.Points.Length; i++)
        {
            var point = parsed.Points[i];
            if (point is null || point.Length < 2)
            {
                throw new InvalidOperationException($"{tool}: point {i} needs at least [x, y].");
            }

            points.Add((point[0], point[1]));
        }

        Guard(tool, () =>
        {
            SplineMath.Validate(points, parsed.Closed);
            return 0;
        });

        return SplineTools.CreateSpline(points, parsed.Closed, parsed.Layer, parsed.Color);
    }
}
