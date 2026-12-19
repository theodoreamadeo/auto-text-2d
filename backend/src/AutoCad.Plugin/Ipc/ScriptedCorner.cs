using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using AutoCad.Plugin.Tools;
using Shared.Commands;
using Shared.Geometry;
using Shared.Tools;

namespace AutoCad.Plugin.Ipc;

/// <summary>
/// fillet_entities, fillet_polyline, chamfer_entities and chamfer_polyline: AutoCAD's own FILLET and CHAMFER, run by the plugin with
/// no clicks and all-or-nothing (see <see cref="CommandRunner"/>). The radius or distances never travel as typed command input: they
/// are written to FILLETRAD / CHAMFERA / CHAMFERB, read back, and restored afterwards, so the command line carries only object picks.
/// </summary>
public static class ScriptedCorner
{
    private enum Kind
    {
        Fillet,
        Chamfer,
    }

    // ------------------------------------------------------------------ two entities (or two segments of one polyline)

    public static async Task<EditCommandResult> RunFilletAsync(Autodesk.AutoCAD.ApplicationServices.Document doc, FilletEntitiesPlan plan)
    {
        var db = doc.Database;
        var prep = PreparePair(db, plan.Tool, Kind.Fillet, plan.First, plan.Second, plan.FirstPoint, plan.SecondPoint);

        // FILLETRAD and TRIMMODE decide what the command does, so AutoCAD must keep them or nothing starts.
        var run = new ScriptedRun(
            CommandScripts.ScriptedFillet(prep.FirstX, prep.FirstY, prep.SecondX, prep.SecondY),
            [("FILLETRAD", plan.Radius), ("TRIMMODE", plan.Trim ? 1 : 0)],
            [("SELECTIONCYCLING", 0)],
            prep.Frame,
            ChangeRules.CornerEdit(prep.FirstHandle, prep.SecondHandle, plan.Trim, expectNewPiece: plan.Radius > 0 && !prep.AnyPolyline),
            "the corner was not made (AutoCAD may have picked different objects, found the radius too large for these entities, or could not make them meet)");

        return await RunAsync(doc, run, "fillet");
    }

    public static async Task<EditCommandResult> RunChamferAsync(Autodesk.AutoCAD.ApplicationServices.Document doc, ChamferEntitiesPlan plan)
    {
        var db = doc.Database;
        var prep = PreparePair(db, plan.Tool, Kind.Chamfer, plan.First, plan.Second, plan.FirstPoint, plan.SecondPoint);

        // CHAMMODE 0 = chamfer by two distances (the other method uses a length and an angle, which this tool never uses).
        var run = new ScriptedRun(
            CommandScripts.ScriptedChamfer(prep.FirstX, prep.FirstY, prep.SecondX, prep.SecondY),
            [("CHAMMODE", 0), ("CHAMFERA", plan.Distance1), ("CHAMFERB", plan.Distance2), ("TRIMMODE", plan.Trim ? 1 : 0)],
            [("SELECTIONCYCLING", 0)],
            prep.Frame,
            ChangeRules.CornerEdit(
                prep.FirstHandle, prep.SecondHandle, plan.Trim, expectNewPiece: (plan.Distance1 > 0 || plan.Distance2 > 0) && !prep.AnyPolyline),
            "the corner was not made (AutoCAD may have picked different objects, found a distance too large for these entities, or could not make them meet)");

        return await RunAsync(doc, run, "chamfer");
    }

    // ------------------------------------------------------------------ every corner of one polyline

    public static async Task<EditCommandResult> RunFilletPolylineAsync(Autodesk.AutoCAD.ApplicationServices.Document doc, FilletPolylinePlan plan)
    {
        var handle = PreparePolyline(doc.Database, plan.Tool, plan.Handle);

        // An object selection, not a point: the view does not matter and nothing needs framing.
        var run = new ScriptedRun(
            CommandScripts.ScriptedFilletPolyline(handle),
            [("FILLETRAD", plan.Radius), ("TRIMMODE", 1)],
            [],
            null,
            ChangeRules.TargetChanged(handle),
            "the polyline was not changed (AutoCAD may have found every segment too short for this radius)");

        return await RunAsync(doc, run, "fillet");
    }

