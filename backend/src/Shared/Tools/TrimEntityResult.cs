using System.Text.Json.Serialization;

namespace Shared.Tools;

/// <summary>
/// The result of trim_entity, from either engine. Lines, arcs and open polylines are trimmed by our own exact engine; every other
/// shape is trimmed by AutoCAD's own TRIM command, driven by the plugin. Either way the same three lists say what changed.
/// </summary>
/// <param name="Engine">"internal" (our own, exact) or "autocad" (AutoCAD's TRIM).</param>
/// <param name="Erased">Handles of entities that no longer exist (the original is erased when it is cut in two, or turned into an arc).</param>
/// <param name="Created">Handles of NEW entities (the remaining pieces).</param>
/// <param name="Modified">Handles of entities that kept their handle but changed (AutoCAD's TRIM may shorten an entity in place).</param>
/// <param name="RemovedStart">internal engine only: start point [x, y] of the piece that was deleted.</param>
/// <param name="RemovedEnd">internal engine only: end point [x, y] of the piece that was deleted.</param>
/// <param name="Entities">Lean descriptions of created and modified entities, at most 20.</param>
public sealed record TrimEntityResult(
    string Engine,
    string[] Erased,
    string[] Created,
    string[] Modified,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double[]? RemovedStart,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double[]? RemovedEnd,
    EntityInfo[] Entities,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool EntitiesTruncated);
