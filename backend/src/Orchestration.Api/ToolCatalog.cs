using System.Text.Json;
using Anthropic.Models.Messages;
using Shared.Geometry;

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
        SplineTool(),
        HatchTool(),
        TextTool(),
        DimensionTool(),
        LeaderTool(),
        ListEntitiesTool(),
        GetEntitiesTool(),
        GetDrawingInfoTool(),
        EraseEntitiesTool(),
        TransformEntitiesTool(),
        EditTextTool(),
        OffsetEntityTool(),
        TrimEntityTool(),
        ExtendEntityTool(),
        FilletEntitiesTool(),
        FilletPolylineTool(),
        ChamferEntitiesTool(),
        ChamferPolylineTool(),
        BreakEntityTool(),
        SetLayerTool(),
        MoveToLayerTool(),
        DeleteLayerTool(),
        PickFromDrawingTool(),
        GetSelectionTool(),
        TrimInteractiveTool(),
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

    private static ToolUnion SplineTool() => Define(
        "create_spline",
        "Draw a smooth curve (a spline) that passes exactly through the points you give, in order: rivers, contours, wavy or organic lines, a smooth blob when closed. " +
        "Use at least 3 points, up to 500; give enough of them (5 or more for a gentle S-curve) and space them fairly evenly, because a curve through " +
        "very unevenly spaced points can loop or overshoot (the result's note says when it does; then redo it with better points). " +
        "Set closed=true for a smooth closed loop that joins the last point back to the first; do NOT repeat the first point at the end. " +
        "For a straight line use create_line and for a polyline with sharp corners use create_polyline. " +
        "A spline can be moved, copied, rotated, scaled, mirrored and erased with transform_entities and erase_entities, offset with offset_entity and trimmed with trim_entity (break_entity and extend_entity do not work on splines).",
        new()
        {
            ["points"] = Json(new
            {
                type = "array",
                minItems = 3,
                maxItems = 500,
                items = new
                {
                    type = "array",
                    items = new { type = "number" },
                    minItems = 2,
                    maxItems = 2,
                },
                description = "The points the curve passes through, in order, as [[x, y], [x, y], ...] in drawing units. At least 3.",
            }),
            ["closed"] = Json(new
            {
                type = "boolean",
                description = "If true, the curve is closed: it continues smoothly from the last point back to the first. Default false.",
            }),
        },
        "points");

    private static ToolUnion HatchTool() => Define(
        "create_hatch",
        "Fill an area with a solid colour or a hatch pattern, like AutoCAD's HATCH. Say WHAT to fill in one of two ways. " +
        "(1) 'handles': closed shapes given by handle: a circle, an ellipse, a closed polyline (a rectangle or polygon is one) or a closed spline. " +
        "Give the OUTER shape first; a later shape that lies inside it becomes a hole (a ring is the outer circle then the inner circle). " +
        "Lines, arcs and open polylines cannot be given this way. " +
        "(2) 'pointInside': one point [x, y] inside the area, like clicking inside a room: AutoCAD finds the closed area around the point, even when it is " +
        "made of separate lines and arcs (a rectangle of four lines, a room with a column, which is left unfilled). Choose a point clearly inside, not on a line. " +
        "If there is a gap in the walls, or the point is outside, it is refused with a reason. Closed ellipses and splines are not found this way (use 'handles'). " +
        "Never give both. To fill where the user points, call pick_from_drawing (mode point) first and pass its point as 'pointInside'. " +
        "'pattern' is SOLID by default (a plain fill in the 'color' you pass, otherwise the layer's colour), or a pattern name: ANSI31 diagonal lines, " +
        "ANSI37 crosshatch, ANSI32 steel, LINE, NET, DOTS, EARTH, GRASS, BRICK, HONEY, CROSS, STEEL, ZIGZAG, GRAVEL; a name this AutoCAD does not have is refused. " +
        "'scale' multiplies the pattern's spacing. The ANSI line patterns are 3.175 apart at scale 1 in a METRIC drawing but only 0.125 apart in an IMPERIAL one " +
        "(get_drawing_info reports which as 'measurement'), so the same scale is about 25 times denser in an imperial drawing. " +
        "The best choice is to OMIT 'scale': one is then chosen from the shape's size, putting the lines about 3 percent of its smaller side apart, and the result tells you what was used. " +
        "If you set it yourself, work it out from the spacing: scale = 0.03 x the shape's smaller dimension / the spacing at scale 1. " +
        "A scale far too small is refused as too dense, and one too large for the shape (no lines fit) is refused too; the result reports lineCount. 'angleDeg' rotates the pattern. " +
        "The fill is sent behind the other geometry, so lines and text inside a filled shape stay visible. " +
        "The hatch is NOT linked to its shapes: if they are moved or changed later the hatch stays behind. To change the pattern or scale, erase the hatch and create a new one. " +
        "It can be moved, copied, rotated, scaled, mirrored and erased with transform_entities and erase_entities.",
        new()
        {
            ["handles"] = Json(new
            {
                type = "array",
                minItems = 1,
                maxItems = 20,
                items = new { type = "string" },
                description = "Handles (hexadecimal text) of the closed shapes to fill: the outer shape first, then any shapes inside it, which become holes. Give this OR pointInside.",
            }),
            ["pointInside"] = Point("A point [x, y] inside the area to fill, in drawing units (world coordinates). AutoCAD finds the closed area around it. Give this OR handles.", allow3d: false),
            ["pattern"] = Json(new
            {
                type = "string",
                description = "Optional. SOLID (default) or a pattern name such as ANSI31, ANSI37, EARTH, BRICK, HONEY, DOTS.",
            }),
            ["scale"] = Number("Optional. Pattern spacing multiplier, greater than 0. Ignored for SOLID. Omit it to have one chosen from the shape's size (recommended)."),
            ["angleDeg"] = Number("Optional. Pattern rotation in degrees counter-clockwise (default 0). Ignored for SOLID."),
        });

    private static ToolUnion TextTool() => Define(
        "create_text",
        "Add text (a label, title or note) to the drawing. It is single-line text unless the contents contain a line break or a " +
        "'width' is given, which make multi-line text that wraps. " +
        "'position' is the justification point: with the default 'bottom_left' the text sits above and to the right of it, with " +
        "'middle_center' it is centred on it (use that to label the middle of a shape). " +
        "'height' is the letter height in drawing units and is required: choose it from the drawing's size and units (get_drawing_info) " +
        "so that it is readable, roughly 1 to 2 percent of the drawing's width, and tell the user what you chose. " +
        "Contents are plain text and appear exactly as written, so do not add formatting codes. " +
        "To change text that already exists use edit_text; to move, rotate or scale it use transform_entities.",
        new()
        {
            ["contents"] = Json(new
            {
                type = "string",
                description = "The text to show, exactly as it should read. A line break starts a new line.",
            }),
            ["position"] = Point("Justification point [x, y] or [x, y, z] in drawing units.", allow3d: true),
            ["height"] = Number("Letter height in drawing units. Must be greater than 0."),
            ["rotationDeg"] = Number("Optional. Counter-clockwise rotation about the position, in degrees. Default 0."),
            ["justify"] = Json(new
            {
                type = "string",
                @enum = TextJustifyNames.All,
                description = "Optional. Which point of the text sits on 'position'. Default bottom_left.",
            }),
            ["width"] = Number("Optional. Wrap width in drawing units: longer lines wrap. Giving it makes the text multi-line. Omit for no wrapping."),
            ["style"] = Json(new
            {
                type = "string",
                description = "Optional. Name of an existing text style, for example \"Standard\". Omit for the drawing's current style. An unknown name is refused with the list of styles.",
            }),
        },
        "contents", "position", "height");

    private static ToolUnion DimensionTool() => Define(
        "create_dimension",
        "Add a dimension. 'type' chooses what it measures. " +
        "LINEAR: 'horizontal' (the X distance), 'vertical' (the Y distance) or 'aligned' (the straight distance, for slanted lines) between " +
        "'start' and 'end' (for a wall or a line, its end points). 'offset' is how far the dimension line sits from the measured points, and its sign picks the side: " +
        "horizontal, positive is ABOVE the higher point and negative BELOW the lower point; " +
        "vertical, positive is to the RIGHT of the right-most point and negative to the LEFT of the left-most; " +
        "aligned, positive is to the LEFT when looking from start to end and negative to the right. " +
        "Omit offset for 10 percent of the measured length, positive. The result gives the offset used and the dimension line's position. " +
        "ROUND: 'radius' or 'diameter' of a circle or arc, given by its 'handle' (look it up with list_entities); the text is the value with the R or diameter-sign prefix the style gives it. " +
        "'angleDeg' is the direction from the centre in which the dimension is drawn, counter-clockwise from +X degrees (default 45 on a circle, the middle of an arc; on an arc it must lie within the arc), " +
        "so choose it to point towards empty space; 'leaderLength' is the leader that carries the text (default half the radius). " +
        "ANGULAR: the angle at 'vertex' between the side that passes through 'start' and the side that passes through 'end', measured COUNTER-CLOCKWISE from start to end, " +
        "so for an interior angle give the two points in counter-clockwise order (swap them to dimension the other, reflex, angle). " +
        "For two lines meeting at a corner, vertex is the corner and start and end are the far end points of the lines. 'arcRadius' is the distance from the vertex to the dimension arc (default half the shorter side); the measurement is reported in degrees. " +
        "The text shows the measured value; 'textOverride' replaces it, and \"<>\" stands for the measured value inside other text (for example \"<> TYP\"). " +
        "The size of the text, arrows and gaps comes from the drawing's current dimension style (see get_drawing_info); " +
        "pass 'textHeight' to make this one dimension's text that tall, with the arrows and gaps scaled to match. " +
        "The result reports the text height actually drawn. " +
        "The dimension does not follow the geometry afterwards: if the measured object is moved or changed, the dimension stays behind. " +
        "To move or delete a dimension use transform_entities or erase_entities.",
        new()
        {
            ["type"] = Json(new
            {
                type = "string",
                @enum = DimensionTypes.All,
                description = "horizontal, vertical, aligned, radius, diameter or angular.",
            }),
            ["start"] = Point("Linear types: first measured point [x, y]. Angular: a point on the first side of the angle [x, y]. Not for radius or diameter.", allow3d: false),
            ["end"] = Point("Linear types: second measured point [x, y]. Angular: a point on the second side of the angle [x, y]. Not for radius or diameter.", allow3d: false),
            ["offset"] = Number("Linear types only. Signed distance from the measured points to the dimension line; the sign chooses the side (see the tool description). Omit for 10 percent of the length."),
            ["handle"] = Json(new
            {
                type = "string",
                description = "Radius and diameter only. Handle of the circle or arc to dimension.",
            }),
            ["angleDeg"] = Number("Radius and diameter only. Direction from the centre in which the dimension is drawn, in degrees counter-clockwise from +X. Omit for 45 on a circle, the middle of an arc."),
            ["leaderLength"] = Number("Radius and diameter only. Length of the leader that carries the text, in drawing units. Must be greater than 0. Omit for half the radius."),
            ["vertex"] = Point("Angular only. The corner of the angle [x, y].", allow3d: false),
            ["arcRadius"] = Number("Angular only. Distance from the vertex to the dimension arc. Must be greater than 0. Omit for half the shorter side."),
            ["textOverride"] = Json(new
            {
                type = "string",
                description = "Optional. Text to show instead of the measured value. \"<>\" stands for the measured value. Omit to show the value alone.",
            }),
            ["textHeight"] = Number("Optional. Letter height for this dimension in drawing units; arrows and gaps scale with it. Omit to use the dimension style as it is."),
        },
        "type");

    private static ToolUnion LeaderTool() => Define(
        "create_leader",
        "Add a leader: a note with a line and an arrowhead that points at something (\"label that wall\", \"call out this hole\"). " +
        "'target' is where the arrowhead points, so it must be on or at the thing being called out (get it from the drawing, do not guess). " +
        "'textPoint' is where the note goes, in clear space nearby, not on top of other geometry: the line runs straight from the target to it, " +
        "and the text starts there and runs away from the target (to the right when textPoint is right of the target, otherwise to the left). " +
        "'textHeight' is the letter height in drawing units and is required: choose it from the drawing's size and units (get_drawing_info), " +
        "roughly 1 to 2 percent of the drawing's width, and tell the user what you chose; the arrowhead is the same size. " +
        "Contents are plain text and appear exactly as written; a line break starts a new line. " +
        "A leader does not follow the geometry afterwards. To change one, erase it and create a new one; to move it use transform_entities. " +
        "For a plain label with no arrow use create_text.",
        new()
        {
            ["contents"] = Json(new
            {
                type = "string",
                description = "The note to show, exactly as it should read. A line break starts a new line.",
            }),
            ["target"] = Point("Where the arrowhead points [x, y] in drawing units.", allow3d: false),
            ["textPoint"] = Point("Where the note goes [x, y] in drawing units, in clear space beside the target.", allow3d: false),
            ["textHeight"] = Number("Letter height in drawing units (the arrowhead is the same size). Must be greater than 0."),
        },
        "contents", "target", "textPoint", "textHeight");

    // ------------------------------------------------------------------ query tools (read-only)

    private static ToolUnion ListEntitiesTool() => DefinePlain(
        "list_entities",
        "Find and list entities in the drawing (Model Space), optionally filtered by type, layer, or a rectangular window. " +
        "Use this to see what exists, to find 'that circle' / 'the last thing I drew' / 'everything on layer X', and to get " +
        "entity handles. Each entity has a handle, type, layer, color, bounding box ('bbox' = [minX, minY, maxX, maxY]) and " +
        "key properties (e.g. center and radius of a circle; closed, vertexCount and hasArcs of a polyline). " +
        "Rectangles and polygons are closed polylines (type 'polyline'; a rectangle has vertexCount 4, closed true, hasArcs false). " +
        "Results are capped: always check 'truncated' and 'total'. Use get_entities for full geometry such as polyline vertices.",
        new()
        {
            ["types"] = Json(new
            {
                type = "array",
                items = new { type = "string", @enum = EntityKinds.All.ToArray() },
                description = "Optional. Only entities of these types. Omit for all types.",
            }),
            ["layer"] = Json(new
            {
                type = "string",
                description = "Optional. Only entities on this layer (case-insensitive exact name).",
            }),
            ["window"] = Json(new
            {
                type = "array",
                items = new { type = "number" },
                minItems = 4,
                maxItems = 4,
                description = "Optional. A rectangular search area [x1, y1, x2, y2] given by any two opposite corners. " +
                              "Matching uses each entity's bounding box, so it is approximate for diagonal or curved entities.",
            }),
            ["windowMode"] = Json(new
            {
                type = "string",
                @enum = new[] { "inside", "crossing" },
                description = "Optional, with 'window'. 'inside' (default): the entity's bounding box lies entirely inside the window. " +
                              "'crossing': the bounding box overlaps or touches the window.",
            }),
            ["newestFirst"] = Json(new
            {
                type = "boolean",
                description = "Optional. Default true: most recently created first (so limit 1 is 'the last thing drawn'). False: oldest first.",
            }),
            ["limit"] = Json(new
            {
                type = "integer",
                minimum = 1,
                maximum = 200,
                description = "Optional. Maximum number of entities to return. Default 50, maximum 200.",
            }),
        });

    private static ToolUnion GetEntitiesTool() => DefinePlain(
        "get_entities",
        "Get the full details of specific entities by handle (handles come from create tools and list_entities). " +
        "Returns complete geometry: e.g. all polyline vertices and bulges, circle area and circumference, arc end points. " +
        "Ellipse arc angles are measured from the ellipse's major axis (see majorAxisAngleDeg). " +
        "Handles that cannot be resolved (typo, erased, not an entity) are reported in 'problems' while the others still return.",
        new()
        {
            ["handles"] = Json(new
            {
                type = "array",
                items = new { type = "string" },
                minItems = 1,
                maxItems = 20,
                description = "Entity handles as hexadecimal text, e.g. [\"2DE\", \"2E5\"]. 1 to 20 handles.",
            }),
        },
        "handles");

    private static ToolUnion GetDrawingInfoTool() => DefinePlain(
        "get_drawing_info",
        "Get an overview of the current drawing: file name, units (millimeters, inches, ... or 'unitless'), the current layer, " +
        "all layers (color, on/off, frozen, locked, entity count), entity counts by type, and the overall extents " +
        "[minX, minY, maxX, maxY] of everything drawn (null when the drawing is empty). " +
        "It also gives the current text style and the current dimension style: dimensionStyle.nominalTextHeight is how tall the text of a " +
        "new dimension will come out (compare it with the drawing's size before you dimension), and fixedTextStyleHeight or annotative " +
        "say when that number may not be honoured. " +
        "'measurement' is \"metric\" or \"imperial\": which hatch pattern file the drawing uses, so how dense a hatch pattern is at a given scale. " +
        "Call this to learn the drawing's units before interpreting sizes like 'mm' or 'inches', or to answer 'what's in the drawing?'.",
        new());

    // ------------------------------------------------------------------ modify tools

    private static ToolUnion EraseEntitiesTool() => DefinePlain(
        "erase_entities",
        "Permanently delete existing entities by handle. Look the entities up first (list_entities / get_entities) and use " +
        "those handles; never guess them. Every handle is checked before anything is erased, so one bad handle erases nothing. " +
        "Entities on a locked layer cannot be erased (if the user agrees, unlock the layer with set_layer first). The user can undo with Ctrl+Z. " +
        "Before erasing 'everything', more than about 10 entities, or anything ambiguous, tell the user exactly what will be erased and confirm first.",
        new()
        {
            ["handles"] = Json(new
            {
                type = "array",
                items = new { type = "string" },
                minItems = 1,
                maxItems = 200,
                description = "Entity handles (hexadecimal text, e.g. \"2DE\") to erase. 1 to 200 per call.",
            }),
        },
        "handles");

    // ------------------------------------------------------------------ layer tools

    private static ToolUnion SetLayerTool() => DefinePlain(
        "set_layer",
        "Change layers: make one, show or hide it, freeze or thaw it, lock or unlock it, recolour it, rename it, or make it the current layer " +
        "(the one new objects are drawn on). Pass 'names' (1 to 50 layers) and any of the settings; the same settings are applied to every name, " +
        "so 'turn off WALLS, DOORS and WINDOWS' is one call. Look the names up first with get_drawing_info: a layer that does not exist is refused " +
        "(with similar names) unless you pass create true, so a typo cannot make a stray layer. " +
        "'on' false hides a layer (its objects stay); 'frozen' true also hides it and skips it when regenerating; 'locked' true keeps the objects visible " +
        "but refuses every edit to them. 'current' true makes one layer current: it must not be frozen (pass frozen false in the same call to thaw it first), " +
        "and the current layer cannot be frozen. 'newName' renames one layer (layer 0 cannot be renamed). 'color' is an AutoCAD color index 1 to 255. " +
        "A locked layer is the usual reason an edit is refused: unlock it ONLY when the user asks or agrees, say that you did, and offer to lock it again afterwards. " +
        "Layers of attached drawings (names with a vertical bar) cannot be changed. The result lists each layer as it is now. The user can undo with Ctrl+Z.",
        new()
        {
            ["names"] = Json(new
            {
                type = "array",
                items = new { type = "string" },
                minItems = 1,
                maxItems = 50,
                description = "Layer names to change, 1 to 50. The same settings are applied to each.",
            }),
            ["create"] = Json(new
            {
                type = "boolean",
                description = "Optional. true = make any layer in 'names' that does not exist yet. Default false: a missing layer is refused.",
            }),
            ["color"] = Json(new
            {
                type = "integer",
                minimum = 1,
                maximum = 255,
                description = "Optional. AutoCAD color index: 1 red, 2 yellow, 3 green, 4 cyan, 5 blue, 6 magenta, 7 white/black.",
            }),
            ["on"] = Json(new { type = "boolean", description = "Optional. true = visible, false = turned off (hidden)." }),
            ["frozen"] = Json(new { type = "boolean", description = "Optional. true = frozen (hidden), false = thawed. The current layer cannot be frozen." }),
            ["locked"] = Json(new { type = "boolean", description = "Optional. true = locked (objects cannot be edited), false = unlocked." }),
            ["current"] = Json(new { type = "boolean", description = "Optional. Only true is allowed: make this the current layer. One layer per call; it must not be frozen." }),
            ["newName"] = Json(new { type = "string", description = "Optional. Rename the layer to this. One layer per call; cannot contain < > / \\ \" : ; ? * | , = or `." }),
        },
        "names");

    private static ToolUnion MoveToLayerTool() => DefinePlain(
        "move_to_layer",
        "Move existing entities onto another layer, by handle. Look the entities up first (list_entities / get_entities) and use those handles; " +
        "never guess them. The target layer is created if it does not exist, like the layer argument of the create tools. " +
        "Handles do not change. If any entity that would move sits on a locked layer, nothing moves and every such entity is named: " +
        "unlock that layer with set_layer only if the user agrees. Entities already on the layer are left alone and counted. " +
        "If the target layer is off or frozen, the result says the moved objects are now hidden. The user can undo with Ctrl+Z.",
        new()
        {
            ["handles"] = Json(new
            {
                type = "array",
                items = new { type = "string" },
                minItems = 1,
                maxItems = 200,
                description = "Entity handles (hexadecimal text, e.g. \"2DE\") to move. 1 to 200 per call.",
            }),
            ["layer"] = Json(new { type = "string", description = "The layer to move them to, e.g. \"WALLS\". Created if it does not exist." }),
        },
        "handles",
        "layer");

    private static ToolUnion DeleteLayerTool() => DefinePlain(
        "delete_layer",
        "Delete one layer. It must be EMPTY: a layer with objects on it, the current layer, layer 0, Defpoints, a layer used by a block definition " +
        "or layout, and a layer of an attached drawing are all refused with the reason, and nothing is changed. It never erases objects to make room: " +
        "to delete a layer that has objects, first move them (move_to_layer) or, if the user says so, erase them (erase_entities). " +
        "The user can undo with Ctrl+Z.",
        new()
        {
            ["name"] = Json(new { type = "string", description = "The layer to delete, as listed by get_drawing_info." }),
        },
        "name");

    private static ToolUnion TransformEntitiesTool() => DefinePlain(
        "transform_entities",
        "Move, copy, rotate, scale or mirror existing entities by handle, in one call. Choose the action with 'op'. " +
        "'move' needs displacement. 'copy' needs displacement and optionally count (copies at 1x, 2x, ... count x the displacement, " +
        "which makes a row of copies). 'rotate' needs angleDeg and optionally basePoint. 'scale' needs factor and optionally basePoint. " +
        "'mirror' needs mirrorLineStart and mirrorLineEnd and optionally keepOriginal. " +
        "move, rotate, scale and mirror-with-keepOriginal=false change the entities IN PLACE and keep their handles. " +
        "copy and mirror-with-keepOriginal=true leave the originals alone and create NEW entities (their new handles are returned). " +
        "All handles are checked before anything changes, so one bad handle changes nothing. Entities on a locked layer are refused. " +
        "The result lists the affected/created handles and the new state of up to 20 of them.",
        new()
        {
            ["handles"] = Json(new
            {
                type = "array",
                items = new { type = "string" },
                minItems = 1,
                maxItems = 200,
                description = "Entity handles (hexadecimal text) to transform. 1 to 200 per call.",
            }),
            ["op"] = Json(new
            {
                type = "string",
                @enum = new[] { "move", "copy", "rotate", "scale", "mirror" },
                description = "The transformation to apply.",
            }),
            ["displacement"] = Point("move/copy: how far to move, as [dx, dy] in drawing units (e.g. [50, 0] = 50 to the right). Must not be [0, 0].", allow3d: false),
            ["count"] = Json(new
            {
                type = "integer",
                minimum = 1,
                maximum = 100,
                description = "copy only: number of copies. Copy k is displaced by k x displacement. Default 1.",
            }),
            ["angleDeg"] = Number("rotate: angle in degrees, counter-clockwise positive (90 = quarter turn to the left, -90 = clockwise)."),
            ["factor"] = Number("scale: uniform scale factor, greater than 0 (2 = twice as big, 0.5 = half)."),
            ["basePoint"] = Point("rotate/scale: the fixed point [x, y] the shapes rotate or scale about. Optional: when omitted, the centre of the selected entities' combined bounding box is used (and reported back).", allow3d: false),
            ["mirrorLineStart"] = Point("mirror: first point [x, y] of the mirror line. The Y axis is the line from [0, 0] to [0, 1]; the X axis is [0, 0] to [1, 0].", allow3d: false),
            ["mirrorLineEnd"] = Point("mirror: second point [x, y] of the mirror line. Must differ from mirrorLineStart.", allow3d: false),
            ["keepOriginal"] = Json(new
            {
                type = "boolean",
                description = "mirror only. true (default): keep the originals and create mirrored copies. false: mirror the originals themselves (handles are kept).",
            }),
        },
        "handles", "op");

    private static ToolUnion EditTextTool() => DefinePlain(
        "edit_text",
        "Change existing text in place: its contents, its letter height and/or its rotation. The handle stays the same. " +
        "New contents REPLACE all the old text and its formatting. Single-line text cannot take a line break: erase it and create new " +
        "text with create_text instead. Find the handle with list_entities (types [\"text\"]). " +
        "Rotation is the final absolute angle, not a change. To move, copy, scale or mirror text use transform_entities; to remove it use erase_entities.",
        new()
        {
            ["handle"] = Json(new { type = "string", description = "Handle of the text to change, e.g. \"2DE\"." }),
            ["contents"] = Json(new { type = "string", description = "Optional. The new text, replacing the old. Plain text, shown exactly as written." }),
            ["height"] = Number("Optional. New letter height in drawing units. Must be greater than 0."),
            ["rotationDeg"] = Number("Optional. New absolute rotation in degrees counter-clockwise from +X (0 = horizontal reading left to right)."),
        },
        "handle");

    private static ToolUnion OffsetEntityTool() => DefinePlain(
        "offset_entity",
        "Create a parallel copy of a curve (line, arc, circle, ellipse, polyline, spline) at a given distance, like AutoCAD's OFFSET. " +
        "The original is left untouched and the new entity gets the same layer and color. " +
        "Use 'sidePoint' to say which side: give any point clearly on the side the offset should go to " +
        "(a point inside a closed shape = offset inward; a point outside = offset outward; a point above a horizontal line = offset upward). " +
        "A sidePoint lying on the entity is rejected. An inward offset cannot be larger than the shape itself. " +
        "Rectangles and polygons are closed polylines, so offsetting them gives a larger or smaller copy of the same shape.",
        new()
        {
            ["handle"] = Json(new
            {
                type = "string",
                description = "Handle (hexadecimal text) of the curve to offset.",
            }),
            ["distance"] = Number("Offset distance in drawing units. Must be greater than 0."),
            ["sidePoint"] = Point("A point [x, y] clearly on the side the offset should go to (not on the entity itself).", allow3d: false),
        },
        "handle", "distance", "sidePoint");

    private static ToolUnion TrimEntityTool() => DefinePlain(
        "trim_entity",
        "Trim (cut away) part of ANY curve where other curves cross it, like AutoCAD's TRIM: lines, arcs, circles, rectangles and other " +
        "polylines, polygons, ellipses, splines. You choose the part by a point, so the user does not have to click: describe the part, " +
        "work out a point on it, and call this. (If you cannot tell which part the user means, use trim_interactive so they click.) " +
        "'pickPoint' must be a point ON THE PART TO REMOVE (the piece you would click on in AutoCAD), NOT the part to keep. " +
        "The entity is cut at every point where a boundary curve crosses it, the piece containing pickPoint is deleted, and the other pieces stay. " +
        "'boundaryHandles' lists the curves to trim against; omit it to trim against every other visible curve that overlaps the entity. " +
        "Lines, arcs and open polylines are trimmed by our own exact engine; every other shape is trimmed by AutoCAD's own TRIM command (the result's " +
        "'engine' says which). Either way the result lists what changed in 'erased', 'created' and 'modified' (a circle cut into an arc: the circle is " +
        "erased and an arc is created; AutoCAD's TRIM may instead shorten an entity in place, which shows in 'modified' and keeps its handle). " +
        "IMPORTANT: handles can change, so use the handles in the result, not the old one. " +
        "Fails and changes NOTHING (everything is rolled back) if no boundary crosses the entity, if pickPoint is exactly on a cut point, if the entity is on a locked layer, " +
        "or if AutoCAD cannot do it right now. A circle needs at least two crossing points to be trimmed.",
        new()
        {
            ["handle"] = Json(new
            {
                type = "string",
                description = "Handle (hexadecimal text) of the curve to trim (line, arc, circle, polyline, ellipse, spline).",
            }),
            ["pickPoint"] = Point("A point [x, y] on the piece to REMOVE. It does not need to be exactly on the entity: the nearest piece is removed.", allow3d: false),
            ["boundaryHandles"] = Json(new
            {
                type = "array",
                items = new { type = "string" },
                minItems = 1,
                maxItems = 200,
                description = "Optional. Handles of the curves (line, arc, circle, ellipse, polyline, spline) to trim against. Omit to use every other visible curve overlapping the entity.",
            }),
        },
        "handle", "pickPoint");

    private static ToolUnion ExtendEntityTool() => DefinePlain(
        "extend_entity",
        "Lengthen one end of a line, arc or OPEN polyline until it meets another curve, like AutoCAD's EXTEND. The user does not have to click: " +
        "you say which entity and which end, and it grows in a straight line (or along the arc's circle) up to the NEAREST boundary curve it would reach. " +
        "'end' is 'start' or 'end': the entity's own start or end point, as get_entities reports them (a line's startPoint or endPoint); " +
        "work out which end points toward the boundary the user means. " +
        "'boundaryHandles' lists the curves to extend up to; omit it to use every other visible curve in the drawing, and the end stops at the nearest. " +
        "Only a boundary that actually lies in the path of the extension counts: a curve that would only be reached by imagining it longer does not. " +
        "The entity keeps its handle (it is changed in place), so the result lists it under 'modified'; check 'erased', 'created' and 'modified' before telling the user what happened. " +
        "Fails and changes NOTHING (everything is rolled back) if no boundary lies in the path, if the entity is closed (a circle, a rectangle or other closed polyline has no ends), " +
        "if it is on a locked layer, if AutoCAD extended the wrong end or stopped short of a boundary, or if AutoCAD cannot do it right now.",
        new()
        {
            ["handle"] = Json(new
            {
                type = "string",
                description = "Handle (hexadecimal text) of the line, arc or open polyline to extend.",
            }),
            ["end"] = Json(new
            {
                type = "string",
                @enum = new[] { "start", "end" },
                description = "Which end to lengthen: the entity's start point or its end point. A line's start is its startPoint, its end is its endPoint; " +
                              "an arc starts at its startAngleDeg and runs counter-clockwise to its endAngleDeg; a polyline starts at its first vertex and ends at its last.",
            }),
            ["boundaryHandles"] = Json(new
            {
                type = "array",
                items = new { type = "string" },
                minItems = 1,
                maxItems = 200,
                description = "Optional. Handles of the curves (line, arc, circle, ellipse, polyline, spline) to extend up to. Omit to use every other visible curve.",
            }),
        },
        "handle", "end");

    private const string KeepPointNote =
        "A point ON THE PART TO KEEP (the part you would click in AutoCAD), not the part that will be cut away. " +
        "It does not need to be exactly on the entity: the nearest point of the entity is used.";

    private static ToolUnion FilletEntitiesTool() => DefinePlain(
        "fillet_entities",
        "Round the corner between two curves with an arc of a given radius, like AutoCAD's FILLET. Works on lines, arcs and polylines " +
        "(circles, ellipses and splines are not supported). By default both entities are trimmed or extended so they meet the arc; " +
        "radius 0 makes a sharp corner (both are cut or extended to meet exactly, no arc). The user does not have to click. " +
        "'firstPoint' and 'secondPoint' say which part of each entity to KEEP, like clicking the part you keep. " +
        "Leave both out ONLY when two straight lines meet at a corner (or nearly do, with a small gap): the middle of each is used, so each is kept whole. " +
        "For an arc or a polyline BOTH points are required, because the middle of an arc or of a whole polyline says nothing about which corner or segment is meant. " +
        "You MUST also give both when two lines cross each other or one ends in the middle of the other (even with a gap), because then there are several corners and only the points say which one; " +
        "you get an error if they are missing. A point exactly at the corner is refused. To round one corner of a polyline (a rectangle's corner, say), pass the polyline's handle as BOTH 'first' and 'second' " +
        "and give a point on each of the two neighbouring segments that meet there. To round EVERY corner of a polyline at once use fillet_polyline. " +
        "Parallel lines are refused. Straight lines and arcs that are trimmed or extended keep their handles ('modified'); the new arc is in 'created'; " +
        "polylines absorb the arc and stay 'modified'. Check 'erased', 'created' and 'modified' before telling the user what happened. " +
        "Fails and changes NOTHING (everything is rolled back) if the radius is too large for the entities, if they cannot be made to meet, " +
        "if AutoCAD picked a different object than you meant, if an entity is on a locked layer, or if AutoCAD cannot do it right now.",
        new()
        {
            ["first"] = Json(new { type = "string", description = "Handle (hexadecimal text) of the first line, arc or polyline." }),
            ["second"] = Json(new
            {
                type = "string",
                description = "Handle of the second line, arc or polyline. The SAME handle as 'first' rounds the corner between two segments of one polyline (then both points are required).",
            }),
            ["radius"] = Number("Fillet radius in drawing units, 0 or more. 0 = a sharp corner."),
            ["firstPoint"] = Point("Optional. " + KeepPointNote, allow3d: false),
            ["secondPoint"] = Point("Optional. " + KeepPointNote, allow3d: false),
            ["trim"] = Json(new
            {
                type = "boolean",
                description = "Optional, default true: trim or extend both entities to the arc. false = leave them as they are and only add the arc (needs two different entities and a radius above 0).",
            }),
        },
        "first", "second", "radius");

    private static ToolUnion FilletPolylineTool() => DefinePlain(
        "fillet_polyline",
        "Round EVERY corner of one polyline at once with an arc of a given radius, like AutoCAD's FILLET with its Polyline option: " +
        "use it for \"round all the corners\" of a polyline, a rectangle or a polygon. The polyline keeps its handle (it is changed in place, so it is listed under 'modified'). " +
        "A corner whose segments are too short for the radius is left sharp; read 'vertexCount' and 'hasArcs' in the result to see how many corners were rounded. " +
        "To round only one corner use fillet_entities. Fails and changes NOTHING (rolled back) if no corner could be rounded, if the entity is not a polyline, " +
        "if it is on a locked layer, or if AutoCAD cannot do it right now.",
        new()
        {
            ["handle"] = Json(new { type = "string", description = "Handle (hexadecimal text) of the polyline (a rectangle or polygon is one)." }),
            ["radius"] = Number("Fillet radius in drawing units. Must be greater than 0."),
        },
        "handle", "radius");

    private static ToolUnion ChamferEntitiesTool() => DefinePlain(
        "chamfer_entities",
        "Bevel the corner between two straight lines or polylines with a straight cut, like AutoCAD's CHAMFER (arcs and circles cannot be chamfered). " +
        "'distance1' is how far back from the corner the cut starts along the FIRST entity and 'distance2' along the SECOND (default: the same as distance1). " +
        "Both 0 makes a sharp corner (both are cut or extended to meet exactly). By default both entities are trimmed or extended to the chamfer. The user does not have to click. " +
        "'firstPoint' and 'secondPoint' say which part of each entity to KEEP, like clicking the part you keep. " +
        "Leave both out ONLY when two straight lines meet at a corner (or nearly do, with a small gap): the middle of each is used. For a polyline BOTH points are required. " +
        "You MUST also give both when two lines cross each other or one ends in the middle of the other (even with a gap); you get an error if they are missing. A point exactly at the corner is refused. " +
        "To chamfer one corner of a polyline, pass its handle as BOTH 'first' and 'second' and give a point on each of the two neighbouring segments that meet there; " +
        "to chamfer EVERY corner use chamfer_polyline. Parallel lines are refused. Lines that are trimmed or extended keep their handles ('modified'); the new bevel line is in 'created'; " +
        "polylines absorb it and stay 'modified'. Check 'erased', 'created' and 'modified' before telling the user what happened. " +
        "Fails and changes NOTHING (everything is rolled back) if a distance is too large for the entities, if they cannot be made to meet, " +
        "if AutoCAD picked a different object than you meant, if an entity is on a locked layer, or if AutoCAD cannot do it right now.",
        new()
        {
            ["first"] = Json(new { type = "string", description = "Handle (hexadecimal text) of the first line or polyline." }),
            ["second"] = Json(new
            {
                type = "string",
                description = "Handle of the second line or polyline. The SAME handle as 'first' bevels the corner between two segments of one polyline (then both points are required).",
            }),
            ["distance1"] = Number("Distance back from the corner along the FIRST entity, in drawing units, 0 or more."),
            ["distance2"] = Number("Optional. Distance along the SECOND entity, 0 or more. Omit to use distance1."),
            ["firstPoint"] = Point("Optional. " + KeepPointNote, allow3d: false),
            ["secondPoint"] = Point("Optional. " + KeepPointNote, allow3d: false),
            ["trim"] = Json(new
            {
                type = "boolean",
                description = "Optional, default true: trim or extend both entities to the chamfer. false = leave them as they are and only add the chamfer line (needs two different entities and a distance above 0).",
            }),
        },
        "first", "second", "distance1");

    private static ToolUnion ChamferPolylineTool() => DefinePlain(
        "chamfer_polyline",
        "Bevel EVERY corner of one polyline at once, like AutoCAD's CHAMFER with its Polyline option: use it for \"chamfer all the corners\" of a polyline, rectangle or polygon. " +
        "'distance1' is measured along the first segment of each corner and 'distance2' along the second (default: the same as distance1). " +
        "The polyline keeps its handle (it is changed in place, so it is listed under 'modified'). A corner whose segments are too short for the distances is left sharp; " +
        "read 'vertexCount' in the result to see how many corners were cut. To chamfer only one corner use chamfer_entities. " +
        "Fails and changes NOTHING (rolled back) if no corner could be chamfered, if the entity is not a polyline, if it is on a locked layer, or if AutoCAD cannot do it right now.",
        new()
        {
            ["handle"] = Json(new { type = "string", description = "Handle (hexadecimal text) of the polyline (a rectangle or polygon is one)." }),
            ["distance1"] = Number("Distance back from each corner along its first segment, in drawing units. Must be greater than 0."),
            ["distance2"] = Number("Optional. Distance along the second segment of each corner. Omit to use distance1. Must be greater than 0."),
        },
        "handle", "distance1");

    private static ToolUnion BreakEntityTool() => DefinePlain(
        "break_entity",
        "Cut a gap out of a line, arc, circle or polyline between two points, or split an open entity in two at one point, like AutoCAD's BREAK. The user does not have to click: " +
        "you give the points as coordinates and they are used EXACTLY (they are projected onto the entity if they are not exactly on it, but a point far from the entity is refused). " +
        "Two points ('firstPoint' and 'secondPoint'): the part of the entity between them is removed. For a line, arc or open polyline the order of the two points does not matter; " +
        "the entity keeps its handle for ONE of the two pieces ('modified') and the other piece is a NEW entity ('created'), so use the handles in the result; a gap that reaches an end just shortens the entity. " +
        "For a CLOSED shape (a circle, or a closed polyline such as a rectangle) the ORDER MATTERS: the part removed runs FORWARD from firstPoint to secondPoint, which is COUNTER-CLOCKWISE for a circle " +
        "(for a polyline, in the direction its vertices run). Example: on a circle centred at the origin with radius r, firstPoint (r, 0) and secondPoint (0, r) removes the upper-right quarter (0 to 90 degrees) and keeps the other three, " +
        "while firstPoint (0, r) and secondPoint (r, 0) removes the other three quarters (90 round to 360 degrees) and keeps only that upper-right quarter. A circle becomes an ARC (the circle is 'erased', a new arc is 'created'); " +
        "a closed polyline becomes an open polyline (still the same handle, 'modified'). " +
        "One point only ('firstPoint' alone): the entity is split at that point with no gap, into two pieces; this works only for an open entity (line, arc, open polyline) and the point must not be at an end. " +
        "A closed shape needs two points. Both points at the two ends of an open entity would remove all of it: use erase_entities instead. Ellipses and splines are not supported. " +
        "The result lists 'erased', 'created' and 'modified' handles and describes the pieces; check them before telling the user what happened. " +
        "The result is checked against the request and fails and changes NOTHING (everything is rolled back) if AutoCAD did not break exactly where asked, " +
        "if the entity is on a locked layer, or if AutoCAD cannot do it right now.",
        new()
        {
            ["handle"] = Json(new { type = "string", description = "Handle (hexadecimal text) of the line, arc, circle or lightweight polyline to break." }),
            ["firstPoint"] = Point("Where the break starts, as world [x, y]. Projected onto the entity.", allow3d: false),
            ["secondPoint"] = Point(
                "Optional. Where the break ends, as world [x, y]. Omit to split an open entity at firstPoint with no gap. " +
                "Required for a circle or a closed polyline, where the part removed runs forward (counter-clockwise for a circle) from firstPoint to secondPoint.",
                allow3d: false),
        },
        "handle", "firstPoint");

    // ------------------------------------------------------------------ interactive tools (wait for the user)

    private static ToolUnion PickFromDrawingTool() => DefinePlain(
        "pick_from_drawing",
        "Ask the user to CLICK in the AutoCAD drawing, and wait for the click. Use it when the user refers to a position or an object " +
        "without giving coordinates or a description you can resolve (\"here\", \"there\", \"this one\", \"where I click\") and you cannot " +
        "work it out from the drawing. Do NOT use it when the user gave coordinates, or when you can find the target yourself with " +
        "list_entities / get_entities, or when they already selected objects (use get_selection). " +
        "Modes: 'point' = one clicked location, returned as world coordinates 'point' [x, y]. " +
        "'entity' = ONE clicked object: returns its 'handle', where it was clicked ('point') and a description ('entity'). " +
        "This is how to get both the target and the part to remove for trim_entity: pass the returned 'handle' as handle and the " +
        "returned 'point' as pickPoint. " +
        "'entities' = several objects the user clicks or window-selects and then finishes with Enter or right-click: returns 'count', " +
        "'handles' (up to 200) and descriptions of the first 20 ('entities'). " +
        "For 'entity' and 'entities', 'allowedTypes' limits what may be picked (e.g. [\"line\"]); a wrong object makes AutoCAD ask again. " +
        "The 'prompt' is shown to the user on AutoCAD's command line and in the chat window, so write it as a short instruction " +
        "(e.g. \"Click the part of the line to remove\"). The AutoCAD window is brought to the front. " +
        "This blocks until the user is done, so ask only for what you truly need, one pick at a time. " +
        "The result's 'status' is always one of: 'picked'; 'cancelled' (the user pressed Esc or right-clicked, or no suitable object was clicked); " +
        "'timeout' (no click in time); 'busy' (AutoCAD could not take a pick: a command is running, a layout is showing). " +
        "Anything other than 'picked' is a normal outcome, not a failure: tell the user and, at most once, offer to ask again. " +
        "The pick changes nothing in the drawing.",
        new()
        {
            ["mode"] = Json(new
            {
                type = "string",
                @enum = new[] { "point", "entity", "entities" },
                description = "What to ask for. 'point': one clicked location. 'entity': one clicked object (handle + click point). 'entities': several selected objects.",
            }),
            ["prompt"] = Json(new
            {
                type = "string",
                description = "The instruction shown to the user, one short sentence, e.g. \"Click the part of the line to remove\".",
            }),
            ["allowedTypes"] = Json(new
            {
                type = "array",
                items = new { type = "string", @enum = EntityKinds.All.ToArray() },
                description = "Optional, for 'entity' and 'entities': only objects of these types may be picked. Rectangles and polygons are 'polyline'. Omit to allow anything.",
            }),
            ["timeoutSeconds"] = Json(new
            {
                type = "integer",
                minimum = 5,
                maximum = 300,
                description = "Optional. How long to wait for the click before giving up. Default 120.",
            }),
        },
        "mode", "prompt");

    private static ToolUnion GetSelectionTool() => DefinePlain(
        "get_selection",
        "Read what the user has ALREADY selected in AutoCAD (highlighted objects), without asking them to click anything. " +
        "Use it when the user says \"the selected ones\", \"what I selected\", \"these\" and may have selected objects themselves. " +
        "Returns 'count', the 'handles' (up to 200, Model Space) and descriptions of the first 20. An empty selection is a normal result " +
        "(count 0, with a 'note'): then ask the user to select objects or use pick_from_drawing. Reading the selection does not change it.",
        new());

    private static ToolUnion TrimInteractiveTool() => DefinePlain(
        "trim_interactive",
        "Let the USER trim in AutoCAD by clicking: starts AutoCAD's own TRIM command and waits while they click each part to remove. " +
        "It works on EVERY shape AutoCAD can trim, including circles, rectangles and other closed polylines, polygons, ellipses and splines. " +
        "The user clicks as many parts as they like, then finishes with right-click or Enter; Esc stops. " +
        "Use it when the user wants to trim by clicking or says they want to trim it themselves, or when you cannot tell which part they mean. " +
        "When you can identify the entity and a point on the part to remove, trim_entity does the same without any clicks, for every shape: prefer it. " +
        "'boundaryHandles' are the cutting edges (a good idea when the user named them); omit it to cut against every visible curve. " +
        "CAUTION: in AutoCAD's quick TRIM mode, clicking an object that crosses nothing may delete it. " +
        "This blocks until the user is done (default up to 5 minutes). " +
        "The result's 'status' is 'done', 'cancelled' (Esc), 'timeout', 'busy' (AutoCAD could not start TRIM) or 'failed'. " +
        "Native TRIM is NOT all-or-nothing: cuts made before an Esc or a timeout STAY. The result always lists 'erased', 'created' and 'modified' " +
        "handles (a circle cut into an arc: the circle is erased and an arc is created; the end of a line trimmed off: the line is modified and keeps its handle). " +
        "Never tell the user that nothing changed unless all three lists are empty, and use these handles from now on instead of the old ones. " +
        "OTHER COMMANDS: 'command' (default 'trim') makes the user drive a different AutoCAD command by clicking, with the same result shape. " +
        "'extend': they click each object near the end that should grow ('boundaryHandles' optional, as for trim). " +
        "'fillet' / 'chamfer': they click the first object, then the second, each on the part to KEEP; you must give 'radius' (fillet) or 'distance1' (chamfer, 'distance2' optional) because they cannot type it; " +
        "for a chamfer the first click gets distance1 and the second distance2. One corner per call. " +
        "'fillet_polyline' / 'chamfer_polyline': they click ONE polyline and EVERY corner is rounded or chamfered (radius / distances must be above 0). " +
        "'break': they click the object where the gap should start (that click picks the object and is the first break point), then click where it should end; on a circle or a closed polyline the part removed runs from the first click forward (counter-clockwise on a circle). " +
        "To split an open object at one point, use pick_from_drawing (mode 'entity') and then break_entity with only firstPoint. " +
        "Positions are only as exact as the user's clicks: read the described pieces in the result before you state coordinates. " +
        "PREFER the scripted tools (trim_entity, extend_entity, fillet_entities, fillet_polyline, chamfer_entities, chamfer_polyline, break_entity) whenever you can identify the entities and the points from the drawing: they need no clicks. " +
        "Use this tool when the user says to do it by clicking, says \"this corner\", \"here\", \"that one\" and you cannot tell which, or wants to choose the parts themselves. " +
        "A radius or distance that is too large, or objects that cannot meet, usually leave all three lists empty (AutoCAD may also ask the user again, and Esc then gives status 'cancelled'): tell the user and suggest a smaller value.",
        new()
        {
            ["command"] = Json(new
            {
                type = "string",
                @enum = new[] { "trim", "extend", "fillet", "fillet_polyline", "chamfer", "chamfer_polyline", "break" },
                description = "Optional, default 'trim'. Which AutoCAD command the user drives by clicking.",
            }),
            ["radius"] = Number("Required for 'fillet' and 'fillet_polyline' (the user cannot type it): the fillet radius in drawing units, 0 or more (above 0 for fillet_polyline). Not allowed for other commands."),
            ["distance1"] = Number("Required for 'chamfer' and 'chamfer_polyline': the chamfer distance along the FIRST clicked object, in drawing units (above 0 for chamfer_polyline). Not allowed for other commands."),
            ["distance2"] = Number("Optional, 'chamfer' and 'chamfer_polyline' only: the distance along the SECOND clicked object. Omit to use distance1."),
            ["prompt"] = Json(new
            {
                type = "string",
                description = "Optional. A short instruction shown on AutoCAD's command line before the command starts, e.g. \"Click the parts of the circle to remove\".",
            }),
            ["boundaryHandles"] = Json(new
            {
                type = "array",
                items = new { type = "string" },
                minItems = 1,
                maxItems = 200,
                description = "Optional, 'trim' and 'extend' only. Handles of the cutting-edge (trim) or boundary (extend) curves. Omit to use every visible curve.",
            }),
            ["timeoutSeconds"] = Json(new
            {
                type = "integer",
                minimum = 30,
                maximum = 900,
                description = "Optional. How long the trim session may stay open before it is cancelled. Default 300.",
            }),
        });

    // ------------------------------------------------------------------ helpers

    /// <summary>Builds a tool without the automatic layer/color arguments: the query tools (where 'layer' is a filter) and the modify tools (which edit existing entities and do not choose a layer).</summary>
    private static ToolUnion DefinePlain(
        string name, string description, Dictionary<string, JsonElement> properties, params string[] required) =>
        Build(name, description, properties, required);

    /// <summary>Builds a create tool and adds the optional layer/color arguments every create tool shares.</summary>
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

        return Build(name, description, properties, required);
    }

    private static ToolUnion Build(
        string name, string description, Dictionary<string, JsonElement> properties, string[] required)
    {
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
