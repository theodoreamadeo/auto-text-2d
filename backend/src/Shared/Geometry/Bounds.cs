namespace Shared.Geometry;

/// <summary>An axis-aligned 2D box (a bounding box or a selection window).</summary>
public readonly record struct Box(double MinX, double MinY, double MaxX, double MaxY)
{
    /// <summary>Slack for floating-point noise, so an edge exactly on the window border still counts as inside.</summary>
    private const double Tolerance = 1e-9;

    /// <summary>Builds a box from any two opposite corners, in any order.</summary>
    public static Box FromCorners(double x1, double y1, double x2, double y2) =>
        new(Math.Min(x1, x2), Math.Min(y1, y2), Math.Max(x1, x2), Math.Max(y1, y2));

    public bool IsFinite =>
        double.IsFinite(MinX) && double.IsFinite(MinY) && double.IsFinite(MaxX) && double.IsFinite(MaxY);

    /// <summary>True when <paramref name="other"/> lies entirely inside this box (touching the border counts).</summary>
    public bool Contains(Box other) =>
        other.MinX >= MinX - Tolerance && other.MaxX <= MaxX + Tolerance &&
        other.MinY >= MinY - Tolerance && other.MaxY <= MaxY + Tolerance;

    /// <summary>True when the two boxes share any area or touch.</summary>
    public bool Overlaps(Box other) =>
        other.MinX <= MaxX + Tolerance && other.MaxX >= MinX - Tolerance &&
        other.MinY <= MaxY + Tolerance && other.MaxY >= MinY - Tolerance;

    public Box Union(Box other) => new(
        Math.Min(MinX, other.MinX), Math.Min(MinY, other.MinY),
        Math.Max(MaxX, other.MaxX), Math.Max(MaxY, other.MaxY));

    public double[] ToArray() => [MinX, MinY, MaxX, MaxY];
}
