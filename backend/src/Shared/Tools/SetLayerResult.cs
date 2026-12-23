using System.Text.Json.Serialization;

namespace Shared.Tools;

/// <param name="Name">The layer's name after the call (its new name when it was renamed).</param>
/// <param name="Created">True when the layer did not exist and was made by this call.</param>
/// <param name="RenamedFrom">The old name when the layer was renamed.</param>
/// <param name="Color">Same format as <c>EntityInfo.Color</c>.</param>
public sealed record SetLayerChange(
    string Name,
    bool Created,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? RenamedFrom,
    string Color,
    bool IsOn,
    bool IsFrozen,
    bool IsLocked,
    bool IsCurrent);

/// <param name="Layers">Every layer the call touched, as it is now.</param>
/// <param name="Note">Present only when something needs saying, e.g. the current layer is now off so new objects will be hidden.</param>
public sealed record SetLayerResult(
    SetLayerChange[] Layers,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Note);
