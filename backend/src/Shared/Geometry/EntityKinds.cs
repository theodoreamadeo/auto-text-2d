namespace Shared.Geometry;

/// <summary>
/// The fixed vocabulary of entity types Claude sees. AutoCAD has no "rectangle" or "polygon" entity:
/// those are closed polylines, so they report as "polyline".
/// </summary>
public static class EntityKinds
{
    public const string Line = "line";
    public const string Circle = "circle";
    public const string Arc = "arc";
    public const string Ellipse = "ellipse";
    public const string Polyline = "polyline";
    public const string Spline = "spline";
    public const string Hatch = "hatch";
    public const string Text = "text";
    public const string BlockReference = "block_reference";
    public const string Dimension = "dimension";
    public const string Leader = "leader";
    public const string Other = "other";

    public static readonly IReadOnlyList<string> All =
    [
        Line, Circle, Arc, Ellipse, Polyline, Spline, Hatch, Text, BlockReference, Dimension, Leader, Other,
    ];

    public static bool IsKnown(string name) => All.Contains(name);

    /// <summary>Maps an AutoCAD DXF class name (e.g. "LWPOLYLINE") to the vocabulary above. Unknown or null -> "other".</summary>
    public static string FromDxfName(string? dxfName)
    {
        if (string.IsNullOrEmpty(dxfName))
        {
            return Other;
        }

        var name = dxfName.ToUpperInvariant();
        return name switch
        {
            "LINE" => Line,
            "CIRCLE" => Circle,
            "ARC" => Arc,
            "ELLIPSE" => Ellipse,
            "LWPOLYLINE" or "POLYLINE" => Polyline,
            "SPLINE" => Spline,
            "HATCH" => Hatch,
            "TEXT" or "MTEXT" => Text,
            "INSERT" => BlockReference,
            // MULTILEADER is what create_leader makes; LEADER is the older single-line leader.
            "MULTILEADER" or "LEADER" => Leader,
            // All dimension flavors report "DIMENSION"; newer ones carry a prefix (ARC_DIMENSION, LARGE_RADIAL_DIMENSION).
            _ when name == "DIMENSION" || name.EndsWith("_DIMENSION", StringComparison.Ordinal) => Dimension,
            _ => Other,
        };
    }
}
