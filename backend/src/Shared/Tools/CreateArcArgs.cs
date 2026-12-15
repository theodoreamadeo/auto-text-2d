namespace Shared.Tools;

/// <param name="Mode">"three_point" (uses Start, Through, End) or "center_angles" (uses Center, Radius, StartAngleDeg, EndAngleDeg).</param>
public sealed record CreateArcArgs(
    string? Mode,
    double[]? Start = null,
    double[]? Through = null,
    double[]? End = null,
    double[]? Center = null,
    double? Radius = null,
    double? StartAngleDeg = null,
    double? EndAngleDeg = null,
    string? Layer = null,
    int? Color = null);
