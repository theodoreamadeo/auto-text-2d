using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using AutoCad.Plugin.Tools;
using Shared.Commands;
using Shared.Geometry;
using Shared.Tools;

namespace AutoCad.Plugin.Ipc;

/// <summary>
/// break_entity: AutoCAD's own BREAK, run by the plugin with no clicks, to cut a gap out of a line, arc, circle or polyline between two
/// points, or to split an open entity at one point. The two points are COORDINATES, so each is typed with the snap override and must
/// land exactly: the result is therefore CHECKED, not trusted. After the command, a piece must end at each break point, the stretch
/// between the points must be gone, and the stretches around it must still be there (see <see cref="BreakPlanner"/>); otherwise
/// everything is undone. See <see cref="CommandRunner"/> for the all-or-nothing machinery.
/// </summary>
public static class ScriptedBreak
{
    private const string Tool = "break_entity";

    /// <summary>A point further than this share of the entity's length from the entity is not "on" it: it is refused, not silently moved.</summary>
    private const double MaxSnapShare = 1e-3;

    public static async Task<EditCommandResult> RunAsync(Autodesk.AutoCAD.ApplicationServices.Document doc, BreakEntityPlan plan)
    {
        var db = doc.Database;
        var prep = Prepare(db, plan);

        // No system variables: the command takes an object and two coordinates, and nothing on screen is picked, so the view does not
        // matter either (the points are not looked for on screen) and is left alone.
        var run = new ScriptedRun(
            CommandScripts.ScriptedBreak(prep.Handle, prep.First.X, prep.First.Y, prep.Second.X, prep.Second.Y),
            [],
            [],
            null,
            ChangeRules.TargetChanged(prep.Handle),
            "the entity was not changed (AutoCAD may not have accepted the break points)",
            (database, changes) => Verify(database, changes, prep));

        var changes = await CommandRunner.RunScriptedAsync(doc, run);
        var summary = ChangeReport.Summarize(db, changes);

        return new EditCommandResult(
            "break", "autocad", summary.Erased, summary.Created, summary.Modified, summary.Entities, summary.EntitiesTruncated);
    }

    private sealed record Prepared(
        long Handle,
        Point3d First,
        Point3d Second,
        bool Closed,
        IReadOnlyList<(Point3d Point, int MinEndpoints)> Landings,
        IReadOnlyList<Point3d> Removed,
        IReadOnlyList<Point3d> Kept,
        double Tolerance);

    /// <summary>Everything that can be checked WITHOUT running the command, so a bad request fails before AutoCAD is touched.</summary>
    private static Prepared Prepare(Database db, BreakEntityPlan plan)
    {
        using var tr = db.TransactionManager.StartOpenCloseTransaction();

        var target = HandleResolver.TryResolve(tr, db, plan.Handle, out var error)
            ?? throw new InvalidOperationException($"{Tool}: {error}");

        ScriptedChecks.RequireUnlocked(Tool, tr, target);
        ScriptedChecks.RequireSelectable(Tool, tr, [target]);

        var curve = RequireBreakable(target, out var closed);

        var length = ScriptedChecks.LengthOf(curve);
        if (!(length > 1e-9))
        {
            throw new InvalidOperationException($"{Tool}: entity {target.Handle} has no length, so there is nothing to break.");
        }

        var scale = Math.Max(1.0, length);
        var tolerance = 1e-6 * scale;   // how closely the RESULT is checked

        // The points land ON the entity: the nearest point of it is used, and a point that is not close to it at all is refused
        // (it is far more likely a wrong point or a wrong entity than a request to move the point). A point at (or within rounding
        // of) an end of an open entity becomes that end EXACTLY, so AutoCAD is not left to cut a useless sliver off it.
        var (first, firstDistance) = Locate(curve, plan.FirstPoint, "firstPoint", scale, closed, length);
        (Point3d Point, double Distance)? second = plan.SecondPoint is { } sp ? Locate(curve, sp, "secondPoint", scale, closed, length) : null;

        BreakPlan breakPlan;
        try
        {
            breakPlan = BreakPlanner.Plan(
                length, closed, firstDistance, second?.Distance, BreakPlanner.EndTolerance(length), coincidence: 1e-5 * scale);
        }
        catch (ArgumentException ex)
        {
            throw new InvalidOperationException($"{Tool}: entity {target.Handle}: {ex.Message} Nothing was changed.");
        }

        try
        {
            return new Prepared(
                target.Handle.Value,
                first,
                second?.Point ?? first,   // one point twice = a break with no gap
                closed,
                [.. breakPlan.Landings.Select(l => (curve.GetPointAtDist(l.Distance), l.MinEndpoints))],
                [.. breakPlan.RemovedSamples.Select(d => curve.GetPointAtDist(d))],
                [.. breakPlan.KeptSamples.Select(d => curve.GetPointAtDist(d))],
                tolerance);
        }
        catch (Autodesk.AutoCAD.Runtime.Exception ex)
        {
            throw new InvalidOperationException($"{Tool}: could not locate the break on entity {target.Handle} ({ex.Message}). Nothing was changed.");
        }
    }

