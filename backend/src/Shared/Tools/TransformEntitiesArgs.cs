namespace Shared.Tools;

/// <param name="Handles">1-200 hexadecimal entity handles.</param>
/// <param name="Op">"move", "copy", "rotate", "scale" or "mirror".</param>
/// <param name="Displacement">[dx, dy] for move and copy.</param>
/// <param name="Count">copy only: number of copies, at 1x, 2x, ... count x the displacement (default 1).</param>
/// <param name="AngleDeg">rotate only: counter-clockwise degrees.</param>
/// <param name="Factor">scale only: uniform factor, greater than 0.</param>
/// <param name="BasePoint">rotate/scale pivot [x, y]; omitted = centre of the selection's bounding box.</param>
/// <param name="MirrorLineStart">mirror only: first point of the mirror line [x, y].</param>
/// <param name="MirrorLineEnd">mirror only: second point of the mirror line [x, y].</param>
/// <param name="KeepOriginal">mirror only: keep the originals and create mirrored copies (default true).</param>
public sealed record TransformEntitiesArgs(
    string[]? Handles,
    string? Op,
    double[]? Displacement = null,
    int? Count = null,
    double? AngleDeg = null,
    double? Factor = null,
    double[]? BasePoint = null,
    double[]? MirrorLineStart = null,
    double[]? MirrorLineEnd = null,
    bool KeepOriginal = true);
