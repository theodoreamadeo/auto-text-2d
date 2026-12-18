namespace Shared.Tools;

/// <param name="Types">Subset of <c>EntityKinds.All</c>.</param>
/// <param name="Layer">Exact layer name, case-insensitive.</param>
/// <param name="Window">[x1, y1, x2, y2], any two opposite corners.</param>
/// <param name="WindowMode">"inside" (default) or "crossing"; both test the entity's bounding box.</param>
/// <param name="NewestFirst">Sort by handle descending (default) or ascending.</param>
/// <param name="Limit">Max entities returned; default 50, clamped to 1-200.</param>
public sealed record ListEntitiesArgs(
    string[]? Types = null,
    string? Layer = null,
    double[]? Window = null,
    string? WindowMode = null,
    bool NewestFirst = true,
    int? Limit = null);
