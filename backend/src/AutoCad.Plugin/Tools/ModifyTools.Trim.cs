using System.Diagnostics;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Shared.Geometry;
using Shared.Tools;

namespace AutoCad.Plugin.Tools;

/// <summary>
/// trim_entity. AutoCAD's managed API has no single TRIM call, so it is built from intersections and a split:
/// find where the boundary curves cross the target, cut the target there, delete the piece the user picked, keep the rest.
/// Same three phases and all-or-nothing rollback as the other edit tools (see <see cref="ModifyTools"/>).
/// </summary>
public static partial class ModifyTools
{
    public const int MaxBoundaries = 500;

    private static readonly TimeSpan BoundaryScanBudget = TimeSpan.FromSeconds(6);

    public static TrimEntityResult Trim(string handle, double pickX, double pickY, IReadOnlyList<string>? boundaryHandles)
    {
        const string tool = "trim_entity";
        var db = ActiveDatabase();

        using var tr = db.TransactionManager.StartTransaction();

        // Phase 1: the target must be editable (locked layers refused); boundaries are only READ.
        var target = OpenForEdit(tool, tr, db, [handle], upgrade: true)[0];
        var targetHandle = HandleOf(target);
        var curve = RequireTrimmable(tool, target, targetHandle);

        var boundaries = boundaryHandles is null
            ? FindBoundaries(tool, tr, db, curve)
            : ResolveBoundaries(tool, tr, db, curve, boundaryHandles);

        var start = curve.StartParam;
        var end = curve.EndParam;
        var isArc = curve is Arc;

        // An arc that crosses 0 degrees must have EndParam above StartParam. If AutoCAD reports it wrapped instead,
        // every cut would be discarded and Math.Clamp below would throw, so put it back on the arc's own scale.
        if (isArc && end <= start)
        {
            end += 2 * Math.PI;
        }

        var tolerance = TrimMath.ParamTolerance(start, end);

        // Where do the boundaries cross the target? Each crossing is snapped onto the curve first, because
        // GetParameterAtPoint can throw for a point a hair off it.
        var rawCuts = new List<double>();
        var points = new Point3dCollection();
        foreach (var boundary in boundaries)
        {
            points.Clear();
            try
            {
                curve.IntersectWith(boundary, Intersect.OnBothOperands, points, IntPtr.Zero, IntPtr.Zero);
            }
            catch (Autodesk.AutoCAD.Runtime.Exception)
            {
                continue;   // a boundary AutoCAD cannot intersect with simply contributes no cuts
            }

            foreach (Point3d point in points)
            {
                try
                {
                    var param = curve.GetParameterAtPoint(curve.GetClosestPointTo(point, false));
                    rawCuts.Add(isArc ? TrimMath.Unwrap(param, start, tolerance) : param);
                }
                catch (Autodesk.AutoCAD.Runtime.Exception)
                {
                    // A crossing we cannot place on the curve is not a usable cut.
                }
            }
        }

        var cuts = TrimMath.CleanCuts(rawCuts, start, end, tolerance);
        if (cuts.Count == 0)
        {
            throw new InvalidOperationException(
                $"{tool}: no boundary crosses entity {targetHandle} (checked {boundaries.Count} " +
                $"boundary curve{(boundaries.Count == 1 ? "" : "s")}), so there is nothing to trim.");
        }

        // Where was the pick? A pick exactly on a cut is ambiguous.
        var pick = new Point3d(pickX, pickY, 0);
        double pickParam;
        try
        {
            pickParam = curve.GetParameterAtPoint(curve.GetClosestPointTo(pick, false));
        }
        catch (Autodesk.AutoCAD.Runtime.Exception ex)
        {
            throw Named(tool, targetHandle, ex);
        }

        if (isArc)
        {
            pickParam = TrimMath.Unwrap(pickParam, start, tolerance);
        }

        pickParam = Math.Clamp(pickParam, start, end);

        try
        {
            TrimMath.PieceIndex(cuts, pickParam, tolerance);
        }
        catch (ArgumentException ex)
        {
            throw new InvalidOperationException($"{tool}: {ex.Message}");
        }

        // Phase 2: split at the cuts (cuts + 1 pieces), drop the picked one, keep the rest.
        DBObjectCollection pieces;
        try
        {
            pieces = curve.GetSplitCurves(new DoubleCollection([.. cuts]));
        }
        catch (Autodesk.AutoCAD.Runtime.Exception ex)
        {
            throw new InvalidOperationException(
                $"{tool}: AutoCAD could not split entity {targetHandle} ({ex.Message}). Nothing was changed.");
        }

        var kept = new List<Entity>();
        double[]? removedStart = null;
        double[]? removedEnd = null;
        try
        {
            if (pieces.Count != cuts.Count + 1)
            {
                throw new InvalidOperationException(
                    $"{tool}: AutoCAD split entity {targetHandle} into {pieces.Count} pieces but {cuts.Count + 1} were expected. " +
                    "Nothing was changed.");
            }

            // The piece to remove is the one geometrically nearest the pick. This is more trustworthy than assuming
            // GetSplitCurves returns the pieces in parameter order (and the pick cannot be equidistant: ambiguity was rejected).
            var removedIndex = NearestPiece(pieces, pick);
            if (removedIndex < 0)
            {
                throw new InvalidOperationException(
                    $"{tool}: could not tell which piece of entity {targetHandle} holds the pick point. Nothing was changed.");
            }

            var modelSpace = OpenModelSpaceForWrite(tr, db);
            for (var i = 0; i < pieces.Count; i++)
            {
                if (pieces[i] is not Entity piece)
                {
                    continue;
                }

                if (i == removedIndex)
                {
                    if (piece is Curve removed)
                    {
                        removedStart = Num.R([removed.StartPoint.X, removed.StartPoint.Y]);
                        removedEnd = Num.R([removed.EndPoint.X, removed.EndPoint.Y]);
                    }

                    continue;   // disposed in the finally block below
                }

                Edit(tool, targetHandle, () =>
                {
                    piece.SetPropertiesFrom(target);   // same layer, color, linetype, lineweight as the original
                    EntityWriter.AddToModelSpace(tr, modelSpace, piece);
                });
                kept.Add(piece);
            }

            if (kept.Count == 0)
            {
                throw new InvalidOperationException(
                    $"{tool}: trimming entity {targetHandle} would leave nothing behind. Nothing was changed.");
            }

            Edit(tool, targetHandle, () => target.Erase());
        }
        finally
        {
            // Every piece we did not hand to the transaction (the removed one, or all on failure) is ours to dispose.
            foreach (DBObject obj in pieces)
            {
                if (obj is not Entity piece || !kept.Contains(piece))
                {
                    obj.Dispose();
                }
            }
        }

        // Phase 3: plain data, before Commit.
        var described = kept.Take(MaxDescribed).Select(e => EntityDescriber.Describe(e, detailed: false)).ToArray();
        var createdHandles = kept.Select(HandleOf).ToArray();

        tr.Commit();
        return new TrimEntityResult("internal", [targetHandle], createdHandles, [], removedStart, removedEnd, described, kept.Count > MaxDescribed);
    }

