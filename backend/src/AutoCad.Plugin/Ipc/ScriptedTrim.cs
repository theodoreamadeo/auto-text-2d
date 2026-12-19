using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using AutoCad.Plugin.Tools;
using Shared.Commands;
using Shared.Geometry;
using Shared.Tools;

namespace AutoCad.Plugin.Ipc;

/// <summary>
/// trim_entity for shapes our own engine cannot split (circles, rectangles and other closed polylines, ellipses, splines):
/// AutoCAD's own TRIM, run by the plugin with no clicks. It is all-or-nothing (see <see cref="CommandRunner"/>), so like the
/// internal engine it either trims or changes nothing and reports an error.
/// </summary>
public static class ScriptedTrim
{
    private const string Tool = "trim_entity";

    public static async Task<TrimEntityResult> RunAsync(Autodesk.AutoCAD.ApplicationServices.Document doc, TrimEntityPlan plan)
    {
        var db = doc.Database;
        var prep = Prepare(db, plan);

        // Standard mode (0) with the cutting edges NAMED. Never quick mode: quick TRIM deletes an object that crosses nothing.
        // TRIMEXTENDMODE is essential (a wrong mode could trim the edges themselves), so AutoCAD must keep it or nothing starts.
        // SELECTIONCYCLING only avoids a chooser popping up when objects overlap under the pick; best effort.
        var run = new ScriptedRun(
            CommandScripts.ScriptedTrim(prep.EdgeHandles, prep.PickX, prep.PickY),
            [("TRIMEXTENDMODE", 0)],
            [("SELECTIONCYCLING", 0)],
            prep.Frame,
            prep.TargetHandle);

        var changes = await CommandRunner.RunScriptedAsync(doc, run);
        var summary = ChangeReport.Summarize(db, changes);

        return new TrimEntityResult(
            "autocad", summary.Erased, summary.Created, summary.Modified, null, null, summary.Entities, summary.EntitiesTruncated);
    }

    private sealed record Prepared(long TargetHandle, IReadOnlyList<long> EdgeHandles, double PickX, double PickY, Box? Frame);

    /// <summary>Everything that can be checked WITHOUT running the command, so a bad request fails before AutoCAD is touched.</summary>
    private static Prepared Prepare(Database db, TrimEntityPlan plan)
    {
        using var tr = db.TransactionManager.StartOpenCloseTransaction();

        var target = HandleResolver.TryResolve(tr, db, plan.Handle, out var error)
            ?? throw new InvalidOperationException($"{Tool}: {error}");

        // The same refusal the other edit tools give: layers are never unlocked automatically.
        var layer = (LayerTableRecord)tr.GetObject(target.LayerId, OpenMode.ForRead);
        if (layer.IsLocked)
        {
            throw new InvalidOperationException(
                $"{Tool}: entity {target.Handle} is on locked layer '{layer.Name}'. Nothing was changed. " +
                "Ask the user to unlock the layer in AutoCAD (layers are never unlocked automatically).");
        }

        if (target is not Curve curve)
        {
            var dxf = target.GetRXClass().DxfName;
            throw new InvalidOperationException(
                $"{Tool}: entity {target.Handle} is a {EntityKinds.FromDxfName(dxf)} ({dxf}); only curves (line, arc, circle, ellipse, polyline, spline) can be trimmed.");
        }

        var boundaries = plan.BoundaryHandles is null
            ? ModifyTools.FindBoundaries(Tool, tr, db, curve)
            : ModifyTools.ResolveBoundaries(Tool, tr, db, curve, plan.BoundaryHandles);

        if (boundaries.Count == 0)
        {
            throw new InvalidOperationException($"{Tool}: no other curve overlaps entity {target.Handle}, so there is nothing to trim against.");
        }

        // Prove there is something to cut BEFORE TRIM runs. (TRIM would simply do nothing, but a clear reason beats a generic one.)
        var crossings = CountCrossings(curve, boundaries);
        if (crossings == 0)
        {
            throw new InvalidOperationException(
                $"{Tool}: no boundary crosses entity {target.Handle} (checked {boundaries.Count} " +
                $"boundary curve{(boundaries.Count == 1 ? "" : "s")}), so there is nothing to trim.");
        }

        // A closed shape (a circle, a rectangle) has no ends: with a single crossing it cannot be cut into a piece to remove.
        if (curve.Closed && crossings < 2)
        {
            throw new InvalidOperationException(
                $"{Tool}: entity {target.Handle} is a closed shape and only {crossings} crossing point was found; a closed shape needs at least two " +
                "crossing points before a part of it can be removed. Nothing was changed.");
        }

        // The pick must lie ON the entity so the pick box cannot select a neighbour: snap it to the nearest point of the curve.
        var snapped = curve.GetClosestPointTo(new Point3d(plan.PickX, plan.PickY, 0), false);

        return new Prepared(
            target.Handle.Value,
            [.. boundaries.Select(b => b.Handle.Value).Distinct()],
            snapped.X,
            snapped.Y,
            EntityDescriber.TryGetBox(curve));
    }

    private static int CountCrossings(Curve curve, IReadOnlyList<Curve> boundaries)
    {
        var total = 0;
        var points = new Point3dCollection();
        foreach (var boundary in boundaries)
        {
            points.Clear();
            try
            {
                curve.IntersectWith(boundary, Intersect.OnBothOperands, points, IntPtr.Zero, IntPtr.Zero);
                total += points.Count;
            }
            catch (Autodesk.AutoCAD.Runtime.Exception)
            {
                // A boundary AutoCAD cannot intersect with simply contributes no crossings.
            }
        }

        return total;
    }
}
