using System.Text.Json;
using AutoCad.Plugin.Tools;
using Shared.Tools;

namespace AutoCad.Plugin.Ipc;

public static partial class ToolDispatcher
{
    private static readonly string[] TransformOps = ["move", "copy", "rotate", "scale", "mirror"];

    private static EraseEntitiesResult DispatchEraseEntities(JsonElement args)
    {
        const string tool = "erase_entities";
        var parsed = ParseArgs<EraseEntitiesArgs>(args, tool);

        return ModifyTools.Erase(RequireHandles(parsed.Handles, tool));
    }

    private static TransformEntitiesResult DispatchTransformEntities(JsonElement args)
    {
        const string tool = "transform_entities";
        var parsed = ParseArgs<TransformEntitiesArgs>(args, tool);

        var handles = RequireHandles(parsed.Handles, tool);
        var op = parsed.Op?.Trim().ToLowerInvariant();

        (double X, double Y)? displacement = null;
        (double X, double Y)? basePoint = null;
        (double X, double Y)? mirrorStart = null;
        (double X, double Y)? mirrorEnd = null;
        var count = 1;
        double angleDeg = 0;
        double factor = 1;

        switch (op)
        {
            case "move":
                displacement = RequireDisplacement(parsed.Displacement, tool, op);
                break;

            case "copy":
                displacement = RequireDisplacement(parsed.Displacement, tool, op);
                count = parsed.Count ?? 1;
                if (count < 1 || count > ModifyTools.MaxCount)
                {
                    throw new InvalidOperationException($"{tool}: 'count' must be between 1 and {ModifyTools.MaxCount} (got {count}).");
                }

                if ((long)handles.Count * count > ModifyTools.MaxCopiesPerCall)
                {
                    throw new InvalidOperationException(
                        $"{tool}: {handles.Count} entities x {count} copies = {(long)handles.Count * count} new entities; " +
                        $"at most {ModifyTools.MaxCopiesPerCall} per call.");
                }

                break;

            case "rotate":
                if (parsed.AngleDeg is not { } angle || !double.IsFinite(angle))
                {
                    throw new InvalidOperationException($"{tool}: op 'rotate' requires 'angleDeg' (counter-clockwise degrees).");
                }

                angleDeg = angle;
                basePoint = parsed.BasePoint is null ? null : RequireFinitePoint2d(parsed.BasePoint, tool, "basePoint");
                break;

            case "scale":
                if (parsed.Factor is not { } f || !double.IsFinite(f) || f <= 0)
                {
                    throw new InvalidOperationException($"{tool}: op 'scale' requires 'factor' to be a number greater than 0.");
                }

                factor = f;
                basePoint = parsed.BasePoint is null ? null : RequireFinitePoint2d(parsed.BasePoint, tool, "basePoint");
                break;

            case "mirror":
                mirrorStart = RequireFinitePoint2d(parsed.MirrorLineStart, tool, "mirrorLineStart");
                mirrorEnd = RequireFinitePoint2d(parsed.MirrorLineEnd, tool, "mirrorLineEnd");
                if (Math.Abs(mirrorStart.Value.X - mirrorEnd.Value.X) < 1e-9 &&
                    Math.Abs(mirrorStart.Value.Y - mirrorEnd.Value.Y) < 1e-9)
                {
                    throw new InvalidOperationException($"{tool}: 'mirrorLineStart' and 'mirrorLineEnd' must be two different points.");
                }

                break;

            default:
                throw new InvalidOperationException(
                    $"{tool}: 'op' must be one of {string.Join(", ", TransformOps)} (got '{parsed.Op}').");
        }

        return ModifyTools.Transform(new TransformRequest(
            handles, op!, displacement, count, angleDeg, factor, basePoint, mirrorStart, mirrorEnd, parsed.KeepOriginal));
    }

    private static OffsetEntityResult DispatchOffsetEntity(JsonElement args)
    {
        const string tool = "offset_entity";
        var parsed = ParseArgs<OffsetEntityArgs>(args, tool);

        if (string.IsNullOrWhiteSpace(parsed.Handle))
        {
            throw new InvalidOperationException($"{tool}: 'handle' is required.");
        }

        if (!double.IsFinite(parsed.Distance) || parsed.Distance <= 0)
        {
            throw new InvalidOperationException($"{tool}: 'distance' must be a number greater than 0.");
        }

        var side = RequireFinitePoint2d(parsed.SidePoint, tool, "sidePoint");
        return ModifyTools.Offset(parsed.Handle.Trim(), parsed.Distance, side.X, side.Y);
    }

    /// <summary>How long a scripted native trim may take to start and finish; the command itself is over in well under a second.</summary>
    public const int ScriptedTrimTimeoutSeconds = 30;

    private static TrimEntityResult DispatchTrimEntity(JsonElement args)
    {
        var (handle, pick, boundaries) = ParseTrimEntity(args);
        return ModifyTools.Trim(handle, pick.X, pick.Y, boundaries);
    }