    private static Curve RequireBreakable(Entity target, out bool closed)
    {
        closed = false;

        switch (target)
        {
            case Line or Arc:
                return (Curve)target;

            case Circle circle:
                // A circle's "counter-clockwise" is relative to its own plane; one lying face-down would run the other way round
                // from what the tool promises, so it is refused rather than guessed at.
                if (!circle.Normal.IsEqualTo(Vector3d.ZAxis, new Tolerance(1e-9, 1e-9)))
                {
                    throw new InvalidOperationException(
                        $"{Tool}: circle {target.Handle} lies in a plane that is not the drawing plane (its normal is not +Z), so which arc a break removes cannot be promised. Nothing was changed.");
                }

                closed = true;
                return circle;

            case Polyline polyline:
                closed = polyline.Closed;
                return polyline;

            default:
                var dxf = target.GetRXClass().DxfName;
                throw new InvalidOperationException(
                    $"{Tool}: entity {target.Handle} is a {EntityKinds.FromDxfName(dxf)} ({dxf}); break works on lines, arcs, circles and polylines " +
                    "(ellipses and splines are not supported yet).");
        }
    }

    /// <summary>The point of the entity nearest to the given world point, with its distance along the entity from the start.</summary>
    private static (Point3d Point, double Distance) Locate(Curve curve, (double X, double Y) point, string name, double scale, bool closed, double length)
    {
        var raw = new Point3d(point.X, point.Y, 0);
        var snapped = curve.GetClosestPointTo(raw, false);
        var away = snapped.DistanceTo(raw);

        if (away > MaxSnapShare * scale)
        {
            throw new InvalidOperationException(
                $"{Tool}: '{name}' ({point.X:0.###}, {point.Y:0.###}) is {away:0.###} away from entity {curve.Handle}, which is too far to be a point on it. " +
                "Give a point on the entity (read its geometry with get_entities). Nothing was changed.");
        }

        double distance;
        try
        {
            distance = curve.GetDistAtPoint(snapped);
        }
        catch (Autodesk.AutoCAD.Runtime.Exception ex)
        {
            throw new InvalidOperationException($"{Tool}: could not measure where '{name}' lies along entity {curve.Handle} ({ex.Message}). Nothing was changed.");
        }

        // A closed shape has no ends: a point at its start vertex is an ordinary point.
        if (!closed)
        {
            switch (BreakPlanner.EndOf(distance, length))
            {
                case BreakEnd.Start:
                    return (curve.StartPoint, 0);

                case BreakEnd.End:
                    return (curve.EndPoint, length);
            }
        }

        return (snapped, distance);
    }

    /// <summary>
    /// Checks the RESULT once BREAK is over, against what <see cref="BreakPlanner"/> says it must be: a piece ends at each break
    /// point, the stretch between the points is gone, and the stretches either side are still there. Returns why it is wrong, or null.
    /// Reads only.
    /// </summary>
    private static string? Verify(Database db, ChangeSet changes, Prepared prep)
    {
        using var tr = db.TransactionManager.StartOpenCloseTransaction();

        // The pieces: whatever survives of the entity, plus anything the command created.
        var pieces = new List<Curve>();
        foreach (var handle in changes.Modified.Concat(changes.Created))
        {
            if (!db.TryGetObjectId(new Handle(handle), out var id) || id.IsNull || id.IsErased)
            {
                continue;
            }

            if (tr.GetObject(id, OpenMode.ForRead) is not Curve piece)
            {
                return $"AutoCAD also changed entity {handle:X}, which is not a curve, so this was not a clean break";
            }

            pieces.Add(piece);
        }

        if (pieces.Count == 0)
        {
            return "nothing is left of the entity after the command";
        }

        // One piece per stretch that must remain (two for a gap in the middle or a one-point split, one when the gap reaches an end
        // or the shape is closed). BREAK never makes more, so an extra piece is a sliver or a stray entity.
        if (pieces.Count != prep.Kept.Count)
        {
            return $"the break left {pieces.Count} piece{(pieces.Count == 1 ? "" : "s")} where {prep.Kept.Count} {(prep.Kept.Count == 1 ? "was" : "were")} expected";
        }

        foreach (var (point, min) in prep.Landings)
        {
            var ends = pieces.Sum(p => (p.StartPoint.DistanceTo(point) <= prep.Tolerance ? 1 : 0) + (p.EndPoint.DistanceTo(point) <= prep.Tolerance ? 1 : 0));
            if (ends < min)
            {
                return $"the break did not land at ({point.X:0.####}, {point.Y:0.####}): no piece of the entity ends there";
            }
        }

        bool OnAPiece(Point3d sample) => pieces.Any(p => p.GetClosestPointTo(sample, false).DistanceTo(sample) <= prep.Tolerance);

        var removedStillThere = prep.Removed.Count(OnAPiece);
        var keptMissing = prep.Kept.Count(sample => !OnAPiece(sample));

        // Both wrong at once on a closed shape means the OTHER part was removed: the two points were used the other way round.
        if (prep.Closed && removedStillThere > 0 && keptMissing > 0)
        {
            return "AutoCAD removed the other part of the closed shape (the part running from the second point back to the first) instead of the part from the first point to the second";
        }

        if (removedStillThere > 0)
        {
            return "the part between the two points is still there";
        }

        if (keptMissing > 0)
        {
            return "a part of the entity that should have remained is gone";
        }

        return null;
    }
}
