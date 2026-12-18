using System.Text.Json.Serialization;

namespace Shared.Tools;

/// <summary>A handle that could not be resolved, and why.</summary>
public sealed record HandleProblem(string Handle, string Error);

/// <param name="Entities">Full-geometry descriptions of every handle that resolved.</param>
/// <param name="Problems">One entry per handle that did not resolve; omitted when all did.</param>
public sealed record GetEntitiesResult(
    EntityInfo[] Entities,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] HandleProblem[]? Problems);
