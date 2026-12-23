using System.Text.Json.Serialization;

namespace Shared.Tools;

/// <param name="Handle">Hex handle of the new spline.</param>
/// <param name="FitPointCount">How many points the curve was drawn through.</param>
/// <param name="Closed">Whether it is a closed curve.</param>
/// <param name="Degree">Degree of the curve (3 is the usual smooth cubic).</param>
/// <param name="Length">Length along the curve itself, in drawing units; omitted when AutoCAD cannot say.</param>
/// <param name="Start">Where the curve starts [x, y]. For a closed spline this is also where it ends.</param>
/// <param name="End">Where the curve ends [x, y].</param>
/// <param name="Bbox">[minX, minY, maxX, maxY] of the curve; omitted when AutoCAD cannot say.</param>
/// <param name="Note">Present only when something needs saying, e.g. the curve is much longer than the points suggest, so it loops or overshoots.</param>
public sealed record CreateSplineResult(
    string Handle,
    int FitPointCount,
    bool Closed,
    int Degree,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? Length,
    double[] Start,
    double[] End,
    string Layer,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double[]? Bbox,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Note);
