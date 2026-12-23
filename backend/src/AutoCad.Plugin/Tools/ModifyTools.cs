using Autodesk.AutoCAD.ApplicationServices.Core;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Shared.Geometry;
using Shared.Tools;

namespace AutoCad.Plugin.Tools;

/// <summary>A validated transform_entities request (the dispatcher has already checked every field).</summary>
/// <param name="Op">"move", "copy", "rotate", "scale" or "mirror".</param>
public sealed record TransformRequest(
    IReadOnlyList<string> Handles,
    string Op,
    (double X, double Y)? Displacement,
    int Count,
    double AngleDeg,
    double Factor,
    (double X, double Y)? BasePoint,
    (double X, double Y)? MirrorStart,
    (double X, double Y)? MirrorEnd,
    bool KeepOriginal);

/// <summary>
/// The edit tools: erase_entities, transform_entities, offset_entity. Every one follows the same three phases:
/// <list type="number">
/// <item>resolve ALL handles for read and refuse locked layers (nothing is touched yet);</item>
/// <item>mutate inside a regular transaction, with every AutoCAD failure turned into an error naming the entity, so
/// an exception before <c>Commit</c> rolls EVERYTHING back (all-or-nothing);</item>
/// <item>build the result as plain data BEFORE <c>Commit</c> (it is serialized after the document lock is released).</item>
/// </list>
/// </summary>
public static partial class ModifyTools
{
    /// <summary>What every refusal because of a locked layer tells the model to do. Layers are never unlocked automatically, only on request.</summary>
    internal const string UnlockAdvice =
        "Nothing was changed. If the user agrees, unlock the layer with set_layer (locked false) and try again, and offer to lock it again afterwards. " +
        "Layers are never unlocked automatically.";

    public const int MaxHandles = 200;
    public const int MaxCount = 100;
    public const int MaxCopiesPerCall = 500;

    /// <summary>At most this many entities are described in a result, so a 200-entity edit cannot flood the chat history.</summary>
    private const int MaxDescribed = 20;

    // ------------------------------------------------------------------ erase_entities

    public static EraseEntitiesResult Erase(IReadOnlyList<string> handles)
    {
        const string tool = "erase_entities";
        var db = ActiveDatabase();

        using var tr = db.TransactionManager.StartTransaction();
        var entities = OpenForEdit(tool, tr, db, handles, upgrade: true);

        var erased = new List<string>(entities.Count);
        foreach (var entity in entities)
        {
            var handle = HandleOf(entity);
            Edit(tool, handle, () => entity.Erase());
            erased.Add(handle);
        }

        tr.Commit();
        return new EraseEntitiesResult(erased.Count, [.. erased]);
    }

    // ------------------------------------------------------------------ transform_entities

