using AutoCad.Plugin.Tools;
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

/// <summary>A validated fillet_entities request: round the corner between two entities (or two segments of one polyline).</summary>
/// <param name="First">Handle of the first entity.</param>
/// <param name="Second">Handle of the second entity; the same as <paramref name="First"/> for two segments of one polyline.</param>
/// <param name="Radius">Fillet radius, 0 or more.</param>
/// <param name="FirstPoint">World [x, y] on the part of the first entity to keep; null = the middle of the entity.</param>
/// <param name="SecondPoint">World [x, y] on the part of the second entity to keep; null = the middle of the entity.</param>
/// <param name="Trim">true = both entities are trimmed or extended to the arc.</param>
/// <param name="Timeout">How long to wait for AutoCAD to start and finish.</param>
public sealed record FilletEntitiesPlan(
    string First, string Second, double Radius, (double X, double Y)? FirstPoint, (double X, double Y)? SecondPoint, bool Trim, TimeSpan Timeout)
    : ScriptedEditPlan("fillet_entities", "FILLET", Timeout);

/// <summary>A validated fillet_polyline request: round every corner of one polyline.</summary>
public sealed record FilletPolylinePlan(string Handle, double Radius, TimeSpan Timeout)
    : ScriptedEditPlan("fillet_polyline", "FILLET", Timeout);

/// <summary>A validated chamfer_entities request: bevel the corner between two entities (or two segments of one polyline).</summary>
/// <param name="Distance1">How far back along the first entity the chamfer starts.</param>
/// <param name="Distance2">How far back along the second entity (already defaulted to <paramref name="Distance1"/> when omitted).</param>
public sealed record ChamferEntitiesPlan(
    string First, string Second, double Distance1, double Distance2, (double X, double Y)? FirstPoint, (double X, double Y)? SecondPoint, bool Trim, TimeSpan Timeout)
    : ScriptedEditPlan("chamfer_entities", "CHAMFER", Timeout);

/// <summary>A validated chamfer_polyline request: bevel every corner of one polyline.</summary>
public sealed record ChamferPolylinePlan(string Handle, double Distance1, double Distance2, TimeSpan Timeout)
    : ScriptedEditPlan("chamfer_polyline", "CHAMFER", Timeout);

/// <summary>A validated break_entity request: remove the part of one entity between two points, or split it at one point.</summary>
/// <param name="Handle">The line, arc, circle or lightweight polyline to break.</param>
/// <param name="FirstPoint">World [x, y] where the break starts.</param>
/// <param name="SecondPoint">World [x, y] where it ends; null = split at <paramref name="FirstPoint"/>, no gap.</param>
/// <param name="Timeout">How long to wait for AutoCAD to start and finish.</param>
public sealed record BreakEntityPlan(string Handle, (double X, double Y) FirstPoint, (double X, double Y)? SecondPoint, TimeSpan Timeout)
    : ScriptedEditPlan("break_entity", "BREAK", Timeout);

/// <summary>A validated extend_entity request.</summary>
/// <param name="Handle">The entity to extend.</param>
/// <param name="ExtendEnd">true = lengthen the entity's end point, false = its start point.</param>
/// <param name="BoundaryHandles">The curves to extend up to; null = every other visible curve in the drawing.</param>
/// <param name="Timeout">How long to wait for AutoCAD to start and finish.</param>
public sealed record ExtendEntityPlan(
    string Handle, bool ExtendEnd, IReadOnlyList<string>? BoundaryHandles, TimeSpan Timeout)
    : ScriptedEditPlan("extend_entity", "EXTEND", Timeout);

/// <summary>
/// A validated create_hatch request that names a point instead of shapes: AutoCAD finds the closed area around the point (Editor.TraceBoundary,
/// which needs command context) and the hatch is built from it. All-or-nothing like the other scripted edits, so "busy" and "timeout" are errors.
/// </summary>
/// <param name="Request">The request; its <c>PointInside</c> is set.</param>
/// <param name="Timeout">How long to wait for AutoCAD to start and finish.</param>
public sealed record HatchByPointPlan(CreateHatchRequest Request, TimeSpan Timeout)
    : ScriptedEditPlan("create_hatch", "the area search", Timeout);
