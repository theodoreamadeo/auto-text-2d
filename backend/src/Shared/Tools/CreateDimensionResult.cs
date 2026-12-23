using System.Text.Json.Serialization;

namespace Shared.Tools;

/// <summary>
/// A new dimension. The fields that describe where it sits depend on the type: linear types carry start, end, dimLinePoint and offset;
/// radius and diameter carry of, center, angleDeg, chordPoint and leaderLength; angular carries vertex, start, end and arcRadius.
/// </summary>
/// <param name="Handle">Hex handle of the new dimension.</param>
/// <param name="Type">"horizontal", "vertical", "aligned", "radius", "diameter" or "angular".</param>
/// <param name="Measurement">What AutoCAD measured: a length in drawing units, or for an angular dimension degrees.</param>
/// <param name="Text">The text exactly as it is displayed on the drawing.</param>
/// <param name="Start">Linear: the first measured point, as given. Angular: the point given on the first side.</param>
/// <param name="End">Linear: the second measured point, as given. Angular: the point given on the second side.</param>
/// <param name="DimLinePoint">Linear: a point on the dimension line, in the middle of it.</param>
/// <param name="Offset">Linear: the signed offset used (the default when none was given).</param>
/// <param name="Of">Radius and diameter: handle of the circle or arc that was dimensioned.</param>
/// <param name="Center">Radius and diameter: centre of that circle or arc.</param>
/// <param name="AngleDeg">Radius and diameter: direction from the centre to the point the dimension touches (the default when none was given).</param>
/// <param name="ChordPoint">Radius and diameter: the point on the circle the dimension touches.</param>
/// <param name="LeaderLength">Radius and diameter: the leader length used (the default when none was given).</param>
/// <param name="Vertex">Angular: the corner of the angle.</param>
/// <param name="ArcRadius">Angular: distance from the vertex to the dimension arc (the default when none was given).</param>
/// <param name="TextHeight">Height of the text as AutoCAD actually drew it; omitted when AutoCAD cannot say.</param>
/// <param name="Style">The dimension style used.</param>
/// <param name="Bbox">[minX, minY, maxX, maxY] of the whole dimension; omitted when AutoCAD cannot say.</param>
/// <param name="Note">Present only when something needs saying, e.g. the text came out at a different height than requested.</param>
public sealed record CreateDimensionResult(
    string Handle,
    string Type,
    double Measurement,
    string Text,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double[]? Start,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double[]? End,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double[]? DimLinePoint,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? Offset,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Of,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double[]? Center,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? AngleDeg,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double[]? ChordPoint,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? LeaderLength,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double[]? Vertex,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? ArcRadius,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? TextHeight,
    string Style,
    string Layer,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double[]? Bbox,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Note);
