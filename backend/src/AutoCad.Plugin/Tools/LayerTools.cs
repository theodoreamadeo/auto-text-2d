using Autodesk.AutoCAD.ApplicationServices.Core;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;
using Shared.Geometry;
using Shared.Tools;

namespace AutoCad.Plugin.Tools;

/// <summary>A validated set_layer request (the dispatcher has normalized the names and checked the settings).</summary>
public sealed record SetLayerRequest(IReadOnlyList<string> Names, LayerSettings Settings);

/// <summary>
/// set_layer and delete_layer. Both change the drawing all-or-nothing: every refusal is decided before anything is touched, the change
/// is made inside one transaction, and the layer is read back and checked before it is committed.
/// </summary>
public static class LayerTools
{
    /// <summary>The most model-space objects looked at when checking that a layer is empty; a bigger drawing relies on AutoCAD's own purge check.</summary>
    private const int MaxObjectsScanned = 100_000;

    // ------------------------------------------------------------------ set_layer

    public static SetLayerResult SetLayer(SetLayerRequest request)
    {
        const string tool = "set_layer";
        var db = ActiveDatabase();
        var s = request.Settings;

        using var tr = db.TransactionManager.StartTransaction();
        var table = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
        var currentId = db.Clayer;

        // Which of the named layers exist. A missing one is only made when the caller said so, so a typo cannot create a stray layer.
        var missing = request.Names.Where(n => !table.Has(n)).ToList();
        if (missing.Count > 0 && !s.Create)
        {
            var existing = AllNames(tr, table);
            throw new InvalidOperationException(
                $"{tool}: {string.Join("; ", missing.Select(m => Describe(m, existing)))}. " +
                "Look the names up with get_drawing_info, or pass create true to make the layer. Nothing was changed.");
        }

        // Every refusal that can be decided by reading comes before any change.
        var newName = s.NewName is null ? null : ValidName(tool, s.NewName);
        foreach (var name in request.Names.Where(table.Has))
        {
            var id = table[name];
            var record = (LayerTableRecord)tr.GetObject(id, OpenMode.ForRead);
            if (record.IsDependent)
            {
                throw new InvalidOperationException($"{tool}: layer '{record.Name}' belongs to an attached drawing (an xref) and cannot be changed. Nothing was changed.");
            }

            if (s.Frozen is true && id == currentId)
            {
                throw new InvalidOperationException(
                    $"{tool}: layer '{record.Name}' is the current layer and cannot be frozen. Make another layer current first. Nothing was changed.");
            }

            if (s.Current is true && record.IsFrozen && s.Frozen is not false)
            {
                throw new InvalidOperationException(
                    $"{tool}: layer '{record.Name}' is frozen, so it cannot be made current. Pass frozen false in the same call to thaw it first. Nothing was changed.");
            }

            if (newName is not null && table.Has(newName) && table[newName] != id)
            {
                throw new InvalidOperationException($"{tool}: a layer called '{newName}' already exists. Nothing was changed.");
            }
        }

        foreach (var name in missing)
        {
            // A layer that does not exist yet must have a name AutoCAD accepts; the same check the create tools use.
            ValidName(tool, name);
        }

        // --- the change
        var touched = new List<(LayerTableRecord Record, bool Created, string? RenamedFrom)>();
        if (missing.Count > 0)
        {
            table.UpgradeOpen();
        }

        foreach (var name in request.Names)
        {
            LayerTableRecord record;
            var created = false;
            string? renamedFrom = null;
            if (table.Has(name))
            {
                record = (LayerTableRecord)tr.GetObject(table[name], OpenMode.ForWrite);
            }
            else
            {
                record = new LayerTableRecord { Name = name };
                Step(tool, name, "creating the layer", () =>
                {
                    table.Add(record);
                    tr.AddNewlyCreatedDBObject(record, true);
                });
                created = true;
            }

            var displayName = record.Name;
            if (s.On is { } on)
            {
                Step(tool, displayName, "turning it " + (on ? "on" : "off"), () => record.IsOff = !on);
            }

            if (s.Frozen is { } frozen)
            {
                Step(tool, displayName, frozen ? "freezing it" : "thawing it", () => record.IsFrozen = frozen);
            }

            if (s.Color is { } color)
            {
                Step(tool, displayName, "setting its color", () => record.Color = Color.FromColorIndex(ColorMethod.ByAci, (short)color));
            }

            if (s.Locked is { } locked)
            {
                Step(tool, displayName, locked ? "locking it" : "unlocking it", () => record.IsLocked = locked);
            }

            if (newName is not null)
            {
                renamedFrom = record.Name;
                Step(tool, displayName, $"renaming it to '{newName}'", () => record.Name = newName);
            }

            touched.Add((record, created, renamedFrom));
        }

        // Read every layer back: what AutoCAD kept must be what was asked for, otherwise nothing is committed.
        foreach (var (record, _, _) in touched)
        {
            CheckKept(tool, record, s, newName);
        }

        // The current layer is a drawing setting that a rolled-back transaction would NOT undo, so it is changed last, checked, and
        // put back if anything after it fails.
        var previousCurrent = currentId;
        var changedCurrent = false;
        List<SetLayerChange> layers;
        var notes = new List<string>();
        try
        {
            if (s.Current is true)
            {
                var id = touched[0].Record.ObjectId;
                Step(tool, touched[0].Record.Name, "making it the current layer", () => db.Clayer = id);
                changedCurrent = true;
                if (db.Clayer != id)
                {
                    throw new InvalidOperationException($"{tool}: AutoCAD did not make layer '{touched[0].Record.Name}' the current layer. Nothing was changed.");
                }
            }

            // The result is plain data, built before Commit (the records are closed afterwards).
            layers = new List<SetLayerChange>(touched.Count);
            foreach (var (record, created, renamedFrom) in touched)
            {
                var isCurrent = record.ObjectId == db.Clayer;
                layers.Add(new SetLayerChange(
                    record.Name, created, renamedFrom, EntityDescriber.DescribeColor(record.Color), !record.IsOff, record.IsFrozen, record.IsLocked, isCurrent));
                if (isCurrent && record.IsOff)
                {
                    notes.Add($"Layer '{record.Name}' is the current layer and is off, so new objects drawn on it will be hidden.");
                }
            }

            tr.Commit();
        }
        catch
        {
            if (changedCurrent)
            {
                try
                {
                    db.Clayer = previousCurrent;
                }
                catch (Autodesk.AutoCAD.Runtime.Exception)
                {
                    // Nothing more can be done; the original error is the one to report.
                }
            }

            throw;
        }

        // The change is committed. Freezing, thawing, hiding and recolouring through the API do not always redraw the screen by themselves,
        // and nobody here can type REGEN, so ask for one. A failure here changes nothing that was done, so it is only a note.
        if (s.Frozen is not null || s.On is not null || s.Color is not null)
        {
            try
            {
                Application.DocumentManager.MdiActiveDocument.Editor.Regen();
            }
            catch (Exception ex) when (ex is Autodesk.AutoCAD.Runtime.Exception or InvalidOperationException)
            {
                notes.Add("The layer settings were changed but AutoCAD could not redraw the screen by itself; the drawing may look unchanged until it is regenerated.");
            }
        }

        return new SetLayerResult([.. layers], notes.Count > 0 ? string.Join(" ", notes) : null);
    }

