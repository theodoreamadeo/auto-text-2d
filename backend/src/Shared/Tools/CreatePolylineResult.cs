namespace Shared.Tools;

/// <summary>
/// Also returned by create_rectangle and create_polygon, which are closed polylines.
/// Vertices are [x, y, z] with z always 0 (polylines are planar).
/// </summary>
public sealed record CreatePolylineResult(string Handle, double[][] Vertices, bool Closed, string Layer);