    public static TransformEntitiesResult Transform(TransformRequest request)
    {
        const string tool = "transform_entities";
        var db = ActiveDatabase();

        using var tr = db.TransactionManager.StartTransaction();
        var entities = OpenForEdit(tool, tr, db, request.Handles, upgrade: true);

        var affected = new List<string>();          // changed in place: handles unchanged
        var created = new List<Entity>();           // new entities
        double[]? pivot = null;

        switch (request.Op)
        {
            case "move":
            {
                var d = request.Displacement!.Value;
                var matrix = Matrix3d.Displacement(new Vector3d(d.X, d.Y, 0));
                TransformInPlace(tool, entities, matrix, affected);
                break;
            }

            case "copy":
            {
                var d = request.Displacement!.Value;
                var modelSpace = OpenModelSpaceForWrite(tr, db);
                for (var k = 1; k <= request.Count; k++)
                {
                    var matrix = Matrix3d.Displacement(new Vector3d(d.X * k, d.Y * k, 0));
                    foreach (var entity in entities)
                    {
                        created.Add(AddTransformedCopy(tool, tr, modelSpace, entity, matrix));
                    }
                }

                break;
            }

            case "rotate":
            case "scale":
            {
                var (px, py) = request.BasePoint ?? CenterOfSelection(tool, entities);
                pivot = Num.Round([px, py]);
                var center = new Point3d(px, py, 0);
                var matrix = request.Op == "rotate"
                    ? Matrix3d.Rotation(ShapeMath.DegToRad(request.AngleDeg), Vector3d.ZAxis, center)
                    : Matrix3d.Scaling(request.Factor, center);
                TransformInPlace(tool, entities, matrix, affected);
                break;
            }

            case "mirror":
            {
                var start = request.MirrorStart!.Value;
                var end = request.MirrorEnd!.Value;

                // A true reflection through the vertical plane that contains the mirror line. (Mirroring(Line3d) is a
                // 180-degree rotation about the line, which leaves mirrored circles and arcs with a -Z normal.)
                var normal = new Vector3d(-(end.Y - start.Y), end.X - start.X, 0).GetNormal();
                var matrix = Matrix3d.Mirroring(new Plane(new Point3d(start.X, start.Y, 0), normal));

                // Like AutoCAD's MIRROR command, keep text readable unless the drawing's MIRRTEXT is on. Entity.TransformBy
                // alone always flips text, in BOTH branches below.
                var readableText = db.Mirrtext ? null : new ReadableTextMirror(db, start, end);

                if (request.KeepOriginal)
                {
                    var modelSpace = OpenModelSpaceForWrite(tr, db);
                    foreach (var entity in entities)
                    {
                        created.Add(AddTransformedCopy(tool, tr, modelSpace, entity, matrix, readableText));
                    }
                }
                else
                {
                    TransformInPlace(tool, entities, matrix, affected, readableText);
                }

                break;
            }

            default:
                throw new InvalidOperationException($"{tool}: unknown op '{request.Op}'.");
        }

        // Describe what changed (or was created) BEFORE commit, capped, as plain data.
        IReadOnlyList<Entity> changed = created.Count > 0 ? created : entities;
        var described = changed.Take(MaxDescribed).Select(e => EntityDescriber.Describe(e, detailed: false)).ToArray();
        var createdHandles = created.Select(HandleOf).ToArray();

        tr.Commit();
        return new TransformEntitiesResult(
            request.Op,
            [.. affected],
            createdHandles,
            pivot,
            described,
            changed.Count > MaxDescribed);
    }

    private static void TransformInPlace(
        string tool, List<Entity> entities, Matrix3d matrix, List<string> affected, ReadableTextMirror? readableText = null)
    {
        foreach (var entity in entities)
        {
            var handle = HandleOf(entity);
            var snapshot = readableText?.Capture(entity);
            Edit(tool, handle, () =>
            {
                entity.TransformBy(matrix);
                readableText?.Apply(entity, snapshot);
            });
            affected.Add(handle);
        }
    }

    private static Entity AddTransformedCopy(
        string tool, Transaction tr, BlockTableRecord modelSpace, Entity source, Matrix3d matrix,
        ReadableTextMirror? readableText = null)
    {
        var sourceHandle = HandleOf(source);
        Entity? copy = null;
        var handedToTransaction = false;
        try
        {
            var snapshot = readableText?.Capture(source);
            copy = source.GetTransformedCopy(matrix);
            EntityWriter.AddToModelSpace(tr, modelSpace, copy);
            handedToTransaction = true;
            readableText?.Apply(copy, snapshot);
            return copy;
        }
        catch (Autodesk.AutoCAD.Runtime.Exception ex)
        {
            // Once the transaction owns the copy it disposes it (and the failed call is never committed); before that it is ours.
            if (!handedToTransaction)
            {
                copy?.Dispose();
            }

            throw Named(tool, sourceHandle, ex);
        }
    }

    /// <summary>Centre of the selection's combined bounding box: the default pivot for rotate and scale.</summary>
    private static (double X, double Y) CenterOfSelection(string tool, IReadOnlyList<Entity> entities)
    {
        Box? total = null;
        foreach (var entity in entities)
        {
            if (EntityDescriber.TryGetBox(entity) is not { } box)
            {
                throw new InvalidOperationException(
                    $"{tool}: cannot work out a pivot because entity {HandleOf(entity)} has no computable extents; supply 'basePoint'.");
            }

            total = total is { } t ? t.Union(box) : box;
        }

        var b = total!.Value;
        return ((b.MinX + b.MaxX) / 2, (b.MinY + b.MaxY) / 2);
    }

