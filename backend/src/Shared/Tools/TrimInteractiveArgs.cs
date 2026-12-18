namespace Shared.Tools;

/// <param name="Prompt">Optional message shown to the user on AutoCAD's command line before TRIM starts.</param>
/// <param name="BoundaryHandles">Cutting edges; omitted = every visible curve (AutoCAD's quick mode).</param>
/// <param name="TimeoutSeconds">How long the trim session may stay open; default 300, clamped to 30-900.</param>
public sealed record TrimInteractiveArgs(
    string? Prompt = null,
    string[]? BoundaryHandles = null,
    int? TimeoutSeconds = null);
