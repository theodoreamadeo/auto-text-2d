namespace Shared.Tools;

/// <param name="Points">Ordered fit points [[x, y], ...] the curve passes exactly through (3 to 500).</param>
/// <param name="Closed">Join the last point back to the first with a smooth curve. Do not repeat the first point at the end.</param>
public sealed record CreateSplineArgs(
    double[][]? Points,
    bool Closed = false,
    string? Layer = null,
    int? Color = null);
