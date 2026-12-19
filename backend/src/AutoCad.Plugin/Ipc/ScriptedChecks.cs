using Autodesk.AutoCAD.DatabaseServices;

namespace AutoCad.Plugin.Ipc;

/// <summary>Read-only checks shared by the scripted edits (extend, and later fillet, chamfer and break), run before AutoCAD is touched.</summary>
internal static class ScriptedChecks
{
    /// <summary>The same refusal the other edit tools give: layers are never unlocked automatically.</summary>
    public static void RequireUnlocked(string tool, Transaction tr, Entity entity)
    {
        var layer = (LayerTableRecord)tr.GetObject(entity.LayerId, OpenMode.ForRead);
        if (layer.IsLocked)
        {
            throw new InvalidOperationException(
                $"{tool}: entity {entity.Handle} is on locked layer '{layer.Name}'. Nothing was changed. " +
                "Ask the user to unlock the layer in AutoCAD (layers are never unlocked automatically).");
        }
    }

    /// <summary>
    /// A boundary the caller NAMED must be something AutoCAD can select. An object on an off or frozen layer cannot be, and a selection
    /// that finds nothing would otherwise fall through to the script's Enter, which means "select all": a different command than asked.
    /// (Locked layers are fine: boundaries are only read.)
    /// </summary>
    public static void RequireSelectable(string tool, Transaction tr, IEnumerable<Entity> boundaries)
    {
        foreach (var boundary in boundaries)
        {
            var layer = (LayerTableRecord)tr.GetObject(boundary.LayerId, OpenMode.ForRead);
            if (layer.IsOff || layer.IsFrozen)
            {
                throw new InvalidOperationException(
                    $"{tool}: boundary entity {boundary.Handle} is on layer '{layer.Name}', which is {(layer.IsFrozen ? "frozen" : "turned off")}, so AutoCAD " +
                    "cannot use it. Nothing was changed. Ask the user to turn the layer on (layers are never changed automatically), or name a different boundary.");
            }
        }
    }

    /// <summary>Length along a curve from its start to its end, or 0 if AutoCAD cannot measure it.</summary>
    public static double LengthOf(Curve curve)
    {
        try
        {
            return curve.GetDistanceAtParameter(curve.EndParam) - curve.GetDistanceAtParameter(curve.StartParam);
        }
        catch (Autodesk.AutoCAD.Runtime.Exception)
        {
            return 0;
        }
    }
}
