namespace Shared.Tools;

/// <param name="Handle">The line, arc, circle or lightweight polyline to break.</param>
/// <param name="FirstPoint">[x, y] where the break starts; projected onto the entity if it is not exactly on it.</param>
/// <param name="SecondPoint">[x, y] where the break ends; omitted = split the entity at <paramref name="FirstPoint"/> with no gap (open entities only).</param>
public sealed record BreakEntityArgs(string? Handle, double[]? FirstPoint, double[]? SecondPoint = null);
