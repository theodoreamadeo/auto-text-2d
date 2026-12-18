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

/// <param name="FileName">File name only, e.g. "Drawing1.dwg".</param>
/// <param name="Units">Insertion units, lower case ("millimeters", "inches", ...); "unitless" when the drawing has none.</param>
/// <param name="EntityCounts">Model Space entity count by type (<c>EntityKinds</c> names).</param>
/// <param name="Extents">[minX, minY, maxX, maxY] of all Model Space entities; null for an empty drawing.</param>
/// <param name="LayersTruncated">True when the layer list was capped.</param>
/// <param name="ScanComplete">False when the scan hit its time budget, so counts/extents are partial.</param>
public sealed record GetDrawingInfoResult(
    string FileName,
    string Units,
    string CurrentLayer,
    int EntityTotal,
    Dictionary<string, int> EntityCounts,
    double[]? Extents,
    LayerInfo[] Layers,
    bool LayersTruncated,
    bool ScanComplete);
