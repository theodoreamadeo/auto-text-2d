using System.Text.Json.Serialization;

namespace Shared.Tools;

/// <param name="Layer">The target layer's name as AutoCAD spells it.</param>
/// <param name="Created">True when the layer did not exist and was made by this call.</param>
/// <param name="MovedCount">How many entities changed layer.</param>
/// <param name="Moved">Their handles (unchanged: moving to a layer keeps handles).</param>
/// <param name="AlreadyThereCount">How many were already on the layer and were left alone.</param>
/// <param name="Note">Present only when something needs saying, e.g. the layer is off so the objects are now hidden.</param>
public sealed record MoveToLayerResult(
    string Layer,
    bool Created,
    int MovedCount,
    string[] Moved,
    int AlreadyThereCount,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Note);
