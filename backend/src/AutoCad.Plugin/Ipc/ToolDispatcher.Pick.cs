using System.Text.Json;
using System.Text.RegularExpressions;
using Shared.Commands;
using Shared.Geometry;
using Shared.Tools;

namespace AutoCad.Plugin.Ipc;

public static partial class ToolDispatcher
{
    public const int DefaultPickTimeoutSeconds = 120;
    public const int MinPickTimeoutSeconds = 5;
    public const int MaxPickTimeoutSeconds = 300;
    public const int MaxPickPromptLength = 200;

    /// <summary>
    /// Tools that wait for the user, and tools that drive an AutoCAD command themselves (extend_entity). Both need AutoCAD's command
    /// context, so they cannot go through <see cref="Dispatch"/> (which holds AutoCAD's UI thread for the whole call); the executor
    /// runs them through its interactive path instead.
    /// </summary>
    public static bool IsInteractive(string tool) =>
        tool is "pick_from_drawing" or "trim_interactive" or "extend_entity"
            or "fillet_entities" or "fillet_polyline" or "chamfer_entities" or "chamfer_polyline" or "break_entity";

    public const int DefaultTrimTimeoutSeconds = 300;
    public const int MinTrimTimeoutSeconds = 30;
    public const int MaxTrimTimeoutSeconds = 900;

    /// <summary>Validates an interactive request of either kind. Touches no AutoCAD types, so it is safe on any thread.</summary>
    public static IInteractivePlan PrepareInteractive(string tool, JsonElement args) => tool switch
    {
        "pick_from_drawing" => PreparePick(args),
        "trim_interactive" => PrepareTrimInteractive(args),
        "extend_entity" => PrepareExtend(args),
        "fillet_entities" => PrepareFillet(args),
        "fillet_polyline" => PrepareFilletPolyline(args),
        "chamfer_entities" => PrepareChamfer(args),
        "chamfer_polyline" => PrepareChamferPolyline(args),
        "break_entity" => PrepareBreak(args),
        _ => throw new InvalidOperationException($"'{tool}' is not an interactive tool."),
    };

    /// <summary>Validates a trim_interactive request.</summary>
    public static TrimPlan PrepareTrimInteractive(JsonElement args)
    {
        const string tool = "trim_interactive";
        var parsed = ParseArgs<TrimInteractiveArgs>(args, tool);

        // Which command the user drives; omitted means TRIM, as it always did.
        var command = string.IsNullOrWhiteSpace(parsed.Command) ? InteractiveCommands.Trim : parsed.Command.Trim().ToLowerInvariant();
        if (!InteractiveCommands.IsKnown(command))
        {
            throw new InvalidOperationException(
                $"{tool}: 'command' must be one of {string.Join(", ", InteractiveCommands.Names)} (got '{parsed.Command}').");
        }

        // The message shown on AutoCAD's command line: one line, and a sensible default when Claude gives none.
        var prompt = string.IsNullOrWhiteSpace(parsed.Prompt)
            ? InteractiveCommands.DefaultPrompt(command)
            : Regex.Replace(parsed.Prompt, @"\s+", " ").Trim();
        if (prompt.Length > MaxPickPromptLength)
        {
            throw new InvalidOperationException(
                $"{tool}: 'prompt' is {prompt.Length} characters; keep it under {MaxPickPromptLength}.");
        }

        // Omitted means "trim against every visible curve"; an EMPTY list would silently mean the same, which is not what a
        // model that wrote [] intended, so it is refused (the same rule as trim_entity).
        List<string>? boundaries = null;
        if (parsed.BoundaryHandles is not null)
        {
            if (command is not (InteractiveCommands.Trim or InteractiveCommands.Extend))
            {
                throw new InvalidOperationException(
                    $"{tool}: 'boundaryHandles' only applies to the commands 'trim' and 'extend' (this is '{command}'). Leave it out.");
            }

            if (parsed.BoundaryHandles.Length == 0)
            {
                throw new InvalidOperationException(
                    $"{tool}: 'boundaryHandles' is empty. List at least one boundary handle, or omit it to " +
                    (command == InteractiveCommands.Trim ? "trim against every visible curve." : "use every visible curve."));
            }

            boundaries = RequireHandles(parsed.BoundaryHandles, tool, "boundaryHandles");
        }

        // The numbers a fillet or chamfer needs. The user cannot type them, so they are required (a fillet that silently used
        // whatever radius was last set would be wrong), and they are refused where they do not apply instead of being ignored.
        double? radius = null;
        double? distance1 = null;
        double? distance2 = null;

        if (command is InteractiveCommands.Fillet or InteractiveCommands.FilletPolyline)
        {
            radius = RequireNonNegative(tool, "radius", parsed.Radius, "the user cannot type it, so give the radius to round with");
            if (command == InteractiveCommands.FilletPolyline && radius <= 0)
            {
                throw new InvalidOperationException($"{tool}: 'radius' must be greater than 0 to round the corners of a polyline.");
            }
        }
        else if (parsed.Radius is not null)
        {
            throw new InvalidOperationException($"{tool}: 'radius' only applies to the commands 'fillet' and 'fillet_polyline' (this is '{command}'). Leave it out.");
        }

        if (command is InteractiveCommands.Chamfer or InteractiveCommands.ChamferPolyline)
        {
            distance1 = RequireNonNegative(tool, "distance1", parsed.Distance1, "the user cannot type it, so give the first chamfer distance");
            distance2 = parsed.Distance2 is null ? distance1 : RequireNonNegative(tool, "distance2", parsed.Distance2, "omit it to use distance1");
            if (command == InteractiveCommands.ChamferPolyline && (distance1 <= 0 || distance2 <= 0))
            {
                throw new InvalidOperationException(
                    $"{tool}: 'distance1' and 'distance2' must both be greater than 0 to chamfer the corners of a polyline (got {distance1} and {distance2}).");
            }
        }
        else if (parsed.Distance1 is not null || parsed.Distance2 is not null)
        {
            throw new InvalidOperationException($"{tool}: 'distance1' and 'distance2' only apply to the commands 'chamfer' and 'chamfer_polyline' (this is '{command}'). Leave them out.");
        }

        // Out of range is clamped, not refused: the intent (give the user a while) is clear.
        var seconds = Math.Clamp(parsed.TimeoutSeconds ?? DefaultTrimTimeoutSeconds, MinTrimTimeoutSeconds, MaxTrimTimeoutSeconds);

        return new TrimPlan(prompt, boundaries, TimeSpan.FromSeconds(seconds), command, radius, distance1, distance2);
    }

