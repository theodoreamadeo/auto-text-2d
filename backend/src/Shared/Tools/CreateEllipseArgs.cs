namespace Shared.Tools;

/// <param name="Width">Full size along the (unrotated) X direction.</param>
/// <param name="Height">Full size along the (unrotated) Y direction.</param>
/// <param name="StartAngleDeg">Optional elliptical-arc start: true angle (direction from the center), counter-clockwise from the end of the width axis.</param>
public sealed record CreateEllipseArgs(
    double[]? Center,
    double Width,
    double Height,
    double RotationDeg = 0,
    double? StartAngleDeg = null,
    double? EndAngleDeg = null,
    string? Layer = null,
    int? Color = null);
