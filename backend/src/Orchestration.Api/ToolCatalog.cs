using System.Text.Json;
using Anthropic.Models.Messages;

namespace Orchestration.Api;

/// <summary>
/// The tool schemas Claude sees. Argument names are camelCase to match the wire protocol
/// (see Shared.Ipc.JsonDefaults) and the Shared/Tools/*Args records.
/// </summary>
public static class ToolCatalog
{
    public static List<ToolUnion> BuildTools() =>
    [
        LineTool(),
        CircleTool(),
        PolylineTool(),
        ArcTool(),
        EllipseTool(),
        RectangleTool(),
        PolygonTool(),
    ];

    // ------------------------------------------------------------------ create tools

    private static ToolUnion LineTool() => Define(
        "create_line",
        "Draw a straight line in the current AutoCAD drawing between two points. " +
        "Call this when the user asks to draw, create, or add a line.",
        new()
        {
            ["start"] = Point("Start point [x, y] or [x, y, z] in drawing units.", allow3d: true),
            ["end"] = Point("End point [x, y] or [x, y, z] in drawing units.", allow3d: true),
        },
        "start", "end");

    private static ToolUnion CircleTool() => Define(
        "create_circle",
        "Draw a circle in the current AutoCAD drawing from a center point and a radius. " +
        "Call this when the user asks to draw, create, or add a circle.",
        new()
        {
            ["center"] = Point("Center point [x, y] or [x, y, z] in drawing units.", allow3d: true),
            ["radius"] = Number("Circle radius in drawing units. Must be greater than 0."),
        },
        "center", "radius");

    private static ToolUnion PolylineTool() => Define(
        "create_polyline",
        "Draw a polyline (connected line and/or arc segments) through an ordered list of 2D points. " +
        "Open by default; set closed=true to join the last point back to the first. " +
        "Use this for paths and custom shapes made of several connected segments, including shapes with rounded " +
        "or arched sections (via bulges). Prefer create_rectangle or create_polygon for those standard shapes.",
        new()
        {
            ["vertices"] = Json(new
            {
                type = "array",
                minItems = 2,
                items = new
                {
                    type = "array",
                    items = new { type = "number" },
                    minItems = 2,
                    maxItems = 2,
                },
                description = "Ordered vertices as [[x, y], [x, y], ...] in drawing units. At least 2 points. " +
                              "The polyline is drawn through them in order.",
            }),
            ["bulges"] = Json(new
            {
                type = "array",
                items = new { type = "number" },
                description = "Optional. One number per vertex (same length as 'vertices'). bulges[i] shapes the segment " +
                              "from vertex i to vertex i+1: 0 = straight line; otherwise an arc where bulge = tan(arcAngle / 4). " +
                              "Examples: 1 = semicircle, 0.4142 = 90 degree arc, 0.1989 = 45 degree arc. " +
                              "Positive bends counter-clockwise (to the left of the travel direction), negative bends clockwise. " +
                              "The last entry shapes the closing segment, so it must be 0 unless closed=true. " +
                              "Omit for all-straight segments.",
            }),
            ["closed"] = Json(new
            {
                type = "boolean",
                description = "If true, the last vertex is joined back to the first. Default false.",
            }),
        },
        "vertices");

    private static ToolUnion ArcTool() => Define(
        "create_arc",
        "Draw a circular arc (part of a circle). Two ways to specify it via 'mode': " +
        "'three_point' = the arc starts at 'start', passes through 'through', and ends at 'end'; " +
        "'center_angles' = an arc of a circle given by 'center' and 'radius', running counter-clockwise from " +
        "'startAngleDeg' to 'endAngleDeg'. Use create_circle for a full circle. " +
        "AutoCAD arcs always run counter-clockwise, so in the result 'startPoint'/'endPoint' may be the reverse of the " +
        "'start'/'end' you gave if you listed the points clockwise.",
        new()
        {
            ["mode"] = Json(new
            {
                type = "string",
                @enum = new[] { "three_point", "center_angles" },
                description = "How the arc is specified.",
            }),
            ["start"] = Point("three_point mode: arc start point [x, y].", allow3d: false),
            ["through"] = Point("three_point mode: any point on the arc between start and end [x, y]. The three points must not be collinear.", allow3d: false),
            ["end"] = Point("three_point mode: arc end point [x, y].", allow3d: false),
            ["center"] = Point("center_angles mode: center of the arc's circle [x, y].", allow3d: false),
            ["radius"] = Number("center_angles mode: radius. Must be greater than 0."),
            ["startAngleDeg"] = Number("center_angles mode: start angle in degrees, counter-clockwise from the +X axis (0 = east, 90 = north)."),
            ["endAngleDeg"] = Number("center_angles mode: end angle in degrees. The arc runs counter-clockwise from the start angle to this angle, so 0 to 90 is a quarter arc in the upper-right and 90 to 0 is the other three quarters."),
        },
        "mode");