    public static async Task<EditCommandResult> RunChamferPolylineAsync(Autodesk.AutoCAD.ApplicationServices.Document doc, ChamferPolylinePlan plan)
    {
        var handle = PreparePolyline(doc.Database, plan.Tool, plan.Handle);

        var run = new ScriptedRun(
            CommandScripts.ScriptedChamferPolyline(handle),
            [("CHAMMODE", 0), ("CHAMFERA", plan.Distance1), ("CHAMFERB", plan.Distance2), ("TRIMMODE", 1)],
            [],
            null,
            ChangeRules.TargetChanged(handle),
            "the polyline was not changed (AutoCAD may have found every segment too short for these distances)");

        return await RunAsync(doc, run, "chamfer");
    }

    private static async Task<EditCommandResult> RunAsync(Autodesk.AutoCAD.ApplicationServices.Document doc, ScriptedRun run, string command)
    {
        var changes = await CommandRunner.RunScriptedAsync(doc, run);
        var summary = ChangeReport.Summarize(doc.Database, changes);

        return new EditCommandResult(
            command, "autocad", summary.Erased, summary.Created, summary.Modified, summary.Entities, summary.EntitiesTruncated);
    }

    // ------------------------------------------------------------------ read-only preparation

    private sealed record PairPrepared(
        long FirstHandle,
        long SecondHandle,
        double FirstX,
        double FirstY,
        double SecondX,
        double SecondY,
        Box? Frame,
        bool AnyPolyline);

    /// <summary>Everything that can be checked WITHOUT running the command, so a bad request fails before AutoCAD is touched.</summary>
    private static PairPrepared PreparePair(
        Database db, string tool, Kind kind, string firstText, string secondText, (double X, double Y)? firstPoint, (double X, double Y)? secondPoint)
    {
        using var tr = db.TransactionManager.StartOpenCloseTransaction();

        var first = HandleResolver.TryResolve(tr, db, firstText, out var firstError)
            ?? throw new InvalidOperationException($"{tool}: {firstError}");
        var second = HandleResolver.TryResolve(tr, db, secondText, out var secondError)
            ?? throw new InvalidOperationException($"{tool}: {secondError}");

        var same = first.ObjectId == second.ObjectId;

        ScriptedChecks.RequireUnlocked(tool, tr, first);
        if (!same)
        {
            ScriptedChecks.RequireUnlocked(tool, tr, second);
        }

        // A pick on an object AutoCAD cannot select (an off or frozen layer) finds nothing or a neighbour, and the leftover point is
        // then consumed by the wrong prompt. Refuse it up front.
        ScriptedChecks.RequireSelectable(tool, tr, same ? [first] : [first, second]);

        var firstCurve = RequireSupported(tool, kind, first);
        var secondCurve = same ? firstCurve : RequireSupported(tool, kind, second);

        var word = kind == Kind.Fillet ? "fillet" : "chamfer";
        double[] firstXy;
        double[] secondXy;

        if (same)
        {
            // Two segments of one polyline: the corner between them. The picks are the only way to say which two, so they must
            // sit inside two NEIGHBOURING segments (a point exactly at a vertex could belong to either).
            if (firstCurve is not Polyline polyline || firstPoint is not { } a || secondPoint is not { } b)
            {
                throw new InvalidOperationException(
                    $"{tool}: the same entity twice only works for a polyline, with a point on each of two neighbouring segments.");
            }

            var pickA = Snap(polyline, a);
            var pickB = Snap(polyline, b);
            RequireNeighbouringSegments(tool, polyline, pickA, pickB);
            firstXy = [pickA.X, pickA.Y];
            secondXy = [pickB.X, pickB.Y];
        }
        else
        {
            Point3d? corner = null;
            var tolerance = 1e-7 * Math.Max(1.0, Math.Max(ScriptedChecks.LengthOf(firstCurve), ScriptedChecks.LengthOf(secondCurve)));

            if (firstCurve is Line l1 && secondCurve is Line l2)
            {
                if (AreParallel(l1, l2))
                {
                    throw new InvalidOperationException(
                        $"{tool}: entities {first.Handle} and {second.Handle} are parallel lines, so they never meet and there is no corner to {word}. Nothing was changed.");
                }

                corner = ApparentCorner(l1, l2)
                    ?? throw new InvalidOperationException(
                        $"{tool}: entities {first.Handle} and {second.Handle} are parallel lines, so they never meet and there is no corner to {word}. Nothing was changed.");

                // Where the two lines meet if each is continued. If that spot is in the MIDDLE of either line (a cross, or a T, even with a
                // gap between them), the picks decide which side of it each line keeps, so they cannot be guessed.
                if ((firstPoint is null || secondPoint is null) && (LiesInside(l1, corner.Value, tolerance) || LiesInside(l2, corner.Value, tolerance)))
                {
                    throw new InvalidOperationException(
                        $"{tool}: the corner of entities {first.Handle} and {second.Handle} is in the middle of at least one of them (they cross, or one ends against the other, " +
                        "possibly with a gap), so AutoCAD needs to know which part of each to keep. Give both 'firstPoint' and 'secondPoint': a point on the part of each entity that should REMAIN. " +
                        "Nothing was changed.");
                }
            }
            else if (firstPoint is null || secondPoint is null)
            {
                // The middle of an arc or of a whole polyline says nothing about which corner or which segment is meant.
                throw new InvalidOperationException(
                    $"{tool}: when either entity is an arc or a polyline, both 'firstPoint' and 'secondPoint' are required: a point on the part of each entity that " +
                    "should REMAIN (for a polyline, on the segment next to the corner). Nothing was changed.");
            }

            var pickA = firstPoint is { } fp ? Snap(firstCurve, fp) : Middle(firstCurve, tool, first);
            var pickB = secondPoint is { } sp ? Snap(secondCurve, sp) : Middle(secondCurve, tool, second);

            // A point sitting exactly on the corner is on neither side of it.
            if (corner is { } c && (pickA.DistanceTo(c) <= tolerance || pickB.DistanceTo(c) <= tolerance))
            {
                throw new InvalidOperationException(
                    $"{tool}: a point is exactly at the corner where the entities meet, so it does not say which side to keep. Move it onto the part that should remain. Nothing was changed.");
            }

            firstXy = [pickA.X, pickA.Y];
            secondXy = [pickB.X, pickB.Y];
        }

        // Both entities on screen: the picks are object selections, which only find what is in view.
        var frame = EntityDescriber.TryGetBox(firstCurve) is { } fb
            ? (EntityDescriber.TryGetBox(secondCurve) is { } sb ? fb.Union(sb) : fb)
            : EntityDescriber.TryGetBox(secondCurve);

        return new PairPrepared(
            first.Handle.Value,
            second.Handle.Value,
            firstXy[0],
            firstXy[1],
            secondXy[0],
            secondXy[1],
            frame,
            firstCurve is Polyline || secondCurve is Polyline);
    }

