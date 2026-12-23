using System.Text.Json;
using AutoCad.Plugin.Tools;
using Shared.Geometry;
using Shared.Tools;

namespace AutoCad.Plugin.Ipc;

public static partial class ToolDispatcher
{
    /// <summary>How long a hatch by point may take to start and finish; finding the area is over in well under a second.</summary>
    public const int HatchByPointTimeoutSeconds = 30;

    private static CreateHatchResult DispatchCreateHatch(JsonElement args)
    {
        var request = ParseCreateHatch(args);

        // Shapes given by handle are built right here. An area found from a point needs AutoCAD's command context, so the executor
        // is asked to run it there (nothing has been touched yet).
        return request.PointInside is null ? HatchTools.CreateHatch(request) : throw new HatchByPointRequiredException();
    }

    /// <summary>The same request as create_hatch with 'pointInside', as a plan for command context. Touches no AutoCAD types.</summary>
    public static HatchByPointPlan PrepareHatchByPoint(JsonElement args)
    {
        var request = ParseCreateHatch(args);
        return request.PointInside is null
            ? throw new InvalidOperationException("create_hatch: internal error: a hatch by point was prepared without a point.")
            : new HatchByPointPlan(request, TimeSpan.FromSeconds(HatchByPointTimeoutSeconds));
    }

    private static CreateHatchRequest ParseCreateHatch(JsonElement args)
    {
        const string tool = "create_hatch";
        var parsed = ParseArgs<CreateHatchArgs>(args, tool);

        var hasHandles = parsed.Handles is { Length: > 0 };
        if (hasHandles && parsed.PointInside is not null)
        {
            throw new InvalidOperationException($"{tool}: give either 'handles' (closed shapes to fill) or 'pointInside' (a point inside the area to fill), not both.");
        }

        if (!hasHandles && parsed.PointInside is null)
        {
            throw new InvalidOperationException(
                $"{tool}: give 'handles' (the closed shapes to fill, the outer shape first; look them up with list_entities) " +
                "or 'pointInside' ([x, y] of a point inside the area to fill).");
        }

        (double X, double Y)? point = null;
        var handles = new List<string>();
        if (parsed.PointInside is not null)
        {
            point = RequireFinitePoint2d(parsed.PointInside, tool, "pointInside");
        }
        else
        {
            if (parsed.Handles!.Length > HatchMath.MaxBoundaries)
            {
                throw new InvalidOperationException($"{tool}: 'handles' has {parsed.Handles.Length} shapes; at most {HatchMath.MaxBoundaries} per hatch.");
            }

            var seen = new HashSet<long>();
            foreach (var text in parsed.Handles)
            {
                if (!HandleText.TryParse(text, out var value))
                {
                    throw new InvalidOperationException($"{tool}: '{text}' is not a valid entity handle (expected hexadecimal such as 2DE).");
                }

                if (!seen.Add(value))
                {
                    throw new InvalidOperationException($"{tool}: handle {HandleText.Format(value)} is listed twice.");
                }

                handles.Add(text!.Trim());
            }
        }

        var pattern = Guard(tool, () => HatchMath.NormalizePattern(parsed.Pattern));

        if (parsed.Scale is { } scale && (!double.IsFinite(scale) || scale <= 0))
        {
            throw new InvalidOperationException($"{tool}: 'scale' must be a number greater than 0, or omitted to choose one from the shape's size.");
        }

        var angle = parsed.AngleDeg ?? 0.0;
        if (!double.IsFinite(angle))
        {
            throw new InvalidOperationException($"{tool}: 'angleDeg' must be a finite number of degrees.");
        }

        return new CreateHatchRequest(handles, pattern, parsed.Scale, angle, parsed.Layer, parsed.Color, point);
    }
}
