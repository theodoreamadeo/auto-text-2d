using System.Text.Json.Serialization;

namespace Shared.Tools;

/// <summary>
/// One entity as Claude sees it. The header is typed; the per-type geometry lives in <see cref="Properties"/>
/// (e.g. center/radius for a circle). Every value must be plain data and finite (see <c>Num</c>): results are
/// serialized AFTER the AutoCAD document lock is released, and System.Text.Json throws on NaN/Infinity.
/// </summary>
/// <param name="Handle">Hexadecimal handle, e.g. "2DE".</param>
/// <param name="Type">One of <c>EntityKinds.All</c>. Rectangles and polygons are "polyline".</param>
/// <param name="Color">"bylayer", "byblock", "aci:&lt;1-255&gt;" or "#RRGGBB".</param>
/// <param name="Bbox">[minX, minY, maxX, maxY]; omitted when AutoCAD cannot compute extents (e.g. xlines).</param>
public sealed record EntityInfo(
    string Handle,
    string Type,
    string Layer,
    string Color,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double[]? Bbox,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Dictionary<string, object?>? Properties);
