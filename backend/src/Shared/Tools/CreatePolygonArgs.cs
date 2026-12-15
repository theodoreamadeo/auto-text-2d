namespace Shared.Tools;

/// <param name="Mode">"inscribed" (Radius = circumradius, default) or "circumscribed" (Radius = apothem).</param>
public sealed record CreatePolygonArgs(
    double[]? Center,
    int Sides,
    double Radius,
    string? Mode = null,
    double RotationDeg = 0,
    string? Layer = null,
    int? Color = null);