    /// <summary>Only lines, arcs and OPEN lightweight polylines can be trimmed for now; anything else gets a clear refusal.</summary>
    private static Curve RequireTrimmable(string tool, Entity target, string handle)
    {
        switch (target)
        {
            case Line or Arc:
                return (Curve)target;

            case Polyline polyline when !polyline.Closed:
                return polyline;

            // Our own engine cannot split these. Nothing has changed, so hand the trim to AutoCAD's own TRIM (the executor
            // catches this and runs it in command context).
            case Polyline:
                throw new NativeTrimRequiredException(
                    $"{tool}: entity {handle} is a closed polyline (a rectangle, polygon or other closed shape).");

            default:
                var dxf = target.GetRXClass().DxfName;
                throw new NativeTrimRequiredException(
                    $"{tool}: entity {handle} is a {EntityKinds.FromDxfName(dxf)} ({dxf}).");
        }
    }

    /// <summary>The boundaries Claude named. Read-only, so a boundary on a locked layer is fine. The target itself is ignored.</summary>
    internal static List<Curve> ResolveBoundaries(
        string tool, Transaction tr, Database db, Curve target, IReadOnlyList<string> handles)
    {
        List<Entity> entities;
        try
        {
            entities = HandleResolver.ResolveAll(tr, db, handles, OpenMode.ForRead);
        }
        catch (InvalidOperationException ex)
        {
            throw new InvalidOperationException($"{tool}: boundaryHandles: {ex.Message}");
        }

        var result = new List<Curve>();
        foreach (var entity in entities)
        {
            if (entity.ObjectId == target.ObjectId)
            {
                continue;
            }

            if (entity is not Curve curve)
            {
                var dxf = entity.GetRXClass().DxfName;
                throw new InvalidOperationException(
                    $"{tool}: boundary entity {HandleOf(entity)} is a {EntityKinds.FromDxfName(dxf)} ({dxf}); " +
                    "boundaries must be curves (line, arc, circle, ellipse, polyline, spline).");
            }

            result.Add(curve);
        }

        if (result.Count == 0)
        {
            throw new InvalidOperationException(
                $"{tool}: 'boundaryHandles' contains only the entity being trimmed; give at least one other curve.");
        }

        return result;
    }

