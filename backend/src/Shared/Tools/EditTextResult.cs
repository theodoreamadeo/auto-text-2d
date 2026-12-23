namespace Shared.Tools;

/// <param name="Handle">Unchanged: text is edited in place.</param>
/// <param name="Changed">Which of "contents", "height", "rotationDeg" were applied.</param>
/// <param name="Entity">The text as it is now (same shape as get_entities, detailed).</param>
public sealed record EditTextResult(string Handle, string[] Changed, EntityInfo Entity);
