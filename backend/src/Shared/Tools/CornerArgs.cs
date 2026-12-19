namespace Shared.Tools;

/// <param name="First">The first line, arc or polyline.</param>
/// <param name="Second">The second one; the same handle as <paramref name="First"/> rounds the corner between two segments of one polyline.</param>
/// <param name="Radius">Fillet radius; 0 makes a sharp corner.</param>
/// <param name="FirstPoint">[x, y] on the part of the first entity to KEEP (the part you would click).</param>
/// <param name="SecondPoint">[x, y] on the part of the second entity to KEEP.</param>
/// <param name="Trim">true (default) = both entities are trimmed or extended to the arc; false = they are left alone and only the arc is added.</param>
public sealed record FilletEntitiesArgs(
    string? First, string? Second, double? Radius, double[]? FirstPoint = null, double[]? SecondPoint = null, bool? Trim = null);

/// <param name="Handle">The polyline whose every corner is rounded.</param>
/// <param name="Radius">Fillet radius, greater than 0.</param>
public sealed record FilletPolylineArgs(string? Handle, double? Radius);

/// <param name="First">The first line or polyline.</param>
/// <param name="Second">The second one; the same handle as <paramref name="First"/> chamfers the corner between two segments of one polyline.</param>
/// <param name="Distance1">How far back from the corner along the FIRST entity the chamfer starts.</param>
/// <param name="Distance2">How far back along the SECOND entity; omitted = the same as <paramref name="Distance1"/>.</param>
/// <param name="FirstPoint">[x, y] on the part of the first entity to KEEP.</param>
/// <param name="SecondPoint">[x, y] on the part of the second entity to KEEP.</param>
/// <param name="Trim">true (default) = both entities are trimmed or extended to the chamfer; false = they are left alone and only the chamfer line is added.</param>
public sealed record ChamferEntitiesArgs(
    string? First, string? Second, double? Distance1, double? Distance2 = null,
    double[]? FirstPoint = null, double[]? SecondPoint = null, bool? Trim = null);

/// <param name="Handle">The polyline whose every corner is chamfered.</param>
/// <param name="Distance1">Chamfer distance along the first segment of each corner, greater than 0.</param>
/// <param name="Distance2">Distance along the second segment; omitted = the same as <paramref name="Distance1"/>.</param>
public sealed record ChamferPolylineArgs(string? Handle, double? Distance1, double? Distance2 = null);
