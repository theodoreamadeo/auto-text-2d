namespace Shared.Tools;

/// <param name="Corner">The corner the rectangle grows from (bottom-left when RotationDeg is 0).</param>
public sealed record CreateRectangleArgs(
    double[]? Corner,
    double Width,
    double Height,
    double RotationDeg = 0,
    double CornerRadius = 0,
    string? Layer = null,
    int? Color = null);