    /// <summary>The polyline for the whole-polyline tools: editable, a lightweight polyline, with at least one corner.</summary>
    private static long PreparePolyline(Database db, string tool, string handleText)
    {
        using var tr = db.TransactionManager.StartOpenCloseTransaction();

        var target = HandleResolver.TryResolve(tr, db, handleText, out var error)
            ?? throw new InvalidOperationException($"{tool}: {error}");

        ScriptedChecks.RequireUnlocked(tool, tr, target);
        ScriptedChecks.RequireSelectable(tool, tr, [target]);

        if (target is not Polyline polyline)
        {
            var dxf = target.GetRXClass().DxfName;
            throw new InvalidOperationException(
                $"{tool}: entity {target.Handle} is a {EntityKinds.FromDxfName(dxf)} ({dxf}); this tool works on polylines (rectangles and polygons are polylines).");
        }

        if (polyline.NumberOfVertices < 3)
        {
            throw new InvalidOperationException(
                $"{tool}: polyline {target.Handle} has only {polyline.NumberOfVertices} vertices, so it has no corner between two segments.");
        }

        return target.Handle.Value;
    }

    private static Curve RequireSupported(string tool, Kind kind, Entity entity)
    {
        switch (entity)
        {
            case Line or Polyline:
                return (Curve)entity;

            case Arc when kind == Kind.Fillet:
                return (Arc)entity;

            default:
                var dxf = entity.GetRXClass().DxfName;
                var supported = kind == Kind.Fillet ? "lines, arcs and polylines" : "lines and polylines";
                throw new InvalidOperationException(
                    $"{tool}: entity {entity.Handle} is a {EntityKinds.FromDxfName(dxf)} ({dxf}); this tool works on {supported}.");
        }
    }