    // ------------------------------------------------------------------ offset_entity

    public static OffsetEntityResult Offset(string handle, double distance, double sideX, double sideY)
    {
        const string tool = "offset_entity";
        var db = ActiveDatabase();

        using var tr = db.TransactionManager.StartTransaction();

        // The source is only read, but its layer must not be locked because the new geometry lands on that layer.
        var source = OpenForEdit(tool, tr, db, [handle], upgrade: false)[0];
        var sourceHandle = HandleOf(source);
        if (source is not Curve curve)
        {
            var dxf = source.GetRXClass().DxfName;
            throw new InvalidOperationException(
                $"{tool}: entity {sourceHandle} is a {EntityKinds.FromDxfName(dxf)} ({dxf}); " +
                "only curves (line, arc, circle, ellipse, polyline, spline) can be offset.");
        }

        // Decide WHICH SIDE first, then offset once. Offsetting both ways and keeping whichever succeeds would pick the
        // wrong side whenever the right one fails (an inward offset larger than a circle's radius, say).
        var side = new Point3d(sideX, sideY, 0);

        // Scale the tolerances to the shape itself, NOT to the offset distance: tying the trial to the distance made a
        // tiny circle offset outward by a large distance fail (its inward trial collapsed).
        var scale = EntityDescriber.TryGetBox(curve) is { } box
            ? Math.Sqrt((box.MaxX - box.MinX) * (box.MaxX - box.MinX) + (box.MaxY - box.MinY) * (box.MaxY - box.MinY))
            : 0;
        if (!(scale > 1e-9))
        {
            scale = Math.Max(distance, 1.0);
        }

        var gap = Edit(tool, sourceHandle, () => curve.GetClosestPointTo(side, false).DistanceTo(side));
        if (gap <= 1e-6 * scale)
        {
            throw new InvalidOperationException(
                $"{tool}: 'sidePoint' lies on the entity. Give a point clearly on the side the offset should go to.");
        }

        // Small enough to stay on the correct side of any shape, and well inside the gap to sidePoint so the two trial
        // curves are clearly told apart by their distance to it.
        var trial = Math.Min(Math.Min(0.001 * distance, 0.1 * gap), 0.001 * scale);

        var towardPositive = TrialGap(curve, trial, side);
        var towardNegative = TrialGap(curve, -trial, side);
        if (double.IsPositiveInfinity(towardPositive) || double.IsPositiveInfinity(towardNegative))
        {
            throw new InvalidOperationException(
                $"{tool}: could not tell which side 'sidePoint' is on; this entity cannot be offset reliably.");
        }

        var sign = towardPositive <= towardNegative ? 1.0 : -1.0;

        DBObjectCollection offsetCurves;
        try
        {
            offsetCurves = curve.GetOffsetCurves(sign * distance);
        }
        catch (Autodesk.AutoCAD.Runtime.Exception ex)
        {
            throw new InvalidOperationException(
                $"{tool}: cannot offset entity {sourceHandle} by {distance} toward that side ({ex.Message}). " +
                "An inward offset cannot be larger than the shape itself.");
        }

        var added = new List<Entity>();
        try
        {
            var modelSpace = OpenModelSpaceForWrite(tr, db);
            foreach (DBObject obj in offsetCurves)
            {
                if (obj is not Entity entity)
                {
                    continue;
                }

                Edit(tool, sourceHandle, () =>
                {
                    entity.SetPropertiesFrom(source);   // same layer, color, linetype, lineweight as the source
                    EntityWriter.AddToModelSpace(tr, modelSpace, entity);
                });
                added.Add(entity);
            }

            if (added.Count == 0)
            {
                throw new InvalidOperationException(
                    $"{tool}: AutoCAD produced no offset curve for entity {sourceHandle} at distance {distance} on that side.");
            }
        }
        finally
        {
            // Anything we did not hand to the transaction is ours to dispose.
            foreach (DBObject obj in offsetCurves)
            {
                if (obj is not Entity entity || !added.Contains(entity))
                {
                    obj.Dispose();
                }
            }
        }

        var described = added.Take(MaxDescribed).Select(e => EntityDescriber.Describe(e, detailed: false)).ToArray();
        var createdHandles = added.Select(HandleOf).ToArray();

        tr.Commit();
        return new OffsetEntityResult(createdHandles, described, added.Count > MaxDescribed);
    }

