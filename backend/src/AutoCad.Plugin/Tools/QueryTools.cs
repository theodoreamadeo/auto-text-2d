using System.Diagnostics;
using Autodesk.AutoCAD.ApplicationServices.Core;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Shared.Geometry;
using Shared.Tools;

namespace AutoCad.Plugin.Tools;

/// <summary>Validated filters for <see cref="QueryTools.ListEntities"/>; built by the dispatcher.</summary>
/// <param name="Types">Entity type names (<c>EntityKinds</c>) to keep; null keeps all.</param>
/// <param name="Layer">Layer name to keep (case-insensitive); null keeps all.</param>
/// <param name="Window">Selection window; null means no spatial filter.</param>
/// <param name="WindowCrossing">True: bounding box overlaps the window. False: bounding box fully inside it.</param>
public sealed record ListFilter(
    IReadOnlySet<string>? Types,
    string? Layer,
    Box? Window,
    bool WindowCrossing,
    bool NewestFirst,
    int Limit);

/// <summary>
/// The read-only tools: list_entities, get_entities, get_drawing_info. Everything returned is plain data built inside
/// the transaction (the response is serialized after the document lock is released). Scans stop at a time budget
/// below the executor's 10 s timeout and report <c>scanComplete: false</c> instead of timing out.
/// </summary>
public static class QueryTools
{
    public const int DefaultLimit = 50;
    public const int MaxLimit = 200;
    public const int MaxHandlesPerCall = 20;
    public const int MaxLayers = 100;

    private static readonly TimeSpan ScanBudget = TimeSpan.FromSeconds(6);
    private const int BudgetCheckInterval = 256;

    // ------------------------------------------------------------------ list_entities

    public static ListEntitiesResult ListEntities(ListFilter filter)
    {
        var db = ActiveDatabase();
        var clock = Stopwatch.StartNew();
        var scanComplete = true;
        var matches = new List<(long Handle, ObjectId Id)>();

        using var tr = db.TransactionManager.StartOpenCloseTransaction();
        var modelSpace = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);