    /// <summary>
    /// The same request as trim_entity, as a plan for AutoCAD's own TRIM. Used when our own engine says it cannot trim the shape.
    /// Touches no AutoCAD types, so it is safe on any thread.
    /// </summary>
    public static TrimEntityPlan PrepareScriptedTrim(JsonElement args)
    {
        var (handle, pick, boundaries) = ParseTrimEntity(args);
        return new TrimEntityPlan(handle, pick.X, pick.Y, boundaries, TimeSpan.FromSeconds(ScriptedTrimTimeoutSeconds));
    }

    private static (string Handle, (double X, double Y) Pick, List<string>? Boundaries) ParseTrimEntity(JsonElement args)
    {
        const string tool = "trim_entity";
        var parsed = ParseArgs<TrimEntityArgs>(args, tool);

        if (string.IsNullOrWhiteSpace(parsed.Handle))
        {
            throw new InvalidOperationException($"{tool}: 'handle' is required.");
        }

        var pick = RequireFinitePoint2d(parsed.PickPoint, tool, "pickPoint");

        // Omitted means "trim against every other visible curve"; an EMPTY list would silently mean the same, which is
        // not what a model that wrote [] intended, so it is refused.
        List<string>? boundaries = null;
        if (parsed.BoundaryHandles is not null)
        {
            if (parsed.BoundaryHandles.Length == 0)
            {
                throw new InvalidOperationException(
                    $"{tool}: 'boundaryHandles' is empty. List at least one boundary handle, or omit it to trim against every other curve.");
            }

            boundaries = RequireHandles(parsed.BoundaryHandles, tool, "boundaryHandles");
        }

        return (parsed.Handle.Trim(), pick, boundaries);
    }

    /// <summary>How long a scripted extend may take to start and finish; the command itself is over in well under a second.</summary>
    public const int ScriptedExtendTimeoutSeconds = 30;

    /// <summary>
    /// Validates an extend_entity request into a plan for AutoCAD's own EXTEND, which needs command context (so, like the interactive
    /// tools, it runs through the executor's interactive path). Touches no AutoCAD types, so it is safe on any thread.
    /// </summary>
    public static ExtendEntityPlan PrepareExtend(JsonElement args)
    {
        const string tool = "extend_entity";
        var parsed = ParseArgs<ExtendEntityArgs>(args, tool);

        if (string.IsNullOrWhiteSpace(parsed.Handle))
        {
            throw new InvalidOperationException($"{tool}: 'handle' is required.");
        }

        var end = parsed.End?.Trim().ToLowerInvariant();
        if (end is not ("start" or "end"))
        {
            throw new InvalidOperationException(
                $"{tool}: 'end' must be 'start' or 'end' (the entity's own start or end point, as get_entities reports them); got '{parsed.End}'.");
        }

        // Omitted means "extend up to any other visible curve"; an EMPTY list would silently mean the same, which is not what a
        // model that wrote [] intended, so it is refused (the same rule as trim_entity).
        List<string>? boundaries = null;
        if (parsed.BoundaryHandles is not null)
        {
            if (parsed.BoundaryHandles.Length == 0)
            {
                throw new InvalidOperationException(
                    $"{tool}: 'boundaryHandles' is empty. List at least one boundary handle, or omit it to extend up to any other curve.");
            }

            boundaries = RequireHandles(parsed.BoundaryHandles, tool, "boundaryHandles");
        }

        return new ExtendEntityPlan(parsed.Handle.Trim(), end == "end", boundaries, TimeSpan.FromSeconds(ScriptedExtendTimeoutSeconds));
    }

    // ------------------------------------------------------------------ shared validation

    /// <summary>1 to <see cref="ModifyTools.MaxHandles"/> non-blank handles, trimmed. Hex validity is checked later by the resolver.</summary>
    private static List<string> RequireHandles(string[]? handles, string tool, string argName = "handles")
    {
        if (handles is null || handles.Length == 0)
        {
            throw new InvalidOperationException($"{tool}: '{argName}' needs at least one entity handle.");
        }

        if (handles.Length > ModifyTools.MaxHandles)
        {
            throw new InvalidOperationException(
                $"{tool}: at most {ModifyTools.MaxHandles} {argName} per call (got {handles.Length}).");
        }

        var result = new List<string>(handles.Length);
        for (var i = 0; i < handles.Length; i++)
        {
            if (string.IsNullOrWhiteSpace(handles[i]))
            {
                throw new InvalidOperationException($"{tool}: handle number {i + 1} is blank.");
            }

            result.Add(handles[i].Trim());
        }

        return result;
    }

    private static (double X, double Y) RequireFinitePoint2d(double[]? value, string tool, string name)
    {
        var point = RequirePoint2d(value, tool, name);
        if (!double.IsFinite(point.X) || !double.IsFinite(point.Y))
        {
            throw new InvalidOperationException($"{tool}: '{name}' must be finite numbers.");
        }

        return point;
    }

    private static (double X, double Y) RequireDisplacement(double[]? value, string tool, string op)
    {
        if (value is null)
        {
            throw new InvalidOperationException($"{tool}: op '{op}' requires 'displacement' as [dx, dy].");
        }

        var d = RequireFinitePoint2d(value, tool, "displacement");
        if (Math.Abs(d.X) < 1e-12 && Math.Abs(d.Y) < 1e-12)
        {
            throw new InvalidOperationException($"{tool}: 'displacement' is [0, 0], so nothing would change.");
        }

        return d;
    }
}
