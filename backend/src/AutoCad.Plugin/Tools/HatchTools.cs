using Autodesk.AutoCAD.ApplicationServices.Core;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using AutoCad.Plugin.Ipc;
using Shared.Geometry;
using Shared.Tools;

namespace AutoCad.Plugin.Tools;

/// <summary>A validated create_hatch request (the dispatcher has checked the handles' shape and normalized the pattern name).</summary>
/// <param name="Handles">Handles of the closed shapes, the outer one first.</param>
/// <param name="Pattern">Upper-case pattern name; <c>SOLID</c> for a plain fill.</param>
/// <param name="Scale">Pattern scale; null means "choose it from the shapes' size".</param>
/// <param name="PointInside">World [x, y] inside the area to fill; when set, <paramref name="Handles"/> is empty and AutoCAD finds the shapes.</param>
public sealed record CreateHatchRequest(
    IReadOnlyList<string> Handles, string Pattern, double? Scale, double AngleDeg, string? Layer, int? Color, (double X, double Y)? PointInside = null);

/// <summary>create_hatch: fills closed shapes with a solid colour or a pattern. The hatch is not associative.</summary>
public static class HatchTools
{
    /// <summary>One shape to fill, read from the drawing.</summary>
    private readonly record struct Boundary(ObjectId Id, string Handle, double? Area, Box? Box);

    public static CreateHatchResult CreateHatch(CreateHatchRequest request)
    {
        const string tool = "create_hatch";
        var solid = request.Pattern == HatchMath.Solid;

        var pattern = request.Pattern;
        double? scale = null;
        double? angle = null;
        double? area = null;
        var loops = 0;
        int? lines = null;
        double[]? bbox = null;
        var boundaryHandles = new List<string>();
        var notes = new List<string>();

        // An area around a point is traced BEFORE anything is added to the drawing, so AutoCAD's search never meets a half-built hatch.
        var traced = request.PointInside is { } seed ? TraceArea(tool, seed, notes) : null;

        AppendedEntity added;
        try
        {
            added = EntityWriter.Append(
                NewHatch,
                request.Layer,
                request.Color,
                (entity, database) =>
                {
                    var hatch = (Hatch)entity;
                    var transaction = database.TransactionManager.TopTransaction
                        ?? throw new InvalidOperationException($"{tool}: internal error: no transaction is running.");
                    var steps = new Steps();

                    try
                    {
                        // Shapes given by handle, or the edge shapes traced around a point (added as temporary copies, erased again below).
                        var temporary = new List<ObjectId>();
                        var sourceHandles = traced is null ? request.Handles : AddTraced(transaction, database, traced, temporary);
                        var boundaries = ReadBoundaries(tool, transaction, database, sourceHandles);
                        if (traced is null)
                        {
                            boundaryHandles.AddRange(boundaries.Select(b => b.Handle));
                        }

                        // The pattern file (and so the line spacing) follows the drawing's MEASUREMENT setting.
                        var spacing = database.Measurement == MeasurementValue.English ? HatchMath.ImperialBaseSpacing : HatchMath.MetricBaseSpacing;
                        var union = UnionBox(boundaries);

                        var useScale = request.Scale ?? 1.0;
                        if (!solid && request.Scale is null && union is { } sized)
                        {
                            useScale = HatchMath.AutoScale(Math.Min(sized.MaxX - sized.MinX, sized.MaxY - sized.MinY), spacing);
                            notes.Add(
                                $"No scale was given, so {useScale} was used, which puts the pattern lines about {HatchMath.AutoSpacingFraction * 100}% of the " +
                                "shape's smaller side apart. Pass 'scale' to change it.");
                        }

                        if (!solid && union is { } box0)
                        {
                            var diagonal = Math.Sqrt((box0.MaxX - box0.MinX) * (box0.MaxX - box0.MinX) + (box0.MaxY - box0.MinY) * (box0.MaxY - box0.MinY));
                            try
                            {
                                HatchMath.CheckDensity(diagonal, useScale, spacing);
                            }
                            catch (ArgumentException ex)
                            {
                                throw new InvalidOperationException($"{tool}: {ex.Message} Nothing was added.");
                            }
                        }

                        Fill(steps, hatch, request, useScale, boundaries, solid);
                        var seen = ReadBack(steps, hatch, solid);

                        // Every step has run (or been refused) by now, so a failure can name all that AutoCAD refused, not only the first.
                        if (steps.Fatal)
                        {
                            throw new InvalidOperationException($"{tool}: AutoCAD could not build the hatch. It refused: {steps.Refusals}. Nothing was added.");
                        }

                        Verify(tool, seen, request, useScale, boundaries, solid, notes);
                        EraseTemporary(transaction, temporary);
                        if (steps.Ignored is { Length: > 0 } ignored)
                        {
                            notes.Add($"AutoCAD would not accept these optional settings, so they were left as they were: {ignored}.");
                        }

                        pattern = seen.PatternName ?? request.Pattern;
                        loops = seen.Loops ?? boundaries.Count;
                        area = seen.Area is { } filled ? Num.R(filled) : null;
                        if (!solid)
                        {
                            scale = Num.R(seen.Scale ?? useScale);
                            angle = Num.R(seen.AngleRad is { } radians ? radians * 180.0 / Math.PI : request.AngleDeg);
                            lines = seen.Lines;
                        }

                        SendToBack(database, transaction, hatch, notes);
                        bbox = EntityDescriber.TryGetBox(hatch) is { } box ? Num.R(box.ToArray()) : null;
                    }
                    catch (Autodesk.AutoCAD.Runtime.Exception ex)
                    {
                        // Not one of the named steps: say what we had learned so far, so the failing call can still be found.
                        var before = steps.Refusals is { Length: > 0 } so ? $" Refused before that: {so}." : string.Empty;
                        throw new InvalidOperationException(
                            $"{tool}: AutoCAD could not build the hatch ({ex.ErrorStatus}: {ex.Message}).{before} Nothing was added.");
                    }
                });
        }
        finally
        {
            // Edge shapes that never reached the drawing (the build failed first) are released here; added ones belong to the transaction.
            foreach (var loop in traced?.Where(l => !l.Added) ?? [])
            {
                loop.Shape.Dispose();
            }
        }

        return new CreateHatchResult(
            added.Handle,
            boundaryHandles.ToArray(),
            pattern,
            solid,
            scale,
            angle,
            area,
            loops,
            lines,
            added.Layer,
            bbox,
            notes.Count > 0 ? string.Join(" ", notes) : null);
    }