        var scanned = 0;
        foreach (ObjectId id in modelSpace)
        {
            if (++scanned % BudgetCheckInterval == 0 && clock.Elapsed > ScanBudget)
            {
                scanComplete = false;
                break;
            }

            // The type comes from the class name, so entities of other types are never opened.
            if (filter.Types is not null && !filter.Types.Contains(EntityKinds.FromDxfName(id.ObjectClass.DxfName)))
            {
                continue;
            }

            if (filter.Layer is not null || filter.Window is not null)
            {
                // One entity that will not open (a proxy, say) must never fail the whole call: skip it.
                try
                {
                    if (tr.GetObject(id, OpenMode.ForRead) is not Entity entity)
                    {
                        continue;
                    }

                    if (filter.Layer is not null && !string.Equals(entity.Layer, filter.Layer, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (filter.Window is { } window)
                    {
                        // An entity whose extents AutoCAD cannot compute can never be placed in a window.
                        if (EntityDescriber.TryGetBox(entity) is not { } box)
                        {
                            continue;
                        }

                        if (!(filter.WindowCrossing ? window.Overlaps(box) : window.Contains(box)))
                        {
                            continue;
                        }
                    }
                }
                catch (Autodesk.AutoCAD.Runtime.Exception)
                {
                    continue;
                }
            }

            matches.Add((id.Handle.Value, id));
        }

        // Sort and cut BEFORE describing, so only the entities we return are ever described.
        var ordered = filter.NewestFirst
            ? matches.OrderByDescending(m => m.Handle)
            : matches.OrderBy(m => m.Handle);

        var entities = new List<EntityInfo>();
        foreach (var match in ordered.Take(filter.Limit))
        {
            try
            {
                if (tr.GetObject(match.Id, OpenMode.ForRead) is Entity entity)
                {
                    entities.Add(EntityDescriber.Describe(entity, detailed: false));
                }
            }
            catch (Autodesk.AutoCAD.Runtime.Exception)
            {
                // Dropped rather than failing the call. 'truncated' below depends on the limit, not on this.
            }
        }

        return new ListEntitiesResult(
            matches.Count,
            entities.Count,
            matches.Count > filter.Limit,
            scanComplete,
            [.. entities]);
    }

    // ------------------------------------------------------------------ get_entities

    public static GetEntitiesResult GetEntities(IReadOnlyList<string> handles)
    {
        var db = ActiveDatabase();

        using var tr = db.TransactionManager.StartOpenCloseTransaction();

        var entities = new List<EntityInfo>();
        var problems = new List<HandleProblem>();

        foreach (var handle in handles)
        {
            var entity = HandleResolver.TryResolve(tr, db, handle, out var error);
            if (entity is null)
            {
                problems.Add(new HandleProblem(handle, error!));
            }
            else
            {
                entities.Add(EntityDescriber.Describe(entity, detailed: true));
            }
        }

        return new GetEntitiesResult([.. entities], problems.Count == 0 ? null : [.. problems]);
    }

    // ------------------------------------------------------------------ get_drawing_info

    public static GetDrawingInfoResult GetDrawingInfo()
    {
        var doc = Application.DocumentManager.MdiActiveDocument
            ?? throw new InvalidOperationException("No active AutoCAD drawing.");
        var db = doc.Database;

        var clock = Stopwatch.StartNew();
        var scanComplete = true;
        var countsByType = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var countsByLayer = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        Box? extents = null;
        var total = 0;

        using var tr = db.TransactionManager.StartOpenCloseTransaction();
        var modelSpace = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);

        var scanned = 0;
        foreach (ObjectId id in modelSpace)
        {
            if (++scanned % BudgetCheckInterval == 0 && clock.Elapsed > ScanBudget)
            {
                scanComplete = false;
                break;
            }

            var kind = EntityKinds.FromDxfName(id.ObjectClass.DxfName);
            countsByType[kind] = countsByType.GetValueOrDefault(kind) + 1;
            total++;

            // Layer and extents need the entity itself; one unreadable entity must not sink the whole call.
            try
            {
                if (tr.GetObject(id, OpenMode.ForRead) is not Entity entity)
                {
                    continue;
                }

                countsByLayer[entity.Layer] = countsByLayer.GetValueOrDefault(entity.Layer) + 1;

                if (EntityDescriber.TryGetBox(entity) is { } box)
                {
                    extents = extents is { } current ? current.Union(box) : box;
                }
            }
            catch (Autodesk.AutoCAD.Runtime.Exception)
            {
                // Counted by type above; just skip its layer/extents contribution.
            }
        }

        var layerTable = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
        var layers = new List<LayerInfo>();
        foreach (ObjectId layerId in layerTable)
        {
            var layer = (LayerTableRecord)tr.GetObject(layerId, OpenMode.ForRead);
            layers.Add(new LayerInfo(
                layer.Name,
                EntityDescriber.DescribeColor(layer.Color),
                !layer.IsOff,
                layer.IsFrozen,
                layer.IsLocked,
                countsByLayer.GetValueOrDefault(layer.Name)));
        }

        layers.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        var layersTruncated = layers.Count > MaxLayers;

        var currentLayer = ((LayerTableRecord)tr.GetObject(db.Clayer, OpenMode.ForRead)).Name;

        return new GetDrawingInfoResult(
            Path.GetFileName(doc.Name),
            DescribeUnits(db.Insunits),
            currentLayer,
            total,
            new Dictionary<string, int>(countsByType),
            extents is { } box2 ? Num.R(box2.ToArray()) : null,
            [.. layers.Take(MaxLayers)],
            layersTruncated,
            scanComplete,
            CurrentTextStyleName(tr, db),
            DescribeDimensionStyle(tr, db),
            DescribeMeasurement(db));
    }

    /// <summary>"metric" or "imperial" (the drawing's MEASUREMENT setting, which picks the hatch pattern file), or null if AutoCAD will not say.</summary>
    private static string? DescribeMeasurement(Database db)
    {
        try
        {
            return db.Measurement == MeasurementValue.English ? "imperial" : "metric";
        }
        catch
        {
            return null;
        }
    }

