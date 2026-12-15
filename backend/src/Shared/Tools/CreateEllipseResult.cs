namespace Shared.Tools;

public sealed record CreateEllipseResult(
    string Handle,
    double[] Center,
    double MajorRadius,
    double MinorRadius,
    double MajorAxisAngleDeg,
    string Layer);
