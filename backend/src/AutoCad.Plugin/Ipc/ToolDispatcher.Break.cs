using System.Text.Json;
using Shared.Tools;

namespace AutoCad.Plugin.Ipc;

/// <summary>Validation of break_entity.</summary>
public static partial class ToolDispatcher
{
    /// <summary>How long a scripted break may take to start and finish; the command itself is over in well under a second.</summary>
    public const int ScriptedBreakTimeoutSeconds = 30;

    /// <summary>
    /// Validates a break_entity request into a plan for AutoCAD's own BREAK, which needs command context (so, like the other scripted
    /// edits, it runs through the executor's interactive path). Touches no AutoCAD types, so it is safe on any thread. Whether the
    /// points make sense for the entity (a closed shape needs two, a point must be on it) is checked against the entity itself.
    /// </summary>
    public static BreakEntityPlan PrepareBreak(JsonElement args)
    {
        const string tool = "break_entity";
        var parsed = ParseArgs<BreakEntityArgs>(args, tool);

        var handle = RequireOneHandle(tool, parsed.Handle);
        var first = RequireFinitePoint2d(parsed.FirstPoint, tool, "firstPoint");
        (double X, double Y)? second = parsed.SecondPoint is null ? null : RequireFinitePoint2d(parsed.SecondPoint, tool, "secondPoint");

        return new BreakEntityPlan(handle, first, second, TimeSpan.FromSeconds(ScriptedBreakTimeoutSeconds));
    }
}