    private static ToolUnion EllipseTool() => Define(
        "create_ellipse",
        "Draw an ellipse (or an elliptical arc) from a center, a width and a height. " +
        "Width is the full size along the X direction and height the full size along Y before rotation; " +
        "either may be the larger one. Use create_circle when width equals height.",
        new()
        {
            ["center"] = Point("Center point [x, y] in drawing units.", allow3d: false),
            ["width"] = Number("Full width (diameter along the X direction before rotation). Must be greater than 0."),
            ["height"] = Number("Full height (diameter along the Y direction before rotation). Must be greater than 0."),
            ["rotationDeg"] = Number("Optional. Counter-clockwise rotation of the whole ellipse about its center, in degrees. Default 0."),
            ["startAngleDeg"] = Number("Optional, for an elliptical arc: start angle in degrees, the direction from the center to the arc's start point, counter-clockwise from the end of the width axis (0 = along the width axis). Provide together with endAngleDeg. Omit both for a full ellipse."),
            ["endAngleDeg"] = Number("Optional, for an elliptical arc: end angle in degrees, same convention as startAngleDeg. The arc runs counter-clockwise from the start angle to this angle."),
        },
        "center", "width", "height");

    private static ToolUnion RectangleTool() => Define(
        "create_rectangle",
        "Draw a rectangle as a single closed polyline, optionally rotated and optionally with rounded corners. " +
        "Call this when the user asks for a rectangle, square, box outline, or rounded rectangle.",
        new()
        {
            ["corner"] = Point("The corner the rectangle grows from, [x, y]. With rotationDeg = 0 this is the bottom-left corner.", allow3d: false),
            ["width"] = Number("Size along the X direction (before rotation). Must be greater than 0."),
            ["height"] = Number("Size along the Y direction (before rotation). Must be greater than 0. Use the same value as width for a square."),
            ["rotationDeg"] = Number("Optional. Counter-clockwise rotation about 'corner', in degrees. Default 0."),
            ["cornerRadius"] = Number("Optional. Radius of rounded corners. Default 0 (sharp corners). Cannot exceed half of the smaller side."),
        },
        "corner", "width", "height");

    private static ToolUnion PolygonTool() => Define(
        "create_polygon",
        "Draw a regular polygon (equal sides and angles: triangle, pentagon, hexagon, octagon, ...) as a single closed polyline. " +
        "Call this when the user asks for a regular polygon with N sides. For a 4-sided shape that is not a square, use create_rectangle.",
        new()
        {
            ["center"] = Point("Center point [x, y] in drawing units.", allow3d: false),
            ["sides"] = Json(new
            {
                type = "integer",
                minimum = 3,
                maximum = 1024,
                description = "Number of sides (3 = triangle, 6 = hexagon, ...).",
            }),
            ["radius"] = Number("Size of the polygon. For mode 'inscribed' this is the distance from the center to each corner; " +
                                "for 'circumscribed' it is the distance from the center to the middle of each side. Must be greater than 0."),
            ["mode"] = Json(new
            {
                type = "string",
                @enum = new[] { "inscribed", "circumscribed" },
                description = "Optional. 'inscribed' (default): the polygon's corners lie on the circle of the given radius. " +
                              "'circumscribed': the polygon's sides touch the circle of the given radius.",
            }),
            ["rotationDeg"] = Number("Optional. Direction from the center, in degrees counter-clockwise from +X (default 0): " +
                                     "to the first corner when 'inscribed', to the middle of the first side when 'circumscribed'. " +
                                     "So with rotationDeg 0, a hexagon has corners pointing left/right and a circumscribed square has flat vertical sides."),
        },
        "center", "sides", "radius");

    // ------------------------------------------------------------------ helpers

    /// <summary>Builds a tool and adds the optional layer/color arguments every create tool shares.</summary>
    private static ToolUnion Define(
        string name, string description, Dictionary<string, JsonElement> properties, params string[] required)
    {
        properties["layer"] = Json(new
        {
            type = "string",
            description = "Optional. Name of the layer to draw on, e.g. \"WALLS\". The layer is created automatically if it " +
                          "does not exist. Omit to use the drawing's current layer.",
        });
        properties["color"] = Json(new
        {
            type = "integer",
            minimum = 1,
            maximum = 255,
            description = "Optional. AutoCAD color index: 1 red, 2 yellow, 3 green, 4 cyan, 5 blue, 6 magenta, 7 white/black. " +
                          "Omit to use the layer's color.",
        });

        return new ToolUnion(new Tool
        {
            Name = name,
            Description = description,
            InputSchema = new()
            {
                Properties = properties,
                Required = [.. required],
            },
        });
    }

    private static JsonElement Json(object schema) => JsonSerializer.SerializeToElement(schema);

    private static JsonElement Number(string description) => Json(new { type = "number", description });

    private static JsonElement Point(string description, bool allow3d) => Json(new
    {
        type = "array",
        items = new { type = "number" },
        minItems = 2,
        maxItems = allow3d ? 3 : 2,
        description,
    });
}