    /// <summary>
    /// Boundaries when none were named (like AutoCAD's "select all"): every other curve on a layer that is on and thawed
    /// whose bounding box overlaps the target's. <paramref name="requireOverlap"/> false drops the overlap test, for commands
    /// that reach beyond the target (extend grows an end toward curves that do not touch it yet).
    /// </summary>
    internal static List<Curve> FindBoundaries(string tool, Transaction tr, Database db, Curve target, bool requireOverlap = true)
    {
        var targetBox = EntityDescriber.TryGetBox(target);
        var clock = Stopwatch.StartNew();
        var layerVisible = new Dictionary<ObjectId, bool>();
        var result = new List<Curve>();

        var modelSpace = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
        foreach (ObjectId id in modelSpace)
        {
            if (id == target.ObjectId)
            {
                continue;
            }

            if (clock.Elapsed > BoundaryScanBudget)
            {
                throw new InvalidOperationException(
                    $"{tool}: searching the drawing for boundary curves took too long; pass 'boundaryHandles' to say which curves to trim against.");
            }

            // The type comes from the class name, so entities that cannot be boundaries are never opened.
            var kind = EntityKinds.FromDxfName(id.ObjectClass.DxfName);
            if (kind is not (EntityKinds.Line or EntityKinds.Circle or EntityKinds.Arc or EntityKinds.Ellipse
                or EntityKinds.Polyline or EntityKinds.Spline))
            {
                continue;
            }

            if (tr.GetObject(id, OpenMode.ForRead) is not Curve curve || !IsLayerVisible(tr, curve.LayerId, layerVisible))
            {
                continue;
            }

            if (requireOverlap && targetBox is { } box && (EntityDescriber.TryGetBox(curve) is not { } other || !box.Overlaps(other)))
            {
                continue;
            }

            result.Add(curve);
            if (result.Count > MaxBoundaries)
            {
                throw new InvalidOperationException(requireOverlap
                    ? $"{tool}: more than {MaxBoundaries} curves overlap the entity; pass 'boundaryHandles' to say which ones to trim against."
                    : $"{tool}: the drawing has more than {MaxBoundaries} curves to use as boundaries; pass 'boundaryHandles' to say which ones.");
            }
        }

        return result;
    }

    private static bool IsLayerVisible(Transaction tr, ObjectId layerId, Dictionary<ObjectId, bool> cache)
    {
        if (!cache.TryGetValue(layerId, out var visible))
        {
            var layer = (LayerTableRecord)tr.GetObject(layerId, OpenMode.ForRead);
            visible = !layer.IsOff && !layer.IsFrozen;
            cache[layerId] = visible;
        }

        return visible;
    }

    /// <summary>Index of the split piece closest to <paramref name="pick"/>, or -1 if none could be measured.</summary>
    private static int NearestPiece(DBObjectCollection pieces, Point3d pick)
    {
        var best = -1;
        var bestDistance = double.PositiveInfinity;
        for (var i = 0; i < pieces.Count; i++)
        {
            if (pieces[i] is not Curve piece)
            {
                continue;
            }

            double distance;
            try
            {
                distance = piece.GetClosestPointTo(pick, false).DistanceTo(pick);
            }
            catch (Autodesk.AutoCAD.Runtime.Exception)
            {
                continue;
            }

            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = i;
            }
        }

        return best;
    }
}
