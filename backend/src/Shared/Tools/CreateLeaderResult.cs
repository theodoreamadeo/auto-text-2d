using System.Text.Json.Serialization;

namespace Shared.Tools;

/// <param name="Handle">Hex handle of the new leader.</param>
/// <param name="Contents">The note, as given.</param>
/// <param name="Target">Where the arrowhead points, as AutoCAD placed it.</param>
/// <param name="TextPoint">Where the note was placed, as given.</param>
/// <param name="TextHeight">Height of the text as AutoCAD actually drew it; omitted when AutoCAD cannot say.</param>
/// <param name="Style">The multileader style used.</param>
/// <param name="Bbox">[minX, minY, maxX, maxY] of the whole leader (line, arrowhead and text); omitted when AutoCAD cannot say.</param>
/// <param name="Note">Present only when something needs saying, e.g. the text did not land where it was asked to.</param>
public sealed record CreateLeaderResult(
    string Handle,
    string Contents,
    double[] Target,
    double[] TextPoint,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? TextHeight,
    string Style,
    string Layer,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double[]? Bbox,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Note);
