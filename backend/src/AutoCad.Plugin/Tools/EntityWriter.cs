using Autodesk.AutoCAD.ApplicationServices.Core;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;

namespace AutoCad.Plugin.Tools;

/// <summary>What was actually written: the entity's handle and the layer it ended up on.</summary>
public readonly record struct AppendedEntity(string Handle, string Layer);

/// <summary>
/// The one place that puts a new entity into Model Space, so every create tool shares the same
/// transaction scaffolding and the same layer/color handling.
/// </summary>
public static class EntityWriter
{
    private const short MinAciColor = 1;
    private const short MaxAciColor = 255;

    /// <summary>
    /// Creates the entity via <paramref name="create"/> and appends it to Model Space in a single transaction.
    /// </summary>
    /// <param name="create">Factory for a new, not-yet-database-resident entity. Ownership passes to this method.</param>
    /// <param name="layer">Optional layer name. A layer that does not exist yet is created. Null/blank keeps the current layer.</param>
    /// <param name="colorIndex">Optional AutoCAD color index (1-255). Null leaves the entity ByLayer.</param>
    /// <param name="afterAppend">
    /// Optional. Runs once the entity is in the database, still inside the same transaction and before it commits, so it can
    /// finish work that needs a resident entity (single-line text needs <c>AdjustAlignment</c>) and read what it needs for a result.
    /// If it throws, the transaction is not committed and nothing is added.
    /// </param>
    public static AppendedEntity Append(
        Func<Entity> create, string? layer, int? colorIndex, Action<Entity, Database>? afterAppend = null)
    {
        var layerName = NormalizeLayerName(layer);
        ValidateColor(colorIndex);

        var doc = Application.DocumentManager.MdiActiveDocument
            ?? throw new InvalidOperationException("No active AutoCAD drawing.");
        var db = doc.Database;

        Entity? entity = null;
        var addedToDatabase = false;
        try
        {
            entity = create();

            using var tr = db.TransactionManager.StartTransaction();

            var blockTable = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
            var modelSpace = (BlockTableRecord)tr.GetObject(blockTable[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

            if (layerName is not null)
            {
                EnsureLayerExists(tr, db, layerName);
                entity.Layer = layerName;
            }

            if (colorIndex is { } aci)
            {
                entity.Color = Color.FromColorIndex(ColorMethod.ByAci, (short)aci);
            }

            modelSpace.AppendEntity(entity);
            tr.AddNewlyCreatedDBObject(entity, true);
            addedToDatabase = true;

            afterAppend?.Invoke(entity, db);

            // Read everything we need before Commit; the entity is closed afterwards.
            var result = new AppendedEntity(entity.ObjectId.Handle.ToString(), entity.Layer);

            tr.Commit();
            return result;
        }
        finally
        {
            // Once the transaction owns the entity it disposes it; otherwise we still hold it.
            if (!addedToDatabase)
            {
                entity?.Dispose();
            }
        }
    }

    /// <summary>
    /// For tools that already run inside their own transaction (the modify tools): appends an entity that is not yet
    /// database-resident to Model Space and registers it with the transaction, which then owns it.
    /// <paramref name="modelSpace"/> must be open for write.
    /// </summary>
    public static void AddToModelSpace(Transaction tr, BlockTableRecord modelSpace, Entity entity)
    {
        modelSpace.AppendEntity(entity);
        tr.AddNewlyCreatedDBObject(entity, true);
    }

    internal static string? NormalizeLayerName(string? layer)
    {
        if (string.IsNullOrWhiteSpace(layer))
        {
            return null;
        }

        var name = layer.Trim();
        try
        {
            SymbolUtilityServices.ValidateSymbolName(name, false);
        }
        catch (Autodesk.AutoCAD.Runtime.Exception ex)
        {
            throw new InvalidOperationException(
                $"'{name}' is not a valid layer name ({ex.Message}). Layer names cannot contain < > / \\ \" : ; ? * | , = `.");
        }

        return name;
    }

    private static void ValidateColor(int? colorIndex)
    {
        if (colorIndex is { } aci && (aci < MinAciColor || aci > MaxAciColor))
        {
            throw new InvalidOperationException(
                $"color must be an AutoCAD color index between {MinAciColor} and {MaxAciColor} (got {aci}). Omit it to use the layer's color.");
        }
    }

    internal static void EnsureLayerExists(Transaction tr, Database db, string name)
    {
        var layerTable = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
        if (layerTable.Has(name))
        {
            return;
        }

        layerTable.UpgradeOpen();
        var record = new LayerTableRecord { Name = name };
        layerTable.Add(record);
        tr.AddNewlyCreatedDBObject(record, true);
    }
}
