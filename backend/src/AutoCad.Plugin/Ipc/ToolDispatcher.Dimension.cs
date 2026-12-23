using System.Text.Json;
using AutoCad.Plugin.Tools;
using Shared.Geometry;
using Shared.Tools;

namespace AutoCad.Plugin.Ipc;

public static partial class ToolDispatcher
{
    private const int MaxDimensionTextLength = 200;

    private static CreateDimensionResult DispatchCreateDimension(JsonElement args)
    {
        const string tool = "create_dimension";
        var parsed = ParseArgs<CreateDimensionArgs>(args, tool);

        if (!DimensionTypes.TryParse(parsed.Type, out var type))
        {
            throw new InvalidOperationException(
                $"{tool}: 'type' must be one of {string.Join(", ", DimensionTypes.All)} (got '{parsed.Type}').");
        }

        // Each type takes its own arguments; one that does not belong is refused, not silently ignored (a model that sends 'offset' with a
        // radius dimension means something that will not happen).
        RejectUnused(tool, type, parsed);

        string? textOverride = null;
        if (parsed.TextOverride is not null)
        {
            if (string.IsNullOrWhiteSpace(parsed.TextOverride))
            {
                throw new InvalidOperationException(
                    $"{tool}: 'textOverride' is blank. Omit it to show the measured value, or use \"<>\" for the measured value inside other text.");
            }

            if (parsed.TextOverride.Length > MaxDimensionTextLength)
            {
                throw new InvalidOperationException(
                    $"{tool}: 'textOverride' is {parsed.TextOverride.Length} characters; at most {MaxDimensionTextLength}.");
            }

            textOverride = parsed.TextOverride;
        }

        if (parsed.TextHeight is { } textHeight && (!double.IsFinite(textHeight) || textHeight <= 0))
        {
            throw new InvalidOperationException($"{tool}: 'textHeight' must be a number greater than 0, or omitted to use the dimension style as it is.");
        }

        if (DimensionTypes.IsLinear(type))
        {
            var start = RequireFinitePoint2d(parsed.Start, tool, "start");
            var end = RequireFinitePoint2d(parsed.End, tool, "end");
            var layout = Guard(tool, () => DimensionMath.Linear(type, start.X, start.Y, end.X, end.Y, parsed.Offset));

            return DimensionTools.CreateDimension(new CreateDimensionRequest(
                type, layout, null, [start.X, start.Y], [end.X, end.Y], null, null, null, null,
                textOverride, parsed.TextHeight, parsed.Layer, parsed.Color));
        }

        if (type == DimensionTypes.Angular)
        {
            var vertex = RequireFinitePoint2d(parsed.Vertex, tool, "vertex");
            var start = RequireFinitePoint2d(parsed.Start, tool, "start");
            var end = RequireFinitePoint2d(parsed.End, tool, "end");
            var layout = Guard(tool, () => DimensionMath.Angular(vertex.X, vertex.Y, start.X, start.Y, end.X, end.Y, parsed.ArcRadius));

            return DimensionTools.CreateDimension(new CreateDimensionRequest(
                type, null, layout, [start.X, start.Y], [end.X, end.Y], [vertex.X, vertex.Y], null, null, null,
                textOverride, parsed.TextHeight, parsed.Layer, parsed.Color));
        }

        // Radius and diameter.
        if (string.IsNullOrWhiteSpace(parsed.Handle) || !HandleText.TryParse(parsed.Handle, out _))
        {
            throw new InvalidOperationException(
                $"{tool}: a {type} dimension needs 'handle': the hexadecimal handle of a circle or arc (look it up with list_entities first).");
        }

        if (parsed.AngleDeg is { } angle && !double.IsFinite(angle))
        {
            throw new InvalidOperationException($"{tool}: 'angleDeg' must be a finite number of degrees.");
        }

        if (parsed.LeaderLength is { } leader && (!double.IsFinite(leader) || leader <= 0))
        {
            throw new InvalidOperationException($"{tool}: 'leaderLength' must be a number greater than 0, or omitted for the default.");
        }

        return DimensionTools.CreateDimension(new CreateDimensionRequest(
            type, null, null, null, null, null, parsed.Handle.Trim(), parsed.AngleDeg, parsed.LeaderLength,
            textOverride, parsed.TextHeight, parsed.Layer, parsed.Color));
    }

    /// <summary>Refuses an argument that the chosen dimension type does not use, naming the types that do.</summary>
    private static void RejectUnused(string tool, string type, CreateDimensionArgs parsed)
    {
        var linear = DimensionTypes.IsLinear(type);
        var radial = DimensionTypes.IsRadial(type);
        var angular = type == DimensionTypes.Angular;

        void Reject(bool present, string name, string where)
        {
            if (present)
            {
                throw new InvalidOperationException($"{tool}: '{name}' is only for {where} dimensions, not {type}. Remove it.");
            }
        }

        Reject(parsed.Offset is not null && !linear, "offset", "horizontal, vertical and aligned");
        Reject(parsed.Handle is not null && !radial, "handle", "radius and diameter");
        Reject(parsed.AngleDeg is not null && !radial, "angleDeg", "radius and diameter");
        Reject(parsed.LeaderLength is not null && !radial, "leaderLength", "radius and diameter");
        Reject(parsed.Vertex is not null && !angular, "vertex", "angular");
        Reject(parsed.ArcRadius is not null && !angular, "arcRadius", "angular");
        Reject(parsed.Start is not null && radial, "start", "horizontal, vertical, aligned and angular");
        Reject(parsed.End is not null && radial, "end", "horizontal, vertical, aligned and angular");
    }
}
