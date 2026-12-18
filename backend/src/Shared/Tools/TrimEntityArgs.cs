namespace Shared.Tools;

/// <param name="Handle">The line, arc or open polyline to trim.</param>
/// <param name="PickPoint">[x, y] on the part to REMOVE (the piece you would click in AutoCAD), not the part to keep.</param>
/// <param name="BoundaryHandles">Curves to trim against; omitted = every other visible curve overlapping the entity.</param>
public sealed record TrimEntityArgs(string? Handle, double[]? PickPoint, string[]? BoundaryHandles = null);