    private static void CheckKept(string tool, LayerTableRecord record, LayerSettings s, string? newName)
    {
        var wrong = new List<string>();
        if (s.On is { } on && record.IsOff == on)
        {
            wrong.Add("on/off");
        }

        if (s.Frozen is { } frozen && record.IsFrozen != frozen)
        {
            wrong.Add("frozen");
        }

        if (s.Locked is { } locked && record.IsLocked != locked)
        {
            wrong.Add("locked");
        }

        if (s.Color is { } color && !(record.Color.ColorMethod == ColorMethod.ByAci && record.Color.ColorIndex == color))
        {
            wrong.Add("color");
        }

        if (newName is not null && !string.Equals(record.Name, newName, StringComparison.Ordinal))
        {
            wrong.Add("name");
        }

        if (wrong.Count > 0)
        {
            throw new InvalidOperationException(
                $"{tool}: AutoCAD did not keep the requested {string.Join(", ", wrong)} for layer '{record.Name}'. Nothing was changed.");
        }
    }

    // ------------------------------------------------------------------ delete_layer

    public static DeleteLayerResult DeleteLayer(string name)
    {
        const string tool = "delete_layer";
        if (LayerRules.DeleteRefusal(name) is { } protectedReason)
        {
            throw new InvalidOperationException($"{tool}: {protectedReason}");
        }

        var db = ActiveDatabase();

        // Everything that can be read is checked first, in a read-only transaction, so that AutoCAD's purge test below sees the layer unopened.
        ObjectId id;
        string actual;
        using (var check = db.TransactionManager.StartOpenCloseTransaction())
        {
            var table = (LayerTable)check.GetObject(db.LayerTableId, OpenMode.ForRead);
            if (!table.Has(name))
            {
                var similar = LayerRules.Similar(name, AllNames(check, table));
                throw new InvalidOperationException(
                    $"{tool}: layer '{name}' does not exist{(similar.Count > 0 ? $" (similar: {string.Join(", ", similar)})" : string.Empty)}. Nothing was changed.");
            }

            id = table[name];
            var record = (LayerTableRecord)check.GetObject(id, OpenMode.ForRead);
            actual = record.Name;
            if (record.IsDependent)
            {
                throw new InvalidOperationException($"{tool}: layer '{actual}' belongs to an attached drawing (an xref) and cannot be deleted. Nothing was changed.");
            }

            if (id == db.Clayer)
            {
                throw new InvalidOperationException(
                    $"{tool}: layer '{actual}' is the current layer and cannot be deleted. Make another layer current first (set_layer with current true). Nothing was changed.");
            }

            var (count, complete) = CountOnLayer(check, db, id);
            if (count > 0)
            {
                throw new InvalidOperationException(
                    $"{tool}: layer '{actual}' still has {count}{(complete ? string.Empty : " or more")} object{(count == 1 ? string.Empty : "s")} on it. " +
                    "Move them to another layer with move_to_layer, or erase them, then try again. Nothing was changed.");
            }
        }

        // AutoCAD's own test for "is anything still using it" (a block definition, a layout, a layer filter): ids that cannot be purged are removed.
        var candidates = new ObjectIdCollection([id]);
        db.Purge(candidates);
        if (candidates.Count == 0)
        {
            throw new InvalidOperationException(
                $"{tool}: layer '{actual}' is still used by something other than objects in Model Space (for example a block definition or a layout), " +
                "so AutoCAD will not delete it. Nothing was changed.");
        }

        using var tr = db.TransactionManager.StartTransaction();
        var layer = (LayerTableRecord)tr.GetObject(id, OpenMode.ForWrite);
        Step(tool, actual, "deleting it", () => layer.Erase());
        if (!layer.IsErased)
        {
            throw new InvalidOperationException($"{tool}: AutoCAD did not delete layer '{actual}'. Nothing was changed.");
        }

        tr.Commit();
        return new DeleteLayerResult(actual);
    }