    /// <summary>One edge of the traced area: the shape AutoCAD returned, and the ring that stands in for it in the checks.</summary>
    private sealed class Loop(Entity shape, IReadOnlyList<(double X, double Y)> ring)
    {
        public Entity Shape { get; } = shape;

        public IReadOnlyList<(double X, double Y)> Ring { get; } = ring;

        /// <summary>True once the shape is part of the drawing's transaction, which then owns it.</summary>
        public bool Added { get; set; }
    }

    /// <summary>How many drawing objects are looked at to find the drawing's extent when the first trace finds nothing.</summary>
    private const int MaxObjectsForExtent = 20_000;

    /// <summary>
    /// Finds the closed area around a point the way clicking inside a room does (AutoCAD's own boundary tracing). Returns the edge shapes,
    /// the outer edge first, still outside the drawing. The traced edge is CHECKED against the point: the outer edge must contain it and no
    /// island may, so a trace that is not "the area around this point" (a wrong coordinate system, say) is refused instead of drawn.
    /// </summary>
    private static List<Loop> TraceArea(string tool, (double X, double Y) point, List<string> notes)
    {
        var document = Application.DocumentManager.MdiActiveDocument
            ?? throw new InvalidOperationException("No active AutoCAD drawing.");
        var editor = document.Editor;
        var world = new Point3d(point.X, point.Y, 0);
        var problems = new List<string>();

        // AutoCAD may only consider what is in the current view, so a second try frames the whole drawing (the user's view is put back).
        var loops = TryTrace(editor, world, problems);
        if (loops is null && DrawingBox(document.Database, point) is { } extent)
        {
            using var framing = ViewFraming.Frame(editor, extent);
            loops = TryTrace(editor, world, problems);
        }

        if (loops is null)
        {
            var detail = problems.Count > 0 ? $" ({string.Join("; ", problems.Distinct())})" : string.Empty;
            throw new InvalidOperationException(
                $"{tool}: no closed area was found around [{Num.Round(point.X)}, {Num.Round(point.Y)}]{detail}. The lines around that point probably leave a gap, " +
                "or the point is on a line or outside the drawing. Choose a point clearly inside the area, close the gap, or fill a closed shape by its handle " +
                "(closed ellipses and splines are not found this way: pass their handles). Nothing was added.");
        }

        var islands = loops.Count - 1;
        notes.Add(
            $"Found the area around [{Num.Round(point.X)}, {Num.Round(point.Y)}]: an outer edge of area {Num.Round(HatchMath.RingArea(loops[0].Ring))}" +
            (islands > 0 ? $" with {islands} island{(islands == 1 ? string.Empty : "s")} cut out" : string.Empty) +
            ". The hatch is not linked to the lines around it.");
        return loops;
    }

