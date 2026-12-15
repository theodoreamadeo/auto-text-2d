namespace Shared.Tools;

public sealed record CreateArcResult(
    string Handle,
    double[] Center,
    double Radius,
    double StartAngleDeg,
    double EndAngleDeg,
    double[] StartPoint,
    double[] EndPoint,
    string Layer);
