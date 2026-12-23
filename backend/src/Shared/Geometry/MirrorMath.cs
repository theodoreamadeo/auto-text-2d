namespace Shared.Geometry;

public static class MirrorMath
{
    /// <summary>The mirror image of (x, y) across the infinite line through (x1, y1) and (x2, y2).</summary>
    /// <exception cref="ArgumentException">The two line points are the same point.</exception>
    public static (double X, double Y) Reflect(double x, double y, double x1, double y1, double x2, double y2)
    {
        var dx = x2 - x1;
        var dy = y2 - y1;
        var length = Math.Sqrt(dx * dx + dy * dy);
        if (!(length > 1e-12))
        {
            throw new ArgumentException("The two mirror-line points must be different points.");
        }

        dx /= length;
        dy /= length;

        var vx = x - x1;
        var vy = y - y1;
        var along = vx * dx + vy * dy;

        // Foot of the perpendicular is (x1, y1) + along * d; the image is twice the foot minus the point.
        return (x1 + 2 * along * dx - vx, y1 + 2 * along * dy - vy);
    }
}
