namespace Shared.Tools;

public sealed record CreateCircleArgs(double[]? Center, double Radius, string? Layer = null, int? Color = null);
