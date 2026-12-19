using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using AutoCad.Plugin.Tools;
using Shared.Commands;
using Shared.Geometry;
using Shared.Tools;

namespace AutoCad.Plugin.Ipc;

/// <summary>
/// extend_entity: AutoCAD's own EXTEND, run by the plugin with no clicks, to lengthen one end of a line, arc or open polyline up to
/// the nearest boundary. All-or-nothing (see <see cref="CommandRunner"/>) and double-checked: the end that was asked for must have
/// grown, the other end must not have moved, and the new end must lie ON a boundary, or everything is undone.
/// </summary>
public static class ScriptedExtend
{
    private const string Tool = "extend_entity";

    /// <summary>How far from the chosen end the pick is placed, as a share of the length (the pick must be nearer that end than the other).</summary>
    private const double PickFraction = 0.1;

    public static async Task<EditCommandResult> RunAsync(Autodesk.AutoCAD.ApplicationServices.Document doc, ExtendEntityPlan plan)
    {
        var db = doc.Database;
        var prep = Prepare(db, plan);

        // Standard mode (0) with the boundaries NAMED: in quick mode every object is a boundary. EDGEMODE 0 means only real
        // boundary objects count, never their imaginary continuation. Both are essential, so AutoCAD must keep them or nothing
        // starts. SELECTIONCYCLING only avoids a chooser popping up when objects overlap under the pick; best effort.
        var run = new ScriptedRun(
            CommandScripts.ScriptedExtend(prep.EdgeHandles, prep.PickX, prep.PickY),
            [("TRIMEXTENDMODE", 0), ("EDGEMODE", 0)],
            [("SELECTIONCYCLING", 0)],
            prep.Frame,
            ChangeRules.TargetChanged(prep.TargetHandle),
            "the entity was not changed (AutoCAD may have picked a different object, or found no boundary to extend to)",
            (database, _) => Verify(database, prep));

        var changes = await CommandRunner.RunScriptedAsync(doc, run);
        var summary = ChangeReport.Summarize(db, changes);

        return new EditCommandResult(
            "extend", "autocad", summary.Erased, summary.Created, summary.Modified, summary.Entities, summary.EntitiesTruncated);
    }

    private sealed record Prepared(
        long TargetHandle,
        bool ExtendEnd,
        IReadOnlyList<long> EdgeHandles,
        double PickX,
        double PickY,
        Box? Frame,
        Point3d StartBefore,
        Point3d EndBefore,
        double LengthBefore);

    /// <summary>Everything that can be checked WITHOUT running the command, so a bad request fails before AutoCAD is touched.</summary>
    private static Prepared Prepare(Database db, ExtendEntityPlan plan)
    {
        using var tr = db.TransactionManager.StartOpenCloseTransaction();

        var target = HandleResolver.TryResolve(tr, db, plan.Handle, out var error)
            ?? throw new InvalidOperationException($"{Tool}: {error}");

        ScriptedChecks.RequireUnlocked(Tool, tr, target);
        var curve = RequireExtendable(target);

        var length = ScriptedChecks.LengthOf(curve);
        if (!(length > 1e-9))
        {
            throw new InvalidOperationException($"{Tool}: entity {target.Handle} has no length, so there is no end to extend.");
        }

        List<Curve> boundaries;
        if (plan.BoundaryHandles is null)
        {
            boundaries = ModifyTools.FindBoundaries(Tool, tr, db, curve, requireOverlap: false);   // already limited to visible layers
        }
        else
        {
            boundaries = ModifyTools.ResolveBoundaries(Tool, tr, db, curve, plan.BoundaryHandles);
            ScriptedChecks.RequireSelectable(Tool, tr, boundaries);
        }

        if (boundaries.Count == 0)
        {
            throw new InvalidOperationException($"{Tool}: there is no other curve to extend entity {target.Handle} up to.");
        }

        var start = curve.StartPoint;
        var end = curve.EndPoint;
        var chosenEnd = plan.ExtendEnd ? end : start;

        // For lines and arcs the extension is plain geometry, so prove there is something to reach BEFORE EXTEND runs and give
        // a clear reason if not. (A polyline's extension depends on its end segment, so it relies on the checks after the run.)
        if (curve is Line or Arc && !ReachesBoundary(curve, chosenEnd, boundaries, 1e-7 * Math.Max(1.0, length)))
        {
            throw new InvalidOperationException(
                $"{Tool}: no boundary meets the extension of entity {target.Handle} beyond its {(plan.ExtendEnd ? "end" : "start")} point " +
                $"(checked {boundaries.Count} boundary curve{(boundaries.Count == 1 ? "" : "s")}), so there is nothing to extend up to. Nothing was changed.");
        }

        // The pick selects the object AND says which end: AutoCAD extends the end nearest the pick. A point a tenth of the way in
        // from the chosen end is on the entity, clearly nearer that end, and well away from the other one.
        var pick = curve.GetPointAtDist(plan.ExtendEnd ? length * (1 - PickFraction) : length * PickFraction);

        return new Prepared(
            target.Handle.Value,
            plan.ExtendEnd,
            [.. boundaries.Select(b => b.Handle.Value).Distinct()],
            pick.X,
            pick.Y,
            EntityDescriber.TryGetBox(curve),
            start,
            end,
            length);
    }

