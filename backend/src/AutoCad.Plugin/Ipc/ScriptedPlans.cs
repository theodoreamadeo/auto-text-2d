using Shared.Ipc;

namespace AutoCad.Plugin.Ipc;

/// <summary>
/// A request for an edit that AutoCAD's own command performs on the user's behalf, with no clicks (extend, and later fillet, chamfer,
/// break). It changes the drawing all-or-nothing, so "busy" and "timeout" are ordinary tool ERRORS, and nothing changed: the same
/// contract as trim_entity (see <see cref="TrimEntityPlan"/>).
/// </summary>
/// <param name="Tool">The tool's name, for messages.</param>
/// <param name="CommandName">The AutoCAD command, for messages (EXTEND).</param>
/// <param name="Timeout">How long to wait for AutoCAD to start and finish; the command itself takes well under a second.</param>
public abstract record ScriptedEditPlan(string Tool, string CommandName, TimeSpan Timeout) : IInteractivePlan
{
    public ToolCallResponse Refused(string status, string message) => ToolCallResponse.Fail(
        $"{Tool}: AutoCAD cannot run {CommandName} right now ({message}) Nothing was changed. Try again once AutoCAD is idle, " +
        "or ask the user to finish or cancel what they are doing.");

    public ToolCallResponse TimedOut(object? lateResult, TimeSpan waited) => ToolCallResponse.Fail(
        $"{Tool}: AutoCAD did not finish {CommandName} within {waited.TotalSeconds:0} seconds, so it was cancelled. " +
        "Check the drawing with get_entities before retrying, so the edit is not applied twice.");
}

/// <summary>A validated extend_entity request.</summary>
/// <param name="Handle">The entity to extend.</param>
/// <param name="ExtendEnd">true = lengthen the entity's end point, false = its start point.</param>
/// <param name="BoundaryHandles">The curves to extend up to; null = every other visible curve in the drawing.</param>
/// <param name="Timeout">How long to wait for AutoCAD to start and finish.</param>
public sealed record ExtendEntityPlan(
    string Handle, bool ExtendEnd, IReadOnlyList<string>? BoundaryHandles, TimeSpan Timeout)
    : ScriptedEditPlan("extend_entity", "EXTEND", Timeout);
