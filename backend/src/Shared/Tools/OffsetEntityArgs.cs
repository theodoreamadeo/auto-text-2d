namespace Shared.Tools;

/// <param name="Handle">The curve to offset (line, arc, circle, ellipse, polyline, spline).</param>
/// <param name="Distance">Offset distance, greater than 0.</param>
/// <param name="SidePoint">[x, y] of any point clearly on the side the offset should go to.</param>
public sealed record OffsetEntityArgs(string? Handle, double Distance, double[]? SidePoint);
