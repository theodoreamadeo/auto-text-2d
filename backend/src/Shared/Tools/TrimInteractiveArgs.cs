namespace Shared.Tools;

/// <param name="Prompt">Optional message shown to the user on AutoCAD's command line before the command starts.</param>
/// <param name="BoundaryHandles">Cutting edges (trim) or boundary edges (extend); omitted = every visible curve (AutoCAD's quick mode).</param>
/// <param name="TimeoutSeconds">How long the session may stay open; default 300, clamped to 30-900.</param>
/// <param name="Command">
/// Which AutoCAD command the user drives by clicking: trim (the default), extend, fillet, fillet_polyline, chamfer, chamfer_polyline or break.
/// </param>
/// <param name="Radius">fillet / fillet_polyline: the radius, set for the user because they cannot type it.</param>
/// <param name="Distance1">chamfer / chamfer_polyline: the distance along the first clicked object.</param>
/// <param name="Distance2">chamfer / chamfer_polyline: the distance along the second; omitted = <paramref name="Distance1"/>.</param>
public sealed record TrimInteractiveArgs(
    string? Prompt = null,
    string[]? BoundaryHandles = null,
    int? TimeoutSeconds = null,
    string? Command = null,
    double? Radius = null,
    double? Distance1 = null,
    double? Distance2 = null);
