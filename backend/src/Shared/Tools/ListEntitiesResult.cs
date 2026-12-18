namespace Shared.Tools;

/// <param name="Total">Entities matching the filters, before the limit was applied.</param>
/// <param name="Returned">Entities in <paramref name="Entities"/>.</param>
/// <param name="Truncated">True when <paramref name="Total"/> exceeds <paramref name="Returned"/>.</param>
/// <param name="ScanComplete">False when the scan hit its time budget; <paramref name="Total"/> is then a lower bound.</param>
public sealed record ListEntitiesResult(
    int Total,
    int Returned,
    bool Truncated,
    bool ScanComplete,
    EntityInfo[] Entities);
