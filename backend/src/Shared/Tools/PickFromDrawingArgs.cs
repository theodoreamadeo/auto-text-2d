namespace Shared.Tools;

/// <param name="Mode">"point" (one clicked location), "entity" (one clicked object) or "entities" (several selected objects).</param>
/// <param name="Prompt">The message shown to the user in AutoCAD, e.g. "Click the part of the line to remove".</param>
/// <param name="AllowedTypes">entity/entities modes only: restrict to these <c>EntityKinds</c> names; omitted = anything.</param>
/// <param name="TimeoutSeconds">How long to wait for the user; default 120, clamped to 5-300.</param>
public sealed record PickFromDrawingArgs(
    string? Mode,
    string? Prompt,
    string[]? AllowedTypes = null,
    int? TimeoutSeconds = null);
