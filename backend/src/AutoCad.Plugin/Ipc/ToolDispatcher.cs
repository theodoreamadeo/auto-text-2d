using System.Text.Json;
using AutoCad.Plugin.Tools;
using Autodesk.AutoCAD.Geometry;
using Shared.Ipc;

namespace AutoCad.Plugin.Ipc;

/// <summary>
/// Routes a tool call to its handler. Each handler deserializes and validates the arguments here
/// (no AutoCAD work), then calls the matching *Tools class to do the actual drawing.
/// Handlers are split by category into ToolDispatcher.*.cs partial files.
/// </summary>
public static partial class ToolDispatcher
{
    public static object Dispatch(string tool, JsonElement args) => tool switch
    {
        "create_line" => DispatchCreateLine(args),
        "create_circle" => DispatchCreateCircle(args),
        "create_polyline" => DispatchCreatePolyline(args),
        "create_arc" => DispatchCreateArc(args),
        "create_ellipse" => DispatchCreateEllipse(args),
        "create_rectangle" => DispatchCreateRectangle(args),
        "create_polygon" => DispatchCreatePolygon(args),
        "create_text" => DispatchCreateText(args),
        "create_dimension" => DispatchCreateDimension(args),
        "create_leader" => DispatchCreateLeader(args),
        "create_spline" => DispatchCreateSpline(args),
        "create_hatch" => DispatchCreateHatch(args),
        "set_layer" => DispatchSetLayer(args),
        "move_to_layer" => DispatchMoveToLayer(args),
        "delete_layer" => DispatchDeleteLayer(args),
        "edit_text" => DispatchEditText(args),
        "list_entities" => DispatchListEntities(args),
        "get_entities" => DispatchGetEntities(args),
        "get_drawing_info" => QueryTools.GetDrawingInfo(),
        "get_selection" => QueryTools.GetSelection(),
        "erase_entities" => DispatchEraseEntities(args),
        "transform_entities" => DispatchTransformEntities(args),
        "offset_entity" => DispatchOffsetEntity(args),
        "trim_entity" => DispatchTrimEntity(args),
        "pick_from_drawing" or "trim_interactive" or "extend_entity"
            or "fillet_entities" or "fillet_polyline" or "chamfer_entities" or "chamfer_polyline" or "break_entity" => throw new InvalidOperationException(
            $"{tool} needs AutoCAD's command context (it waits for the user or runs an AutoCAD command), so it must go through the executor's interactive path, not Dispatch."),
        _ => throw new InvalidOperationException($"Unknown tool '{tool}'."),
    };

    private static T ParseArgs<T>(JsonElement args, string tool) where T : class =>
        args.Deserialize<T>(JsonDefaults.Options)
        ?? throw new InvalidOperationException($"{tool}: missing or invalid arguments.");

    /// <summary>Reads [x, y] or [x, y, z]; a missing Z is 0.</summary>
    private static Point3d RequirePoint3d(double[]? value, string tool, string name)
    {
        if (value is null || value.Length < 2)
        {
            throw new InvalidOperationException($"{tool}: '{name}' needs at least [x, y].");
        }

        return new Point3d(value[0], value[1], value.Length > 2 ? value[2] : 0.0);
    }

    /// <summary>Reads [x, y]; any Z is ignored (the shape tools draw in the XY plane at elevation 0).</summary>
    private static (double X, double Y) RequirePoint2d(double[]? value, string tool, string name)
    {
        if (value is null || value.Length < 2)
        {
            throw new InvalidOperationException($"{tool}: '{name}' needs at least [x, y].");
        }

        return (value[0], value[1]);
    }

    /// <summary>
    /// Runs validation-heavy code (shape math, handle parsing), turning its <see cref="ArgumentException"/>
    /// failures into tool errors that name the tool.
    /// </summary>
    private static T Guard<T>(string tool, Func<T> compute)
    {
        try
        {
            return compute();
        }
        catch (ArgumentException ex)
        {
            throw new InvalidOperationException($"{tool}: {ex.Message}");
        }
    }
}
