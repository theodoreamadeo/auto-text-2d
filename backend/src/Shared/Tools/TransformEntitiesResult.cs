using System.Text.Json.Serialization;

namespace Shared.Tools;

/// <param name="Affected">Handles of entities changed IN PLACE (move, rotate, scale, mirror without keeping the original). Same handles as before.</param>
/// <param name="Created">Handles of NEW entities (copy, mirror keeping the original).</param>
/// <param name="BasePoint">The pivot actually used by rotate/scale; omitted for other operations.</param>
/// <param name="Entities">Lean descriptions (see EntityInfo) of the entities that changed or were created, at most 20.</param>
/// <param name="EntitiesTruncated">True when more than 20 entities changed or were created; omitted otherwise.</param>
public sealed record TransformEntitiesResult(
    string Op,
    string[] Affected,
    string[] Created,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double[]? BasePoint,
    EntityInfo[] Entities,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool EntitiesTruncated);
