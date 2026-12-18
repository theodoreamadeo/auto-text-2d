using System.Text.Json;
using AutoCad.Plugin.Tools;
using Shared.Geometry;
using Shared.Tools;

namespace AutoCad.Plugin.Ipc;

public static partial class ToolDispatcher
{
    private static ListEntitiesResult DispatchListEntities(JsonElement args)
    {
        const string tool = "list_entities";
        var parsed = ParseArgs<ListEntitiesArgs>(args, tool);

        // Unknown type names are rejected (with the allowed list) rather than silently matching nothing.
        HashSet<string>? types = null;
        if (parsed.Types is { Length: > 0 })
        {
            types = new HashSet<string>(StringComparer.Ordinal);
            foreach (var raw in parsed.Types)
            {
                var name = raw?.Trim().ToLowerInvariant();
                if (name is null || !EntityKinds.IsKnown(name))
                {
                    throw new InvalidOperationException(
                        $"{tool}: unknown type '{raw}'. Allowed types: {string.Join(", ", EntityKinds.All)}. " +
                        "Rectangles and polygons are 'polyline'.");
                }

                types.Add(name);
            }
        }

        Box? window = null;
        if (parsed.Window is not null)
        {
            if (parsed.Window.Length != 4 || !parsed.Window.All(double.IsFinite))
            {
                throw new InvalidOperationException(
                    $"{tool}: 'window' must be exactly four numbers [x1, y1, x2, y2] (two opposite corners).");
            }

            window = Box.FromCorners(parsed.Window[0], parsed.Window[1], parsed.Window[2], parsed.Window[3]);
        }

        var mode = string.IsNullOrWhiteSpace(parsed.WindowMode) ? "inside" : parsed.WindowMode.Trim().ToLowerInvariant();
        if (mode is not ("inside" or "crossing"))
        {
            throw new InvalidOperationException(
                $"{tool}: 'windowMode' must be 'inside' or 'crossing' (got '{parsed.WindowMode}').");
        }

        // An over-large limit is clamped, not an error: the result reports truncation anyway.
        var limit = Math.Clamp(parsed.Limit ?? QueryTools.DefaultLimit, 1, QueryTools.MaxLimit);
        var layer = string.IsNullOrWhiteSpace(parsed.Layer) ? null : parsed.Layer.Trim();

        return QueryTools.ListEntities(new ListFilter(types, layer, window, mode == "crossing", parsed.NewestFirst, limit));
    }

    private static GetEntitiesResult DispatchGetEntities(JsonElement args)
    {
        const string tool = "get_entities";
        var parsed = ParseArgs<GetEntitiesArgs>(args, tool);

        if (parsed.Handles is null || parsed.Handles.Length == 0)
        {
            throw new InvalidOperationException($"{tool}: 'handles' needs at least one entity handle.");
        }

        if (parsed.Handles.Length > QueryTools.MaxHandlesPerCall)
        {
            throw new InvalidOperationException(
                $"{tool}: at most {QueryTools.MaxHandlesPerCall} handles per call (got {parsed.Handles.Length}); split the request.");
        }

        return QueryTools.GetEntities(parsed.Handles);
    }
}
