using System.Text.Json.Serialization;

namespace Shared.Tools;

/// <summary>What the user has already selected in AutoCAD (no waiting). An empty selection is a normal, empty result.</summary>
/// <param name="Count">How many objects are selected.</param>
/// <param name="Handles">Their handles, at most 200, Model Space only.</param>
/// <param name="Entities">Lean descriptions of the first 20.</param>
/// <param name="EntitiesTruncated">True when more than 20 are selected; omitted otherwise.</param>
/// <param name="Note">Why the list is empty or capped, e.g. that AutoCAD's PICKFIRST setting is off.</param>
public sealed record GetSelectionResult(
    int Count,
    string[] Handles,
    EntityInfo[] Entities,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool EntitiesTruncated,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Note);
