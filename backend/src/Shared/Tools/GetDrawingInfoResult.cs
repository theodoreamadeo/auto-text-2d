using System.Text.Json.Serialization;

namespace Shared.Tools;

/// <param name="Color">Same format as <c>EntityInfo.Color</c>.</param>
/// <param name="EntityCount">Model Space entities on this layer.</param>
public sealed record LayerInfo(
    string Name,
    string Color,
    bool IsOn,
    bool IsFrozen,
    bool IsLocked,
    int EntityCount);

/// <param name="Name">The current dimension style's name.</param>
/// <param name="Dimtxt">The style's text height setting (DIMTXT).</param>
/// <param name="Dimscale">The style's overall scale (DIMSCALE); 0 means "annotative or automatic".</param>
/// <param name="NominalTextHeight">DIMTXT times DIMSCALE (DIMSCALE 0 counts as 1): what a new dimension's text height should be.</param>
/// <param name="FixedTextStyleHeight">Set when the style's text style has its own fixed height, which then overrides DIMTXT.</param>
/// <param name="Annotative">True when the style is annotative, where the annotation scale replaces DIMSCALE.</param>
/// <param name="TextStyle">The text style the dimension style uses.</param>
public sealed record DimensionStyleInfo(
    string Name,
    double Dimtxt,
    double Dimscale,
    double? NominalTextHeight,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? FixedTextStyleHeight,
    bool Annotative,
    string TextStyle);

/// <param name="FileName">File name only, e.g. "Drawing1.dwg".</param>
/// <param name="Units">Insertion units, lower case ("millimeters", "inches", ...); "unitless" when the drawing has none.</param>
/// <param name="EntityCounts">Model Space entity count by type (<c>EntityKinds</c> names).</param>
/// <param name="Extents">[minX, minY, maxX, maxY] of all Model Space entities; null for an empty drawing.</param>
/// <param name="LayersTruncated">True when the layer list was capped.</param>
/// <param name="ScanComplete">False when the scan hit its time budget, so counts/extents are partial.</param>
/// <param name="CurrentTextStyle">The text style new text uses when none is named.</param>
/// <param name="DimensionStyle">The current dimension style, which new dimensions use; omitted if AutoCAD would not say.</param>
/// <param name="Measurement">"metric" or "imperial": which hatch pattern file the drawing uses (ANSI31 lines are 3.175 apart at scale 1 in a metric drawing, 0.125 in an imperial one). Omitted if AutoCAD would not say.</param>
public sealed record GetDrawingInfoResult(
    string FileName,
    string Units,
    string CurrentLayer,
    int EntityTotal,
    Dictionary<string, int> EntityCounts,
    double[]? Extents,
    LayerInfo[] Layers,
    bool LayersTruncated,
    bool ScanComplete,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? CurrentTextStyle = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DimensionStyleInfo? DimensionStyle = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Measurement = null);
