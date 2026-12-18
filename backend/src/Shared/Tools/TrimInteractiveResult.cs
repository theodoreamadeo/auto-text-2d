using System.Text.Json.Serialization;

namespace Shared.Tools;

/// <summary>
/// What happened after the user trimmed in AutoCAD. Native TRIM is NOT all-or-nothing: cuts made before a cancel or a
/// timeout stay, so every status carries the three change lists, and "nothing changed" is true only when all are empty.
/// </summary>
/// <param name="Status">
/// "done" (the user finished); "cancelled" (the user pressed Esc); "timeout" (the session was left open too long and was
/// cancelled); "busy" (AutoCAD could not start TRIM: another command is running, a layout is showing, no drawing is open);
/// "failed" (AutoCAD reported an error partway through).
/// </param>
/// <param name="Message">What happened, in words, when there is something to add.</param>
/// <param name="Erased">Handles of entities that no longer exist (e.g. a circle that was cut into an arc).</param>
/// <param name="Created">Handles of NEW entities (e.g. the arc, or the second piece of a line cut in the middle).</param>
/// <param name="Modified">Handles of entities that kept their handle but changed (e.g. a line whose end was trimmed off).</param>
/// <param name="Entities">Lean descriptions of created and modified entities, at most 20.</param>
/// <param name="EntitiesTruncated">True when more than 20 entities were created or modified; omitted otherwise.</param>
public sealed record TrimInteractiveResult(
    string Status,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Message,
    string[] Erased,
    string[] Created,
    string[] Modified,
    EntityInfo[] Entities,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool EntitiesTruncated = false)
{
    /// <summary>A result that says nothing changed, for when the session never started or produced no change lists.</summary>
    public static TrimInteractiveResult Empty(string status, string? message) => new(status, message, [], [], [], []);
}
