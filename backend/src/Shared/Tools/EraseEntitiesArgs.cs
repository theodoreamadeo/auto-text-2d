namespace Shared.Tools;

/// <param name="Handles">1-200 hexadecimal entity handles.</param>
public sealed record EraseEntitiesArgs(string[]? Handles);