    private static Curve RequireExtendable(Entity target)
    {
        switch (target)
        {
            case Line or Arc:
                return (Curve)target;

            case Polyline { Closed: false } polyline:
                return polyline;

            case Polyline:
                throw new InvalidOperationException(
                    $"{Tool}: entity {target.Handle} is a closed polyline (a rectangle, polygon or other closed shape); it has no ends to extend.");

            default:
                var dxf = target.GetRXClass().DxfName;
                throw new InvalidOperationException(
                    $"{Tool}: entity {target.Handle} is a {EntityKinds.FromDxfName(dxf)} ({dxf}); extend works on lines, arcs and open polylines.");
        }
    }

    /// <summary>True if some boundary crosses the curve's own continuation past <paramref name="chosenEnd"/>, at a point the curve does not already reach.</summary>
    private static bool ReachesBoundary(Curve curve, Point3d chosenEnd, IReadOnlyList<Curve> boundaries, double tolerance)
    {
        // A line's continuation is asked of AutoCAD directly (ExtendThis). An arc's continuation is simply the rest of its circle, so
        // it is intersected as that FULL circle (a temporary, never added to the drawing) rather than relying on how ExtendThis treats arcs.
        using var circle = curve is Arc arc ? new Circle(arc.Center, arc.Normal, arc.Radius) : null;
        Curve probe = circle ?? curve;
        var mode = circle is null ? Intersect.ExtendThis : Intersect.OnBothOperands;

        var points = new Point3dCollection();
        foreach (var boundary in boundaries)
        {
            points.Clear();
            try
            {
                probe.IntersectWith(boundary, mode, points, IntPtr.Zero, IntPtr.Zero);
            }
            catch (Autodesk.AutoCAD.Runtime.Exception)
            {
                continue;   // a boundary AutoCAD cannot intersect with simply contributes no hits
            }

            foreach (Point3d point in points)
            {
                var onCurve = curve.GetClosestPointTo(point, false);

                // Already on the entity: not an extension.
                if (onCurve.DistanceTo(point) <= tolerance)
                {
                    continue;
                }

                // A line's continuation past its OTHER end does not help this end. (An arc continues around a circle, so a hit
                // there cannot be sided so simply; the result is checked after the run instead.)
                if (curve is Line && onCurve.DistanceTo(chosenEnd) > tolerance)
                {
                    continue;
                }

                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Checks the RESULT once EXTEND is over: the chosen end grew, the other end did not move, the entity is longer, and the new end
    /// lies on a boundary. Returns why it is wrong, or null. Reads only.
    /// </summary>
    private static string? Verify(Database db, Prepared prep)
    {
        using var tr = db.TransactionManager.StartOpenCloseTransaction();

        if (!db.TryGetObjectId(new Handle(prep.TargetHandle), out var id) || id.IsNull || id.IsErased ||
            tr.GetObject(id, OpenMode.ForRead) is not Curve after)
        {
            return "the entity is gone after the command";
        }

        var scale = Math.Max(1.0, prep.LengthBefore);
        var tolerance = 1e-7 * scale;

        var movedNow = prep.ExtendEnd ? after.EndPoint : after.StartPoint;
        var movedBefore = prep.ExtendEnd ? prep.EndBefore : prep.StartBefore;
        var otherNow = prep.ExtendEnd ? after.StartPoint : after.EndPoint;
        var otherBefore = prep.ExtendEnd ? prep.StartBefore : prep.EndBefore;

        if (otherNow.DistanceTo(otherBefore) > tolerance)
        {
            return "the other end of the entity moved, so the wrong end was extended";
        }

        if (movedNow.DistanceTo(movedBefore) <= tolerance)
        {
            return "the end that was meant to grow did not move";
        }

        if (ScriptedChecks.LengthOf(after) <= prep.LengthBefore + tolerance)
        {
            return "the entity did not get longer";
        }

        // Loose on purpose: this catches an end that landed somewhere wrong, not rounding.
        var landing = 1e-5 * scale;
        foreach (var handle in prep.EdgeHandles)
        {
            try
            {
                if (db.TryGetObjectId(new Handle(handle), out var edgeId) && !edgeId.IsNull && !edgeId.IsErased &&
                    tr.GetObject(edgeId, OpenMode.ForRead) is Curve edge &&
                    edge.GetClosestPointTo(movedNow, false).DistanceTo(movedNow) <= landing)
                {
                    return null;
                }
            }
            catch (Autodesk.AutoCAD.Runtime.Exception)
            {
                // A boundary AutoCAD cannot measure against just does not count as the one the end landed on.
            }
        }

        return "the extended end does not lie on any of the boundary curves";
    }
}