    /// <summary>The point of the curve nearest to the given world point, so the pick lies ON the entity and cannot select a neighbour.</summary>
    private static Point3d Snap(Curve curve, (double X, double Y) point) =>
        curve.GetClosestPointTo(new Point3d(point.X, point.Y, 0), false);

    /// <summary>The default pick: the middle of the entity, which suits two lines meeting at a corner (each is kept whole).</summary>
    private static Point3d Middle(Curve curve, string tool, Entity entity)
    {
        var length = ScriptedChecks.LengthOf(curve);
        if (!(length > 1e-9))
        {
            throw new InvalidOperationException($"{tool}: entity {entity.Handle} has no length.");
        }

        return curve.GetPointAtDist(length / 2);
    }

    private static bool AreParallel(Line a, Line b)
    {
        var d1 = a.EndPoint - a.StartPoint;
        var d2 = b.EndPoint - b.StartPoint;
        var scale = d1.Length * d2.Length;
        return scale > 0 && d1.CrossProduct(d2).Length / scale < 1e-9;
    }

    /// <summary>Where two lines meet when each is continued without end (they are not parallel); null if AutoCAD finds no meeting point.</summary>
    private static Point3d? ApparentCorner(Line a, Line b)
    {
        var points = new Point3dCollection();
        try
        {
            a.IntersectWith(b, Intersect.ExtendBoth, points, IntPtr.Zero, IntPtr.Zero);
        }
        catch (Autodesk.AutoCAD.Runtime.Exception)
        {
            return null;
        }

        return points.Count > 0 ? points[0] : null;
    }

    /// <summary>True if the point is ON the line, strictly between its two ends (the line continues past it on both sides).</summary>
    private static bool LiesInside(Line line, Point3d point, double tolerance) =>
        line.GetClosestPointTo(point, false).DistanceTo(point) <= tolerance &&
        point.DistanceTo(line.StartPoint) > tolerance &&
        point.DistanceTo(line.EndPoint) > tolerance;

    /// <summary>The two points must lie inside two segments that share a corner (next to each other, or first and last of a closed polyline).</summary>
    private static void RequireNeighbouringSegments(string tool, Polyline polyline, Point3d a, Point3d b)
    {
        var segments = polyline.Closed ? polyline.NumberOfVertices : polyline.NumberOfVertices - 1;
        var i = SegmentOf(tool, polyline, a, segments);
        var j = SegmentOf(tool, polyline, b, segments);

        if (i == j)
        {
            throw new InvalidOperationException(
                $"{tool}: both points are on the same segment (number {i + 1}) of polyline {polyline.Handle}. Give one point on each of the two segments that meet at the corner.");
        }

        var neighbours = Math.Abs(i - j) == 1 || (polyline.Closed && segments > 2 && Math.Abs(i - j) == segments - 1);
        if (!neighbours)
        {
            throw new InvalidOperationException(
                $"{tool}: the points are on segments {i + 1} and {j + 1} of polyline {polyline.Handle}, which do not meet at a corner. " +
                "Give a point on each of two neighbouring segments.");
        }
    }

    /// <summary>The 0-based segment a point (already on the polyline) lies in; refuses a point sitting exactly on a vertex.</summary>
    private static int SegmentOf(string tool, Polyline polyline, Point3d onPolyline, int segments)
    {
        double parameter;
        try
        {
            parameter = polyline.GetParameterAtPoint(onPolyline);
        }
        catch (Autodesk.AutoCAD.Runtime.Exception ex)
        {
            throw new InvalidOperationException($"{tool}: could not place a point on polyline {polyline.Handle} ({ex.Message}).");
        }

        var segment = (int)Math.Floor(parameter);
        var fraction = parameter - segment;
        if (fraction < 1e-6 || fraction > 1 - 1e-6)
        {
            throw new InvalidOperationException(
                $"{tool}: a point is exactly on a vertex of polyline {polyline.Handle}, so it is not clear which segment it means. " +
                "Pick a point inside the segment, away from the corner.");
        }

        return Math.Clamp(segment, 0, segments - 1);
    }
}
