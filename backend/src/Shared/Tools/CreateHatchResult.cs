using System.Text.Json.Serialization;

namespace Shared.Tools;

/// <param name="Handle">Hex handle of the new hatch.</param>
/// <param name="Boundaries">Handles of the shapes that were filled, in the order given.</param>
/// <param name="Pattern">The pattern AutoCAD applied (SOLID for a plain fill).</param>
/// <param name="Solid">True for a plain colour fill.</param>
/// <param name="Scale">Pattern scale used; omitted for a solid fill.</param>
/// <param name="AngleDeg">Pattern rotation used, in degrees; omitted for a solid fill.</param>
/// <param name="Area">The filled area (the outer shape minus its holes); omitted when AutoCAD cannot say.</param>
/// <param name="LoopCount">How many boundary loops the hatch holds (the same as the shapes given).</param>
/// <param name="LineCount">How many pattern lines AutoCAD generated; omitted for a solid fill.</param>
/// <param name="Bbox">[minX, minY, maxX, maxY] of the hatch; omitted when AutoCAD cannot say.</param>
/// <param name="Note">Present only when something needs saying, e.g. the hatch could not be sent behind the other geometry.</param>
public sealed record CreateHatchResult(
    string Handle,
    string[] Boundaries,
    string Pattern,
    bool Solid,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? Scale,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? AngleDeg,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? Area,
    int LoopCount,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? LineCount,
    string Layer,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double[]? Bbox,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Note);
