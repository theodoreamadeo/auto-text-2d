namespace Shared.Tools;

/// <param name="Names">1 to 50 layer names; the same settings are applied to each.</param>
/// <param name="Color">AutoCAD color index 1 to 255.</param>
/// <param name="On">true = visible, false = turned off.</param>
/// <param name="Frozen">true = frozen, false = thawed.</param>
/// <param name="Locked">true = locked (objects on it cannot be edited), false = unlocked.</param>
/// <param name="Current">true = make this the current layer (new objects go on it). One layer only.</param>
/// <param name="NewName">Rename the layer. One layer only.</param>
/// <param name="Create">true = make the layer if it does not exist; otherwise a missing layer is refused.</param>
public sealed record SetLayerArgs(
    string[]? Names,
    int? Color = null,
    bool? On = null,
    bool? Frozen = null,
    bool? Locked = null,
    bool? Current = null,
    string? NewName = null,
    bool? Create = null);