    /// <summary>The current text style's name, or null if AutoCAD will not say (the overview must not fail over this).</summary>
    private static string? CurrentTextStyleName(Transaction tr, Database db)
    {
        try
        {
            return ((TextStyleTableRecord)tr.GetObject(db.Textstyle, OpenMode.ForRead)).Name;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// The current dimension style's size settings, which decide how big new dimensions come out: a drawing in millimetres with the
    /// default imperial style gets text 0.18 tall. Null if AutoCAD will not say.
    /// </summary>
    private static DimensionStyleInfo? DescribeDimensionStyle(Transaction tr, Database db)
    {
        try
        {
            var style = (DimStyleTableRecord)tr.GetObject(db.Dimstyle, OpenMode.ForRead);

            var textStyleName = string.Empty;
            double? fixedHeight = null;
            if (!style.Dimtxsty.IsNull)
            {
                var textStyle = (TextStyleTableRecord)tr.GetObject(style.Dimtxsty, OpenMode.ForRead);
                textStyleName = textStyle.Name;
                if (textStyle.TextSize > 0)
                {
                    fixedHeight = Num.R(textStyle.TextSize);
                }
            }

            var scale = style.Dimscale > 0 ? style.Dimscale : 1.0;
            return new DimensionStyleInfo(
                style.Name,
                Num.Round(style.Dimtxt),
                Num.Round(style.Dimscale),
                Num.R(style.Dimtxt * scale),
                fixedHeight,
                style.Annotative == AnnotativeStates.True,
                textStyleName);
        }
        catch
        {
            return null;
        }
    }

    // ------------------------------------------------------------------ get_selection

    private const int MaxSelectionDescribed = 20;

    /// <summary>
    /// What the user has already selected in AutoCAD (the "pick first" selection), without waiting for anyone. Reading it
    /// must not clear it, so the user can ask for several things in a row about the same selection (verified at the checkpoint).
    /// </summary>
    public static GetSelectionResult GetSelection()
    {
        var doc = Application.DocumentManager.MdiActiveDocument
            ?? throw new InvalidOperationException("No active AutoCAD drawing.");
        var editor = doc.Editor;
        var db = doc.Database;

        PromptSelectionResult selection;
        try
        {
            selection = editor.SelectImplied();
        }
        catch (Autodesk.AutoCAD.Runtime.Exception ex)
        {
            throw new InvalidOperationException($"get_selection: AutoCAD could not read the current selection ({ex.Message}).");
        }

        if (selection.Status != PromptStatus.OK)
        {
            return new GetSelectionResult(0, [], [], false, NoSelectionNote());
        }

        using var tr = db.TransactionManager.StartOpenCloseTransaction();
        var modelSpaceId = SymbolUtilityServices.GetBlockModelSpaceId(db);

        var handles = new List<string>();
        var described = new List<EntityInfo>();
        var count = 0;
        foreach (var id in selection.Value.GetObjectIds())
        {
            // One object that will not open must not fail the call: skip it.
            try
            {
                if (tr.GetObject(id, OpenMode.ForRead) is not Entity entity || entity.OwnerId != modelSpaceId)
                {
                    continue;
                }

                count++;
                if (handles.Count < MaxLimit)
                {
                    handles.Add(entity.Handle.ToString());
                }

                if (described.Count < MaxSelectionDescribed)
                {
                    described.Add(EntityDescriber.Describe(entity, detailed: false));
                }
            }
            catch (Autodesk.AutoCAD.Runtime.Exception)
            {
                // Skipped.
            }
        }

        var note = count == 0
            ? NoSelectionNote()
            : count > MaxLimit ? $"{count} objects are selected; only the first {MaxLimit} handles are returned." : null;

        return new GetSelectionResult(count, [.. handles], [.. described], count > MaxSelectionDescribed, note);
    }

    private static string NoSelectionNote()
    {
        try
        {
            if (Convert.ToInt32(Application.GetSystemVariable("PICKFIRST")) == 0)
            {
                return "Nothing is selected. AutoCAD's PICKFIRST setting is 0, so it does not keep a selection between " +
                       "commands; ask the user to click objects with pick_from_drawing instead.";
            }
        }
        catch (Exception)
        {
            // Not being able to read the setting only costs us the more specific explanation.
        }

        return "Nothing is selected in AutoCAD right now.";
    }

    // ------------------------------------------------------------------ helpers

    private static Database ActiveDatabase() =>
        (Application.DocumentManager.MdiActiveDocument
            ?? throw new InvalidOperationException("No active AutoCAD drawing.")).Database;

    private static string DescribeUnits(UnitsValue units) =>
        units == UnitsValue.Undefined ? "unitless" : units.ToString().ToLowerInvariant();
}
