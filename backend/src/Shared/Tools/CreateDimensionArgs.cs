namespace Shared.Tools;

/// <param name="Type">"horizontal", "vertical", "aligned", "radius", "diameter" or "angular" (<c>DimensionTypes</c>).</param>
/// <param name="Start">
/// Linear types: the first measured point [x, y]. Angular: a point on the FIRST side of the angle (any distance from the vertex along that side).
/// </param>
/// <param name="End">Linear types: the second measured point [x, y]. Angular: a point on the SECOND side; the angle runs counter-clockwise from the first side to this one.</param>
/// <param name="Offset">
/// Linear types only. Signed distance from the measured points to the dimension line; see <c>DimensionMath.Linear</c> for which side positive is.
/// Omit for 10 percent of the measured length (positive).
/// </param>
/// <param name="TextOverride">Text to show instead of the measured value; "&lt;&gt;" stands for the measured value. Omit to show the value alone.</param>
/// <param name="TextHeight">Letter height for this dimension, in drawing units; the arrows and gaps scale with it. Omit to use the dimension style as it is.</param>
/// <param name="Handle">Radius and diameter: handle of the circle or arc to dimension.</param>
/// <param name="AngleDeg">
/// Radius and diameter: where on the circle the dimension touches, as a direction from the centre in degrees counter-clockwise from +X.
/// Omit for 45 degrees on a circle and the middle of the arc on an arc.
/// </param>
/// <param name="LeaderLength">Radius and diameter: length of the leader that carries the text, in drawing units. Omit for half the radius (never less than two arrowheads).</param>
/// <param name="Vertex">Angular: the corner of the angle [x, y].</param>
/// <param name="ArcRadius">Angular: distance from the vertex to the dimension arc. Omit for half the shorter side.</param>
public sealed record CreateDimensionArgs(
    string? Type,
    double[]? Start = null,
    double[]? End = null,
    double? Offset = null,
    string? TextOverride = null,
    double? TextHeight = null,
    string? Layer = null,
    int? Color = null,
    string? Handle = null,
    double? AngleDeg = null,
    double? LeaderLength = null,
    double[]? Vertex = null,
    double? ArcRadius = null);
