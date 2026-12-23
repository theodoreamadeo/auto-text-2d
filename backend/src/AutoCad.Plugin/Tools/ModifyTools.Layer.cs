using Autodesk.AutoCAD.DatabaseServices;
using Shared.Tools;

namespace AutoCad.Plugin.Tools;

public static partial class ModifyTools
{
    // ------------------------------------------------------------------ move_to_layer

    /// <summary>
    /// Moves entities onto another layer (made if it does not exist, like the create tools). All or nothing: any entity that would have to
    /// change but sits on a locked layer refuses the whole call. Entities already on the target layer are left alone and counted.
    /// </summary>
    public static MoveToLayerResult MoveToLayer(IReadOnlyList<string> handles, string layer)
    {
        const string tool = "move_to_layer";
        var db = ActiveDatabase();
        string wanted;
        try
        {
            wanted = EntityWriter.NormalizeLayerName(layer) ?? throw new InvalidOperationException("'layer' is required.");
        }
        catch (InvalidOperationException ex)
        {
            throw new InvalidOperationException($"{tool}: {ex.Message}");
        }

        using var tr = db.TransactionManager.StartTransaction();

        List<Entity> entities;
        try
        {
            entities = HandleResolver.ResolveAll(tr, db, handles, OpenMode.ForRead);
        }
        catch (InvalidOperationException ex)
        {
            throw new InvalidOperationException($"{tool}: {ex.Message}");
        }

        var table = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
        var created = !table.Has(wanted);
        if (created)
        {
            EntityWriter.EnsureLayerExists(tr, db, wanted);
        }

        var target = (LayerTableRecord)tr.GetObject(table[wanted], OpenMode.ForRead);
        if (target.IsDependent)
        {
            throw new InvalidOperationException($"{tool}: layer '{target.Name}' belongs to an attached drawing (an xref), so nothing can be moved onto it.");
        }

        var targetName = target.Name;

        // Only entities that really change layer need their own layer to be unlocked: ones already on the target are not touched.
        var toMove = entities.Where(e => e.LayerId != target.ObjectId).ToList();
        var locked = new List<string>();
        foreach (var entity in toMove)
        {
            var from = (LayerTableRecord)tr.GetObject(entity.LayerId, OpenMode.ForRead);
            if (from.IsLocked)
            {
                locked.Add($"entity {HandleOf(entity)} is on locked layer '{from.Name}'");
            }
        }

        if (locked.Count > 0)
        {
            throw new InvalidOperationException($"{tool}: {string.Join("; ", locked)}. {UnlockAdvice}");
        }

        foreach (var entity in toMove)
        {
            Edit(tool, HandleOf(entity), () =>
            {
                entity.UpgradeOpen();
                entity.Layer = targetName;
            });
        }

        // What AutoCAD kept must be what was asked for, otherwise nothing is committed.
        foreach (var entity in toMove)
        {
            if (entity.LayerId != target.ObjectId)
            {
                throw new InvalidOperationException($"{tool}: AutoCAD did not move entity {HandleOf(entity)} to layer '{targetName}'. Nothing was changed.");
            }
        }

        var notes = new List<string>();
        if (toMove.Count > 0 && (target.IsOff || target.IsFrozen))
        {
            notes.Add($"Layer '{targetName}' is {(target.IsFrozen ? "frozen" : "off")}, so the moved objects are now hidden.");
        }

        if (toMove.Count > 0 && target.IsLocked)
        {
            notes.Add($"Layer '{targetName}' is locked, so the moved objects cannot be edited until it is unlocked.");
        }

        if (toMove.Count == 0)
        {
            notes.Add($"Every object was already on layer '{targetName}', so nothing changed.");
        }

        var moved = toMove.Select(HandleOf).ToArray();
        tr.Commit();
        return new MoveToLayerResult(targetName, created, moved.Length, moved, entities.Count - moved.Length, notes.Count > 0 ? string.Join(" ", notes) : null);
    }
}
