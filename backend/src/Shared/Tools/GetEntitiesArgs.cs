namespace Shared.Tools;

/// <param name="Handles">1-20 hexadecimal entity handles.</param>
public sealed record GetEntitiesArgs(string[]? Handles);
