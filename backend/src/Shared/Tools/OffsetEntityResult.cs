using System.Text.Json.Serialization;

namespace Shared.Tools;

/// <param name="Created">Handles of the new entities (usually one; a polyline offset can produce several). The source is untouched.</param>
/// <param name="Entities">Lean descriptions of the new entities, at most 20.</param>
public sealed record OffsetEntityResult(
    string[] Created,
    EntityInfo[] Entities,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool EntitiesTruncated);