    /// <summary>Validates a pick_from_drawing request. Touches no AutoCAD types, so it is safe to run on any thread.</summary>
    public static PickPlan PreparePick(JsonElement args)
    {
        const string tool = "pick_from_drawing";
        var parsed = ParseArgs<PickFromDrawingArgs>(args, tool);

        var mode = parsed.Mode?.Trim().ToLowerInvariant();
        if (mode is not ("point" or "entity" or "entities"))
        {
            throw new InvalidOperationException($"{tool}: 'mode' must be 'point', 'entity' or 'entities' (got '{parsed.Mode}').");
        }

        // Which kinds of object may be picked. Unknown names are refused (with the allowed list) rather than silently
        // matching nothing, and it means nothing in point mode, where no object is involved.
        HashSet<string>? allowedTypes = null;
        if (mode != "point" && parsed.AllowedTypes is { Length: > 0 })
        {
            allowedTypes = new HashSet<string>(StringComparer.Ordinal);
            foreach (var raw in parsed.AllowedTypes)
            {
                var name = raw?.Trim().ToLowerInvariant();
                if (name is null || !EntityKinds.IsKnown(name))
                {
                    throw new InvalidOperationException(
                        $"{tool}: unknown type '{raw}' in 'allowedTypes'. Allowed types: {string.Join(", ", EntityKinds.All)}. " +
                        "Rectangles and polygons are 'polyline'.");
                }

                allowedTypes.Add(name);
            }
        }

        if (string.IsNullOrWhiteSpace(parsed.Prompt))
        {
            throw new InvalidOperationException(
                $"{tool}: 'prompt' is required: the message shown to the user in AutoCAD, e.g. \"Click where the new circle should go\".");
        }

        // One line: the prompt goes on AutoCAD's command line and in the terminal.
        var prompt = Regex.Replace(parsed.Prompt, @"\s+", " ").Trim();
        if (prompt.Length > MaxPickPromptLength)
        {
            throw new InvalidOperationException(
                $"{tool}: 'prompt' is {prompt.Length} characters; keep it under {MaxPickPromptLength}.");
        }

        // An out-of-range timeout is clamped rather than refused: the model's intent (wait a while) is clear.
        var seconds = Math.Clamp(parsed.TimeoutSeconds ?? DefaultPickTimeoutSeconds, MinPickTimeoutSeconds, MaxPickTimeoutSeconds);

        return new PickPlan(mode, prompt, TimeSpan.FromSeconds(seconds), allowedTypes);
    }
}