    /// <summary>How many Model Space objects are on the layer, and whether every object was looked at.</summary>
    private static (int Count, bool Complete) CountOnLayer(Transaction tr, Database db, ObjectId layerId)
    {
        var modelSpace = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
        var count = 0;
        var looked = 0;
        foreach (var entityId in modelSpace)
        {
            if (++looked > MaxObjectsScanned)
            {
                return (count, false);
            }

            if (tr.GetObject(entityId, OpenMode.ForRead) is Entity entity && entity.LayerId == layerId)
            {
                count++;
            }
        }

        return (count, true);
    }

    // ------------------------------------------------------------------ shared

    private static List<string> AllNames(Transaction tr, LayerTable table)
    {
        var names = new List<string>();
        foreach (ObjectId id in table)
        {
            names.Add(((LayerTableRecord)tr.GetObject(id, OpenMode.ForRead)).Name);
        }

        return names;
    }

    private static string Describe(string missing, IReadOnlyList<string> existing)
    {
        var similar = LayerRules.Similar(missing, existing);
        return $"layer '{missing}' does not exist" + (similar.Count > 0 ? $" (similar: {string.Join(", ", similar)})" : string.Empty);
    }

    /// <summary>The name as AutoCAD's own validator accepts it (the same rules the create tools use), as an error that names the tool.</summary>
    private static string ValidName(string tool, string name)
    {
        try
        {
            return EntityWriter.NormalizeLayerName(name) ?? throw new InvalidOperationException("the layer name is blank.");
        }
        catch (InvalidOperationException ex)
        {
            throw new InvalidOperationException($"{tool}: {ex.Message} Nothing was changed.");
        }
    }

    private static Database ActiveDatabase() =>
        (Application.DocumentManager.MdiActiveDocument
            ?? throw new InvalidOperationException("No active AutoCAD drawing.")).Database;

    /// <summary>Runs one AutoCAD call, turning its exception into an error that names the tool, the layer and what was being done.</summary>
    private static void Step(string tool, string layer, string what, Action action)
    {
        try
        {
            action();
        }
        catch (Autodesk.AutoCAD.Runtime.Exception ex)
        {
            throw new InvalidOperationException(
                $"{tool}: AutoCAD refused {what} for layer '{layer}' ({ex.ErrorStatus}). Nothing was changed.");
        }
    }
}
