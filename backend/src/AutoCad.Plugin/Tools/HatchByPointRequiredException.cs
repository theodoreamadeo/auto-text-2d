namespace AutoCad.Plugin.Tools;

/// <summary>
/// Thrown by create_hatch's ordinary path when the request names a point instead of shapes. Nothing has changed at that point. Finding
/// the area around a point is an AutoCAD editor call (Editor.TraceBoundary) that only works in command context, so the executor catches
/// this and runs the request there instead, the way it does for <see cref="NativeTrimRequiredException"/>.
/// </summary>
public sealed class HatchByPointRequiredException() : Exception("create_hatch with 'pointInside' needs AutoCAD's command context.");