    /// <summary>Distance from <paramref name="side"/> to a tiny trial offset of the curve; infinity if the trial fails.</summary>
    private static double TrialGap(Curve curve, double signedDistance, Point3d side)
    {
        DBObjectCollection? trial = null;
        try
        {
            trial = curve.GetOffsetCurves(signedDistance);
            var best = double.PositiveInfinity;
            foreach (DBObject obj in trial)
            {
                if (obj is Curve c)
                {
                    best = Math.Min(best, c.GetClosestPointTo(side, false).DistanceTo(side));
                }
            }

            return best;
        }
        catch (Autodesk.AutoCAD.Runtime.Exception)
        {
            return double.PositiveInfinity;
        }
        finally
        {
            if (trial is not null)
            {
                foreach (DBObject obj in trial)
                {
                    obj.Dispose();
                }
            }
        }
    }

    // ------------------------------------------------------------------ shared phases and helpers

    /// <summary>
    /// Phase 1. Resolves every handle (all-or-nothing), refuses entities on locked layers (opening those for write
    /// would throw eOnLockedLayer), and only then upgrades them for write. Nothing has changed if this throws.
    /// </summary>
    private static List<Entity> OpenForEdit(
        string tool, Transaction tr, Database db, IReadOnlyList<string> handles, bool upgrade)
    {
        List<Entity> entities;
        try
        {
            entities = HandleResolver.ResolveAll(tr, db, handles, OpenMode.ForRead);
        }
        catch (InvalidOperationException ex)
        {
            throw new InvalidOperationException($"{tool}: {ex.Message}");
        }

        var locked = new List<string>();
        foreach (var entity in entities)
        {
            var layer = (LayerTableRecord)tr.GetObject(entity.LayerId, OpenMode.ForRead);
            if (layer.IsLocked)
            {
                locked.Add($"entity {HandleOf(entity)} is on locked layer '{layer.Name}'");
            }
        }

        if (locked.Count > 0)
        {
            throw new InvalidOperationException($"{tool}: {string.Join("; ", locked)}. {UnlockAdvice}");
        }

        if (upgrade)
        {
            foreach (var entity in entities)
            {
                Edit(tool, HandleOf(entity), () => entity.UpgradeOpen());
            }
        }

        return entities;
    }

    private static BlockTableRecord OpenModelSpaceForWrite(Transaction tr, Database db) =>
        (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);

    private static Database ActiveDatabase() =>
        (Application.DocumentManager.MdiActiveDocument
            ?? throw new InvalidOperationException("No active AutoCAD drawing.")).Database;

    private static string HandleOf(Entity entity) => entity.Handle.ToString();

    /// <summary>Runs an AutoCAD call, turning its exception into an error that names the tool and the entity.</summary>
    private static void Edit(string tool, string handle, Action action)
    {
        try
        {
            action();
        }
        catch (Autodesk.AutoCAD.Runtime.Exception ex)
        {
            throw Named(tool, handle, ex);
        }
    }

    private static T Edit<T>(string tool, string handle, Func<T> func)
    {
        try
        {
            return func();
        }
        catch (Autodesk.AutoCAD.Runtime.Exception ex)
        {
            throw Named(tool, handle, ex);
        }
    }

    private static InvalidOperationException Named(string tool, string handle, Autodesk.AutoCAD.Runtime.Exception ex) =>
        new($"{tool}: entity {handle}: {ex.Message}. Nothing was changed.");
}
