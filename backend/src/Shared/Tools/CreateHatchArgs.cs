namespace Shared.Tools;

/// <param name="Handles">
/// Handles of the closed shapes to fill (1 to 20). Give the OUTER shape first; any later shape that lies inside it becomes a hole.
/// Give this OR <paramref name="PointInside"/>, not both.
/// </param>
/// <param name="Pattern">"SOLID" (the default) or a pattern name such as ANSI31, ANSI37, EARTH, BRICK; see <c>HatchMath.CommonPatterns</c>.</param>
/// <param name="Scale">Pattern scale (spacing multiplier), greater than 0. Ignored for SOLID. Omit to have one chosen from the shapes' size.</param>
/// <param name="AngleDeg">Rotation of the pattern, in degrees counter-clockwise. Ignored for SOLID. Default 0.</param>
/// <param name="PointInside">
/// [x, y] of a point inside the area to fill, in world coordinates: AutoCAD finds the closed area around it (loose lines that enclose it
/// are enough), like clicking inside a room with HATCH. Give this OR <paramref name="Handles"/>, not both.
/// </param>
public sealed record CreateHatchArgs(
    string[]? Handles,
    string? Pattern = null,
    double? Scale = null,
    double? AngleDeg = null,
    string? Layer = null,
    int? Color = null,
    double[]? PointInside = null);
