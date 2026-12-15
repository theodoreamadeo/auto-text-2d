namespace Shared.Tools;

/// <param name="Vertices">Ordered [x, y] vertices (at least 2).</param>
/// <param name="Bulges">
/// Optional, one per vertex. Bulges[i] shapes the segment from vertex i to vertex i+1
/// (the last entry shapes the closing segment when <paramref name="Closed"/>; it must be 0 for an open polyline).
/// </param>
/// <param name="Closed">Join the last vertex back to the first.</param>
public sealed record CreatePolylineArgs(
    double[][]? Vertices,
    double[]? Bulges = null,
    bool Closed = false,
    string? Layer = null,
    int? Color = null);
