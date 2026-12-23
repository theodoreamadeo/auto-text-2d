namespace Shared.Tools;

/// <param name="Name">The layer to delete: it must be empty, not current, and not used by anything else.</param>
public sealed record DeleteLayerArgs(string? Name);