    /// <summary>Adds the traced edge shapes to Model Space as temporary shapes and returns their handles, the outer edge first.</summary>
    private static List<string> AddTraced(Transaction transaction, Database database, List<Loop> traced, List<ObjectId> temporary)
    {
        var modelSpace = (BlockTableRecord)transaction.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(database), OpenMode.ForWrite);
        var handles = new List<string>(traced.Count);
        foreach (var loop in traced)
        {
            EntityWriter.AddToModelSpace(transaction, modelSpace, loop.Shape);
            loop.Added = true;
            temporary.Add(loop.Shape.ObjectId);
            handles.Add(loop.Shape.Handle.ToString());
        }

        return handles;
    }

    /// <summary>
    /// One attempt to trace the area. Tries the point as a coordinate-system point first (what the editor calls take), then as a world
    /// point, since a wrong reading is caught by the containment check. Null when nothing usable was found; the reasons go to <paramref name="problems"/>.
    /// </summary>
    private static List<Loop>? TryTrace(Editor editor, Point3d world, List<string> problems)
    {
        var seeds = new List<Point3d> { world.TransformBy(editor.CurrentUserCoordinateSystem.Inverse()) };
        if (!seeds[0].IsEqualTo(world, new Tolerance(1e-9, 1e-9)))
        {
            seeds.Add(world);
        }

        foreach (var seed in seeds)
        {
            DBObjectCollection found;
            try
            {
                found = editor.TraceBoundary(seed, true);
            }
            catch (Autodesk.AutoCAD.Runtime.Exception ex)
            {
                problems.Add($"AutoCAD refused the search: {ex.ErrorStatus}");
                continue;
            }

            if (found.Count == 0)
            {
                problems.Add("AutoCAD found no boundary");
                continue;
            }

            var shapes = found.Cast<DBObject>().ToList();
            var loops = new List<Loop>(shapes.Count);
            var rejected = false;
            foreach (var shape in shapes)
            {
                if (ToLoop(shape, out var reason) is { } loop)
                {
                    loops.Add(loop);
                }
                else
                {
                    rejected = true;
                    problems.Add($"AutoCAD described an edge as {reason}, which cannot be filled this way");
                }
            }

            var rings = loops.Select(l => l.Ring).ToList();
            if (!rejected && HatchMath.OuterRingAround(rings, world.X, world.Y) is { } outer)
            {
                // Outer edge first, as the hatch needs; the rest by size, largest first.
                var ordered = loops.OrderBy(l => ReferenceEquals(l, loops[outer]) ? 0 : 1).ThenByDescending(l => HatchMath.RingArea(l.Ring)).ToList();
                foreach (var dropped in shapes.Where(s => ordered.All(l => !ReferenceEquals(l.Shape, s))))
                {
                    dropped.Dispose();
                }

                return ordered;
            }

            if (!rejected)
            {
                problems.Add("the edge AutoCAD traced did not surround that point");
            }

            foreach (var shape in shapes)
            {
                shape.Dispose();
            }
        }

        return null;
    }

    /// <summary>A traced shape as a loop: only a closed flat polyline or a circle, as those are what the hatch is built from.</summary>
    /// <param name="reason">When null is returned: what the shape was (its type and, for a polyline, why it is not usable).</param>
    private static Loop? ToLoop(DBObject shape, out string reason)
    {
        reason = $"a {shape.GetType().Name}";
        switch (shape)
        {
            case Autodesk.AutoCAD.DatabaseServices.Polyline polyline:
                if (!polyline.Closed)
                {
                    reason = "an open Polyline";
                    return null;
                }

                if (!IsUpright(polyline.Normal))
                {
                    reason = "a Polyline that does not face up (not flat in the XY plane)";
                    return null;
                }

                var vertices = new List<(double X, double Y, double Bulge)>(polyline.NumberOfVertices);
                for (var i = 0; i < polyline.NumberOfVertices; i++)
                {
                    var at = polyline.GetPoint2dAt(i);
                    vertices.Add((at.X, at.Y, polyline.GetBulgeAt(i)));
                }

                var ring = HatchMath.SampleRing(vertices);
                if (ring.Count < 3)
                {
                    reason = "a Polyline that does not enclose an area";
                    return null;
                }

                return new Loop(polyline, ring);

            case Circle circle:
                if (!IsUpright(circle.Normal))
                {
                    reason = "a Circle that does not face up (not flat in the XY plane)";
                    return null;
                }

                return new Loop(circle, HatchMath.CircleRing(circle.Center.X, circle.Center.Y, circle.Radius));

            default:
                return null;
        }
    }

    private static bool IsUpright(Vector3d normal) => Math.Abs(normal.X) <= 1e-9 && Math.Abs(normal.Y) <= 1e-9 && normal.Z > 0;

    /// <summary>The box around everything in Model Space and the point, or null when the drawing holds nothing measurable.</summary>
    private static Box? DrawingBox(Database database, (double X, double Y) point)
    {
        using var transaction = database.TransactionManager.StartOpenCloseTransaction();
        var modelSpace = (BlockTableRecord)transaction.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(database), OpenMode.ForRead);
        Box? union = null;
        var looked = 0;
        foreach (var id in modelSpace)
        {
            if (++looked > MaxObjectsForExtent)
            {
                break;
            }

            if (transaction.GetObject(id, OpenMode.ForRead) is Entity entity && EntityDescriber.TryGetBox(entity) is { } box)
            {
                union = union is { } current ? current.Union(box) : box;
            }
        }

        return union?.Union(new Box(point.X, point.Y, point.X, point.Y));
    }

    /// <summary>Erases the temporary edge shapes once the hatch holds its own copy of their geometry (the hatch is not linked to them).</summary>
    private static void EraseTemporary(Transaction transaction, List<ObjectId> temporary)
    {
        foreach (var id in temporary)
        {
            // Forced open: these shapes are ours and live only for this call, so a locked layer must not stop them being erased.
            ((Entity)transaction.GetObject(id, OpenMode.ForWrite, false, true)).Erase();
        }
    }

    /// <summary>Opens every shape and refuses any that cannot be a boundary: it must be closed, flat and a kind AutoCAD fills.</summary>
    private static List<Boundary> ReadBoundaries(string tool, Transaction transaction, Database database, IReadOnlyList<string> handles)
    {
        var boundaries = new List<Boundary>(handles.Count);
        foreach (var text in handles)
        {
            var entity = HandleResolver.TryResolve(transaction, database, text, out var error)
                ?? throw new InvalidOperationException($"{tool}: {error}");
            var handle = entity.Handle.ToString();

            double? area;
            switch (entity)
            {
                case Circle circle:
                    RequireUpright(tool, handle, circle.Normal);
                    area = SafeArea(() => circle.Area);
                    break;

                case Ellipse ellipse:
                    RequireClosed(tool, handle, "an elliptical arc", ellipse.Closed);
                    RequireUpright(tool, handle, ellipse.Normal);
                    area = SafeArea(() => ellipse.Area);
                    break;

                case Polyline polyline:
                    RequireClosed(tool, handle, "an open polyline", polyline.Closed);
                    RequireUpright(tool, handle, polyline.Normal);
                    area = SafeArea(() => polyline.Area);
                    break;

                case Spline spline:
                    RequireClosed(tool, handle, "an open spline", spline.Closed);
                    area = SafeArea(() => spline.Area);
                    break;

                case Line or Arc:
                    throw new InvalidOperationException(
                        $"{tool}: entity {handle} is a {EntityKinds.FromDxfName(entity.GetRXClass().DxfName)}, which is open, so it cannot be filled. " +
                        "Use a closed shape: a circle, ellipse, closed polyline (a rectangle or polygon is one) or closed spline.");

                default:
                    throw new InvalidOperationException(
                        $"{tool}: entity {handle} is a {EntityKinds.FromDxfName(entity.GetRXClass().DxfName)} and cannot be a hatch boundary. " +
                        "Use a circle, ellipse, closed polyline (a rectangle or polygon is one) or closed spline.");
            }

            boundaries.Add(new Boundary(entity.ObjectId, handle, area, EntityDescriber.TryGetBox(entity)));
        }

        return boundaries;
    }

    private static void RequireClosed(string tool, string handle, string what, bool closed)
    {
        if (!closed)
        {
            throw new InvalidOperationException(
                $"{tool}: entity {handle} is {what}, which is not closed, so it cannot be filled. Close it first, or draw a closed shape.");
        }
    }

    private static void RequireUpright(string tool, string handle, Vector3d normal)
    {
        if (Math.Abs(normal.X) > 1e-9 || Math.Abs(normal.Y) > 1e-9 || normal.Z <= 0)
        {
            throw new InvalidOperationException(
                $"{tool}: entity {handle} does not face up (its normal is not +Z), and hatches here are drawn in the XY plane only.");
        }
    }

    private static double? SafeArea(Func<double> read)
    {
        try
        {
            var value = read();
            return double.IsFinite(value) && value > 0 ? value : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>The box around all the shapes, or null when none of them has a box.</summary>
    private static Box? UnionBox(IReadOnlyList<Boundary> boundaries)
    {
        Box? union = null;
        foreach (var boundary in boundaries)
        {
            if (boundary.Box is { } box)
            {
                union = union is { } current ? current.Union(box) : box;
            }
        }

        return union;
    }

    /// <summary>A new hatch with the drawing's defaults (as AutoCAD's own samples do). Best effort: a hatch without them still works.</summary>
    private static Hatch NewHatch()
    {
        var hatch = new Hatch();
        try
        {
            hatch.SetDatabaseDefaults(Application.DocumentManager.MdiActiveDocument.Database);
        }
        catch (Autodesk.AutoCAD.Runtime.Exception)
        {
            // Left as AutoCAD made it.
        }

        return hatch;
    }

    private static bool SameNumber(double a, double b) => Math.Abs(a - b) <= 1e-9 * Math.Max(1.0, Math.Max(Math.Abs(a), Math.Abs(b)));

    /// <summary>
    /// Sets the pattern, adds one loop per shape and has AutoCAD work out the fill. Every call is a named step: a refusal is remembered rather than
    /// thrown, so that a failure can say which calls AutoCAD refused. The fill is its own object (not associative): it keeps no link to the shapes.
    /// </summary>
    private static void Fill(Steps steps, Hatch hatch, CreateHatchRequest request, double scale, IReadOnlyList<Boundary> boundaries, bool solid)
    {
        var angle = request.AngleDeg * Math.PI / 180.0;

        // A new hatch already faces +Z at elevation 0, is not associative and has the Normal style, so these are only set when they differ.
        steps.Ensure("the normal", () => hatch.Normal, v => hatch.Normal = v, Vector3d.ZAxis, (a, b) => a.IsEqualTo(b), Level.Optional);
        steps.Ensure("the elevation", () => hatch.Elevation, v => hatch.Elevation = v, 0.0, SameNumber, Level.Optional);

        // Scale and angle are tried before the pattern too (the order AutoCAD's own samples use) in case choosing the pattern resets them;
        // a refusal here is not recorded, the later attempt decides.
        if (!solid)
        {
            steps.Ensure("the pattern scale", () => hatch.PatternScale, v => hatch.PatternScale = v, scale, SameNumber, Level.Quiet);
            steps.Ensure("the pattern angle", () => hatch.PatternAngle, v => hatch.PatternAngle = v, angle, SameNumber, Level.Quiet);
        }

        try
        {
            hatch.SetHatchPattern(HatchPatternType.PreDefined, request.Pattern);
        }
        catch (Autodesk.AutoCAD.Runtime.Exception ex)
        {
            throw new InvalidOperationException(
                $"create_hatch: AutoCAD could not use the pattern '{request.Pattern}' ({ex.ErrorStatus}). It may not be in this AutoCAD's pattern file; " +
                $"try one of: {string.Join(", ", HatchMath.CommonPatterns)}. Nothing was added.");
        }

        steps.Ensure("the hatch style", () => hatch.HatchStyle, v => hatch.HatchStyle = v, HatchStyle.Normal, (a, b) => a == b, Level.Optional);
        steps.Ensure("associativity", () => hatch.Associative, v => hatch.Associative = v, false, (a, b) => a == b, Level.Optional);
        if (!solid)
        {
            steps.Ensure("the pattern scale", () => hatch.PatternScale, v => hatch.PatternScale = v, scale, SameNumber, Level.Required);
            steps.Ensure("the pattern angle", () => hatch.PatternAngle, v => hatch.PatternAngle = v, angle, SameNumber, Level.Required);
        }

        // The first shape is the outer boundary; a shape inside it is a hole (the Normal style fills every other nesting level).
        for (var i = 0; i < boundaries.Count; i++)
        {
            var type = i == 0 ? HatchLoopTypes.Outermost : HatchLoopTypes.Default;
            var id = boundaries[i].Id;
            steps.Run($"adding the boundary {boundaries[i].Handle}", () => hatch.AppendLoop(type, new ObjectIdCollection([id])), Level.Required);
        }

        steps.Run("working out the fill (EvaluateHatch)", () => hatch.EvaluateHatch(true), Level.Required);
    }

    /// <summary>Everything the hatch reports once it is built; null where AutoCAD would not say.</summary>
    private sealed record Seen(string? PatternName, int? Loops, double? Area, double? Scale, double? AngleRad, int? Lines, int? PatternDefinitions);

    /// <summary>Reads the finished hatch back. Each read is guarded on its own: one that AutoCAD refuses is only remembered.</summary>
    private static Seen ReadBack(Steps steps, Hatch hatch, bool solid) => new(
        steps.Read("the pattern name", () => hatch.PatternName),
        steps.ReadNumber("the number of loops", () => hatch.NumberOfLoops),
        steps.ReadNumber("the area", () => hatch.Area),
        solid ? null : steps.ReadNumber("the pattern scale", () => hatch.PatternScale),
        solid ? null : steps.ReadNumber("the pattern angle", () => hatch.PatternAngle),
        solid ? null : steps.ReadNumber("the number of pattern lines", () => hatch.NumberOfHatchLines),
        solid ? null : steps.ReadNumber("the number of pattern definitions", () => hatch.NumberOfPatternDefinitions));

    private enum Level
    {
        /// <summary>A refusal fails the whole call.</summary>
        Required,

        /// <summary>A refusal is remembered and reported in a note, but the hatch is still built and checked.</summary>
        Optional,

        /// <summary>A refusal is ignored: a later attempt decides.</summary>
        Quiet,
    }

    /// <summary>Runs the build calls one by one and remembers each that AutoCAD refused, so a failure can name them all.</summary>
    private sealed class Steps
    {
        private readonly List<(string Text, Level Level)> refused = [];

        public bool Fatal => refused.Any(r => r.Level == Level.Required);

        /// <summary>Every refusal, in order, for the error message.</summary>
        public string Refusals => string.Join("; ", refused.Select(r => r.Text));

        /// <summary>Refused optional steps only; empty when there were none.</summary>
        public string Ignored => string.Join("; ", refused.Where(r => r.Level == Level.Optional).Select(r => r.Text));

        public bool Run(string what, Action action, Level level)
        {
            try
            {
                action();
                return true;
            }
            catch (Autodesk.AutoCAD.Runtime.Exception ex)
            {
                refused.Add(($"{what} ({ex.ErrorStatus})", level));
                return false;
            }
        }

        /// <summary>Sets a property only when it is not already right (or cannot be read), then reports whether it is now right as far as known.</summary>
        public bool Ensure<T>(string what, Func<T> read, Action<T> write, T wanted, Func<T, T, bool> same, Level level)
        {
            try
            {
                if (same(read(), wanted))
                {
                    return true;
                }
            }
            catch (Autodesk.AutoCAD.Runtime.Exception)
            {
                // Unreadable: just try to set it.
            }

            return Run($"setting {what}", () => write(wanted), level);
        }

        public string? Read(string what, Func<string> read)
        {
            try
            {
                return read();
            }
            catch (Autodesk.AutoCAD.Runtime.Exception ex)
            {
                refused.Add(($"reading {what} ({ex.ErrorStatus})", Level.Quiet));
                return null;
            }
        }

        public T? ReadNumber<T>(string what, Func<T> read)
            where T : struct
        {
            try
            {
                return read();
            }
            catch (Autodesk.AutoCAD.Runtime.Exception ex)
            {
                refused.Add(($"reading {what} ({ex.ErrorStatus})", Level.Quiet));
                return null;
            }
        }
    }

    /// <summary>
    /// The self-check: AutoCAD must really have built what was asked for. Anything else (wrong number of loops, another pattern, nothing to fill,
    /// no pattern lines, a runaway number of them, or an area that is not the outer shape minus its holes) adds nothing.
    /// </summary>
    private static void Verify(
        string tool, Seen seen, CreateHatchRequest request, double scale, IReadOnlyList<Boundary> boundaries, bool solid, List<string> notes)
    {
        // What AutoCAD would not report cannot be checked: that is said in a note rather than failing a hatch whose build calls all succeeded.
        if (seen.Loops is { } loops && loops != boundaries.Count)
        {
            throw new InvalidOperationException(
                $"{tool}: AutoCAD kept {loops} of the {boundaries.Count} boundary shapes. Nothing was added.");
        }

        if (seen.PatternName is { } name && !string.Equals(name, request.Pattern, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"{tool}: AutoCAD applied the pattern '{name}' instead of '{request.Pattern}'. Nothing was added.");
        }

        if (seen.Area is { } area)
        {
            if (!double.IsFinite(area) || !(area > 0))
            {
                throw new InvalidOperationException(
                    $"{tool}: AutoCAD found nothing to fill inside those shapes (area 0). A shape that crosses itself cannot be filled. Nothing was added.");
            }

            var shapes = boundaries.Where(b => b.Area is not null && b.Box is not null).ToList();
            if (shapes.Count == boundaries.Count
                && HatchMath.ExpectedNetArea(shapes.Select(b => (b.Area!.Value, b.Box!.Value)).ToList()) is { } expected
                && !HatchMath.AreaMatches(area, expected))
            {
                throw new InvalidOperationException(
                    $"{tool}: AutoCAD filled an area of {Num.Round(area)} but the outer shape minus its holes is {Num.Round(expected)}, so the shapes were not " +
                    "read as intended (are the later shapes really inside the first?). Nothing was added.");
            }
        }
        else
        {
            notes.Add("AutoCAD would not report the filled area, so it was not checked against the shapes.");
        }

        if (solid)
        {
            return;
        }

        if (seen.Scale is { } kept && !SameNumber(kept, scale))
        {
            throw new InvalidOperationException(
                $"{tool}: AutoCAD kept the pattern scale {Num.Round(kept)} instead of {Num.Round(scale)}. Nothing was added.");
        }

        if (seen.Lines is not { } lines)
        {
            notes.Add("AutoCAD would not report how many pattern lines were drawn, so that was not checked.");
            return;
        }

        if (lines <= 0)
        {
            // Two causes look the same from here, and the advice differs: a name that did not load, or a scale too large.
            // Zero pattern definitions is taken to mean the name did not load.
            if (seen.PatternDefinitions is <= 0)
            {
                throw new InvalidOperationException(
                    $"{tool}: AutoCAD loaded no pattern called '{request.Pattern}', so it may not be in this AutoCAD's pattern file. " +
                    $"Try one of: {string.Join(", ", HatchMath.CommonPatterns)}. Nothing was added.");
            }

            throw new InvalidOperationException(
                $"{tool}: the pattern {request.Pattern} drew no lines inside these shapes at scale {scale}: the scale is probably too large for them. " +
                "Try a smaller scale. Nothing was added.");
        }

        if (lines > HatchMath.MaxPatternLines)
        {
            throw new InvalidOperationException(
                $"{tool}: the pattern {request.Pattern} at scale {scale} would draw {lines} lines, which is too many. Use a larger scale. Nothing was added.");
        }
    }

    /// <summary>
    /// Puts the hatch at the bottom of the draw order so that a solid fill does not hide the lines and text it covers. Best effort: if AutoCAD
    /// refuses, the hatch stays where it is and the result says so.
    /// </summary>
    private static void SendToBack(Database database, Transaction transaction, Hatch hatch, List<string> notes)
    {
        try
        {
            var modelSpace = (BlockTableRecord)transaction.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(database), OpenMode.ForRead);
            var order = (DrawOrderTable)transaction.GetObject(modelSpace.DrawOrderTableId, OpenMode.ForWrite);
            order.MoveToBottom(new ObjectIdCollection([hatch.ObjectId]));
        }
        catch (Autodesk.AutoCAD.Runtime.Exception ex)
        {
            notes.Add($"The hatch could not be sent behind the other geometry ({ex.ErrorStatus}); a solid fill may cover what is under it.");
        }
    }
}
