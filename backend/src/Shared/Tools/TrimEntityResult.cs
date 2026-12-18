using System.Text.Json.Serialization;

namespace Shared.Tools;

/// <param name="Erased">Handle of the original entity, which no longer exists. Trimming always replaces it.</param>
/// <param name="Created">Handles of the pieces that remain (NEW entities with the original's layer, color and linetype).</param>
/// <param name="RemovedStart">Start point [x, y] of the piece that was deleted.</param>
/// <param name="RemovedEnd">End point [x, y] of the piece that was deleted.</param>
/// <param name="Entities">Lean descriptions of the remaining pieces, at most 20.</param>
public sealed record TrimEntityResult(
    string Erased,
    string[] Created,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double[]? RemovedStart,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double[]? RemovedEnd,
    EntityInfo[] Entities,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool EntitiesTruncated);
