namespace Shared.Tools;

/// <param name="Handles">1-200 hexadecimal entity handles.</param>
/// <param name="Layer">The layer to move them to; made if it does not exist.</param>
public sealed record MoveToLayerArgs(string[]? Handles, string? Layer);
