using Shared.Tools;

namespace AutoCad.Plugin.Ipc;

/// <summary>
/// A request that makes AutoCAD wait for a person (a click, or a whole trimming session). Each kind knows the shape of its own
/// result, so the executor can answer "busy" or "timeout" in the form that tool's callers expect.
/// </summary>
public interface IInteractivePlan
{
    /// <summary>How long to wait for the person before abandoning the prompt or session.</summary>
    TimeSpan Timeout { get; }

    /// <summary>A result carrying only a status (e.g. "busy") and a message, in this tool's result shape.</summary>
    object Refused(string status, string message);

    /// <summary>
    /// The result to give when the wait ran out. <paramref name="lateResult"/> is whatever the host reported after being
    /// asked to cancel, if it answered in time; a trim session uses it to still list the cuts that were made.
    /// </summary>
    object TimedOut(object? lateResult, TimeSpan waited);
}

/// <summary>A validated pick request (the dispatcher has already checked every field).</summary>
/// <param name="Mode">"point", "entity" or "entities".</param>
/// <param name="Prompt">Single-line message shown to the user in AutoCAD.</param>
/// <param name="Timeout">How long to wait for the user before abandoning the prompt.</param>
/// <param name="AllowedTypes">entity/entities modes: the <c>EntityKinds</c> names that may be picked; null = anything.</param>
public sealed record PickPlan(string Mode, string Prompt, TimeSpan Timeout, IReadOnlySet<string>? AllowedTypes = null) : IInteractivePlan
{
    public object Refused(string status, string message) => new PickFromDrawingResult(status, message);

    public object TimedOut(object? lateResult, TimeSpan waited) => new PickFromDrawingResult(
        "timeout",
        $"No click was received within {waited.TotalSeconds:0} seconds, so the pick was cancelled. Ask the user whether to try again.");
}

/// <summary>A validated trim_interactive request: start AutoCAD's own TRIM and let the user click.</summary>
/// <param name="Prompt">Single-line message written to AutoCAD's command line before TRIM starts.</param>
/// <param name="BoundaryHandles">The cutting edges; null = every visible curve.</param>
/// <param name="Timeout">How long the session may stay open.</param>
public sealed record TrimPlan(string Prompt, IReadOnlyList<string>? BoundaryHandles, TimeSpan Timeout) : IInteractivePlan
{
    public object Refused(string status, string message) => TrimInteractiveResult.Empty(status, message);

    public object TimedOut(object? lateResult, TimeSpan waited)
    {
        var message =
            $"The trim session was still open after {waited.TotalSeconds:0} seconds, so it was cancelled. " +
            "Cuts made before that stay: read the erased, created and modified lists.";

        // Keep what the host reported when it was cancelled (the real change lists); only the status and message change.
        return lateResult is TrimInteractiveResult late
            ? late with { Status = "timeout", Message = message }
            : TrimInteractiveResult.Empty("timeout", message + " (AutoCAD did not report which cuts were made; check the drawing.)");
    }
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
