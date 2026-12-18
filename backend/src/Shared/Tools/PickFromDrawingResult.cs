using System.Text.Json.Serialization;

namespace Shared.Tools;

/// <summary>
/// What came of asking the user to click. Anything other than "picked" is a normal RESULT, not an error, so the model
/// reports it to the user instead of retrying in a loop.
/// </summary>
/// <param name="Status">
/// "picked"; "cancelled" (the user pressed Esc or right-clicked, or no suitable object was clicked); "timeout" (no click in
/// time, prompt abandoned); "busy" (AutoCAD could not take a pick right now: a command is running, a layout is showing,
/// no drawing is open).
/// </param>
/// <param name="Message">What happened, in words, when the status is not "picked" (or a caveat such as a capped selection).</param>
/// <param name="Point">[x, y] in world coordinates: the clicked location (point mode) or where the object was clicked (entity mode).</param>
/// <param name="Handle">entity mode: the clicked object's handle.</param>
/// <param name="Entity">entity mode: a lean description of the clicked object.</param>
/// <param name="Count">entities mode: how many objects were selected (after the type filter).</param>
/// <param name="Handles">entities mode: the selected handles, at most 200.</param>
/// <param name="Entities">entities mode: lean descriptions of the first 20.</param>
/// <param name="EntitiesTruncated">entities mode: true when more than 20 were selected; omitted otherwise.</param>
public sealed record PickFromDrawingResult(
    string Status,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Message = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double[]? Point = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Handle = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] EntityInfo? Entity = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Count = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string[]? Handles = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] EntityInfo[]? Entities = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool EntitiesTruncated = false);
