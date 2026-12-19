namespace Shared.Tools;

/// <param name="Handle">The line, arc or open polyline to extend.</param>
/// <param name="End">"start" or "end": which end of the entity to lengthen (the entity's own start or end point, as get_entities reports them).</param>
/// <param name="BoundaryHandles">Curves to extend up to; omitted = every other visible curve in the drawing.</param>
public sealed record ExtendEntityArgs(string? Handle, string? End, string[]? BoundaryHandles = null);
