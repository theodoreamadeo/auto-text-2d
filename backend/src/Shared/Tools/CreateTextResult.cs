using System.Text.Json.Serialization;

namespace Shared.Tools;

/// <param name="Handle">Hex handle of the new text.</param>
/// <param name="Multiline">True for multi-line text (MText), false for single-line text.</param>
/// <param name="Position">The justification point, as given.</param>
/// <param name="Justify">One of <c>TextJustifyNames.All</c>.</param>
/// <param name="Width">Wrap width; only present when one was set.</param>
/// <param name="Style">Name of the text style actually used.</param>
/// <param name="Bbox">[minX, minY, maxX, maxY] of the text as AutoCAD laid it out; omitted when AutoCAD cannot say.</param>
public sealed record CreateTextResult(
    string Handle,
    bool Multiline,
    double[] Position,
    double Height,
    double RotationDeg,
    string Justify,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? Width,
    string Style,
    string Layer,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double[]? Bbox);
