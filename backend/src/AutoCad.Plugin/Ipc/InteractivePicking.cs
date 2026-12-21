using Shared.Ipc;
using Shared.Tools;

namespace AutoCad.Plugin.Ipc;

/// <summary>
/// A request that has to run in AutoCAD's command context: it makes AutoCAD wait for a person (a click, or a whole trimming
/// session) or drives a command itself. Each kind knows the shape of its own answers, so the executor can reply "busy" or
/// "timeout" the way that tool's callers expect: a result record for tools that talk to the user, an error for tools that
/// change the drawing all-or-nothing.
/// </summary>
public interface IInteractivePlan
{
    /// <summary>How long to wait for the person (or for the command to finish) before abandoning it.</summary>
    TimeSpan Timeout { get; }

    /// <summary>The reply when AutoCAD could not start (e.g. status "busy"), in this tool's shape.</summary>
    ToolCallResponse Refused(string status, string message);

    /// <summary>
    /// The reply when the wait ran out. <paramref name="lateResult"/> is whatever the host reported after being asked to cancel,
    /// if it answered in time; a trim session uses it to still list the cuts that were made.
    /// </summary>
    ToolCallResponse TimedOut(object? lateResult, TimeSpan waited);
}

/// <summary>A validated pick request (the dispatcher has already checked every field).</summary>
/// <param name="Mode">"point", "entity" or "entities".</param>
/// <param name="Prompt">Single-line message shown to the user in AutoCAD.</param>
/// <param name="Timeout">How long to wait for the user before abandoning the prompt.</param>
/// <param name="AllowedTypes">entity/entities modes: the <c>EntityKinds</c> names that may be picked; null = anything.</param>
public sealed record PickPlan(string Mode, string Prompt, TimeSpan Timeout, IReadOnlySet<string>? AllowedTypes = null) : IInteractivePlan
{
    public ToolCallResponse Refused(string status, string message) =>
        ToolCallResponse.Ok(new PickFromDrawingResult(status, message));

    public ToolCallResponse TimedOut(object? lateResult, TimeSpan waited) => ToolCallResponse.Ok(new PickFromDrawingResult(
        "timeout",
        $"No click was received within {waited.TotalSeconds:0} seconds, so the pick was cancelled. Ask the user whether to try again."));
}

/// <summary>
/// A validated trim_interactive request: start one of AutoCAD's own commands (TRIM by default; extend, fillet, chamfer or break
/// through <paramref name="Command"/>) and let the user click.
/// </summary>
/// <param name="Prompt">Single-line message written to AutoCAD's command line before the command starts.</param>
/// <param name="BoundaryHandles">The cutting edges (trim) or boundary edges (extend); null = every visible curve.</param>
/// <param name="Timeout">How long the session may stay open.</param>
/// <param name="Command">One of <c>InteractiveCommands.Names</c>; "trim" keeps the original, verified code path.</param>
/// <param name="Radius">fillet / fillet_polyline: the radius to set for the user.</param>
/// <param name="Distance1">chamfer / chamfer_polyline: the first distance.</param>
/// <param name="Distance2">chamfer / chamfer_polyline: the second distance (already defaulted to the first).</param>
public sealed record TrimPlan(
    string Prompt,
    IReadOnlyList<string>? BoundaryHandles,
    TimeSpan Timeout,
    string Command = "trim",
    double? Radius = null,
    double? Distance1 = null,
    double? Distance2 = null) : IInteractivePlan
{
    public ToolCallResponse Refused(string status, string message) =>
        ToolCallResponse.Ok(TrimInteractiveResult.Empty(status, message));

    public ToolCallResponse TimedOut(object? lateResult, TimeSpan waited)
    {
        var message = Command == "trim"
            ? $"The trim session was still open after {waited.TotalSeconds:0} seconds, so it was cancelled. " +
              "Cuts made before that stay: read the erased, created and modified lists."
            : $"The {Shared.Commands.InteractiveCommands.AutoCadName(Command)} session was still open after {waited.TotalSeconds:0} seconds, so it was cancelled. " +
              "Changes made before that stay: read the erased, created and modified lists.";

        // Keep what the host reported when it was cancelled (the real change lists); only the status and message change.
        return ToolCallResponse.Ok(lateResult is TrimInteractiveResult late
            ? late with { Status = "timeout", Message = message }
            : TrimInteractiveResult.Empty("timeout", message + " (AutoCAD did not report which cuts were made; check the drawing.)"));
    }
}

/// <summary>
/// A trim_entity request for a shape our own engine cannot trim: AutoCAD's TRIM is run on the user's behalf, with no clicks.
/// It changes the drawing all-or-nothing, so "busy" and "timeout" are ordinary tool ERRORS (nothing changed), like every other edit tool.
/// </summary>
/// <param name="Handle">The entity to trim.</param>
/// <param name="PickX">World X of a point on the part to remove.</param>
/// <param name="PickY">World Y of a point on the part to remove.</param>
/// <param name="BoundaryHandles">The cutting edges; null = every other visible curve overlapping the entity.</param>
/// <param name="Timeout">How long to wait for AutoCAD to start and finish.</param>
public sealed record TrimEntityPlan(
    string Handle, double PickX, double PickY, IReadOnlyList<string>? BoundaryHandles, TimeSpan Timeout) : IInteractivePlan
{
    public ToolCallResponse Refused(string status, string message) => ToolCallResponse.Fail(
        $"trim_entity: AutoCAD cannot run TRIM right now ({message}) Nothing was changed. Try again once AutoCAD is idle, " +
        "or ask the user to finish or cancel what they are doing.");

    public ToolCallResponse TimedOut(object? lateResult, TimeSpan waited) => ToolCallResponse.Fail(
        $"trim_entity: AutoCAD did not finish the trim within {waited.TotalSeconds:0} seconds, so it was cancelled. " +
        "Check the drawing with get_entities before retrying, so the trim is not applied twice.");
}

/// <summary>
/// The part of an interactive request that talks to AutoCAD, kept behind an interface so the executor's waiting, timeout and
/// cancel logic can be tested without AutoCAD (see AutoCadInteractiveHost for the real one).
/// </summary>
public interface IInteractiveHost
{
    /// <summary>Runs on AutoCAD's UI thread. Returns why a prompt cannot start right now, or null if it can.</summary>
    string? CheckReady();

    /// <summary>
    /// Runs on AutoCAD's UI thread and must return promptly WITHOUT waiting for the user. Later, when the user is done,
    /// calls <paramref name="complete"/> (or <paramref name="fail"/> if something went wrong) exactly once. The object passed
    /// to <paramref name="complete"/> is the tool's result record.
    /// </summary>
    void Start(IInteractivePlan plan, Action<object> complete, Action<Exception> fail);

    /// <summary>Safe to call from any thread: ask AutoCAD to abandon the active prompt or command. Best effort.</summary>
    void CancelPrompt();
}
