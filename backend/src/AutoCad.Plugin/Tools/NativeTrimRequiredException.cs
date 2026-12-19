namespace AutoCad.Plugin.Tools;

/// <summary>
/// Thrown by trim_entity's own engine when the entity is a shape it cannot trim (a circle, a rectangle, an ellipse, a spline...).
/// Nothing has changed at that point. The executor catches it and runs the trim through AutoCAD's own TRIM instead, which has
/// to happen in command context, so the decision cannot be made earlier (the entity's type is only known inside AutoCAD).
/// </summary>
public sealed class NativeTrimRequiredException(string reason) : Exception(reason);
