using Autodesk.AutoCAD.ApplicationServices.Core;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Shared.Geometry;
using Shared.Tools;

namespace AutoCad.Plugin.Tools;

/// <summary>
/// A validated create_dimension request. The dispatcher has checked every field; for a linear or angular dimension it has also worked out the
/// layout (pure maths), while a radius or diameter dimension needs the circle from the drawing and is worked out here.
/// </summary>
/// <param name="Linear">Horizontal, vertical and aligned: where the dimension line goes.</param>
/// <param name="Angular">Angular: where the dimension arc goes.</param>
/// <param name="Start">Linear: first measured point. Angular: the point on the first side.</param>
/// <param name="End">Linear: second measured point. Angular: the point on the second side.</param>
/// <param name="Vertex">Angular only: the corner.</param>
/// <param name="Handle">Radius and diameter only: the circle or arc.</param>
/// <param name="TextOverride">Raw text to show instead of the measurement (escaped here); null means the measured value alone.</param>
public sealed record CreateDimensionRequest(
    string Type,
    LinearDimensionLayout? Linear,
    AngularDimensionLayout? Angular,
    double[]? Start,
    double[]? End,
    double[]? Vertex,
    string? Handle,
    double? AngleDeg,
    double? LeaderLength,
    string? TextOverride,
    double? TextHeight,
    string? Layer,
    int? Color);

/// <summary>create_dimension, and the dimension helpers shared with the describer and get_drawing_info.</summary>
public static class DimensionTools
{
    /// <summary>A drawn text height this far (relatively) from the requested one is reported in the result's note.</summary>
    private const double HeightTolerance = 0.02;

    /// <summary>A radius or diameter leader is never shorter than this many arrowheads, so the text clears the arrow on a small circle.</summary>
    private const double MinLeaderArrowheads = 2;

    /// <summary>What create_dimension needs from the current dimension style.</summary>
    private readonly record struct StyleMetrics(double Dimtxt, double Dimasz, double Dimscale);

    /// <summary>A circle or arc to dimension: its centre, radius and (for an arc) the counter-clockwise range of directions it covers.</summary>
    private readonly record struct RoundShape(
        double Cx, double Cy, double Radius, bool IsArc, double StartDeg, double EndDeg, string Handle);

    /// <summary>Everything that differs between the dimension types, worked out before anything is written.</summary>
    private sealed class Placement
    {
        public required Func<Dimension> Create { get; init; }

        /// <summary>What AutoCAD should measure: drawing units, or radians for an angular dimension.</summary>
        public required double Expected { get; init; }

        public bool IsAngular { get; init; }

        public double[]? Start { get; init; }

        public double[]? End { get; init; }

        public double[]? DimLinePoint { get; init; }

        public double? Offset { get; init; }

        public string? Of { get; init; }

        public double[]? Center { get; init; }

        public double? AngleDeg { get; init; }

        public double[]? ChordPoint { get; init; }

        public double? LeaderLength { get; init; }

        public double[]? Vertex { get; init; }

        public double? ArcRadius { get; init; }
    }

    public static CreateDimensionResult CreateDimension(CreateDimensionRequest request)
    {
        const string tool = "create_dimension";
        var db = (Application.DocumentManager.MdiActiveDocument
            ?? throw new InvalidOperationException("No active AutoCAD drawing.")).Database;

        var styleId = db.Dimstyle;
        var metrics = ReadStyle(tool, db, styleId, request.TextHeight is not null);
        var placement = Plan(tool, db, request, styleId, metrics);

        var measurement = 0.0;
        var displayed = string.Empty;
        var styleName = string.Empty;
        double[]? bbox = null;
        double? drawnHeight = null;

        var added = EntityWriter.Append(
            placement.Create,
            request.Layer,
            request.Color,
            (entity, database) =>
            {
                var dim = (Dimension)entity;

                if (request.TextHeight is { } wanted)
                {
                    // DIMSCALE scales the text, the arrows and the gaps together, so the dimension stays in proportion.
                    var nominal = dim.Dimtxt;
                    if (!(nominal > 0))
                    {
                        throw new InvalidOperationException(
                            $"{tool}: the dimension style has no text height (DIMTXT is 0), so textHeight cannot be applied. Nothing was changed.");
                    }

                    dim.Dimscale = wanted / nominal;
                }

                // A dimension made through the API has no geometry until its block is built; extents and measurement need it.
                dim.RecomputeDimensionBlock(true);

                measurement = dim.Measurement;
                CheckMeasurement(tool, dim, placement, measurement);

                drawnHeight = DrawnTextHeight(dim);

                // A fixed-height text style draws its own height whatever DIMTXT says, so the scale worked out from DIMTXT can miss badly.
                // One correction from what was really drawn; if the text did not respond to the scale at all, the scale goes back.
                if (request.TextHeight is { } target && drawnHeight is { } drawnFirst && Math.Abs(drawnFirst - target) > HeightTolerance * target)
                {
                    var before = dim.Dimscale;
                    dim.Dimscale = before * target / drawnFirst;
                    dim.RecomputeDimensionBlock(true);

                    var drawnSecond = DrawnTextHeight(dim);
                    if (drawnSecond is { } moved && Math.Abs(moved - drawnFirst) > 0.005 * drawnFirst)
                    {
                        drawnHeight = moved;
                    }
                    else
                    {
                        dim.Dimscale = before;
                        dim.RecomputeDimensionBlock(true);
                    }
                }

                displayed = FormatShown(dim);
                styleName = SafeString(() => dim.DimensionStyleName);
                bbox = EntityDescriber.TryGetBox(dim) is { } box ? Num.R(box.ToArray()) : null;
            });

        string? note = null;
        if (request.TextHeight is { } requested && drawnHeight is { } drawn && Math.Abs(drawn - requested) > HeightTolerance * requested)
        {
            note = $"The text was drawn {drawn} tall, not the {Num.Round(requested)} requested. " +
                   "The dimension style's text style may have a fixed height that overrides it.";
        }

        // An angular dimension reports degrees (AutoCAD measures it in radians), every other type its length.
        var reported = placement.IsAngular ? AngularDegrees(measurement, placement.Expected) : measurement;

        return new CreateDimensionResult(
            added.Handle,
            request.Type,
            Num.R(reported) ?? 0,
            displayed,
            placement.Start,
            placement.End,
            placement.DimLinePoint,
            placement.Offset,
            placement.Of,
            placement.Center,
            placement.AngleDeg,
            placement.ChordPoint,
            placement.LeaderLength,
            placement.Vertex,
            placement.ArcRadius,
            drawnHeight,
            styleName,
            added.Layer,
            bbox,
            note);
    }

    /// <summary>The factory and the expected measurement for <paramref name="request"/>; reads the circle from the drawing for radius and diameter.</summary>
    private static Placement Plan(string tool, Database db, CreateDimensionRequest request, ObjectId styleId, StyleMetrics metrics)
    {
        // DimensionText is MText-formatted, so an override is escaped like any other text ("<>" has nothing to escape and still
        // means "the measured value"). An empty string means the measured value alone.
        var text = request.TextOverride is null ? string.Empty : TextEscape.ToMText(request.TextOverride);

        if (DimensionTypes.IsLinear(request.Type))
        {
            var layout = request.Linear ?? throw new InvalidOperationException($"{tool}: internal error: no layout for a {request.Type} dimension.");
            var start = request.Start!;
            var end = request.End!;
            var first = new Point3d(start[0], start[1], 0);
            var second = new Point3d(end[0], end[1], 0);
            var dimLine = new Point3d(layout.DimLineX, layout.DimLineY, 0);

            return new Placement
            {
                Create = () => layout.Type == DimensionTypes.Aligned
                    ? new AlignedDimension(first, second, dimLine, text, styleId)
                    : new RotatedDimension(layout.RotationRad, first, second, dimLine, text, styleId),
                Expected = layout.Measurement,
                Start = Num.Round(start),
                End = Num.Round(end),
                DimLinePoint = Num.Round([layout.DimLineX, layout.DimLineY]),
                Offset = Num.Round(layout.Offset),
            };
        }

        if (request.Type == DimensionTypes.Angular)
        {
            var layout = request.Angular ?? throw new InvalidOperationException($"{tool}: internal error: no layout for an angular dimension.");
            var vertex = request.Vertex!;
            var start = request.Start!;
            var end = request.End!;
            var center = new Point3d(vertex[0], vertex[1], 0);
            var onFirst = new Point3d(start[0], start[1], 0);
            var onSecond = new Point3d(end[0], end[1], 0);
            var arcPoint = new Point3d(layout.ArcX, layout.ArcY, 0);

            return new Placement
            {
                Create = () => new Point3AngularDimension(center, onFirst, onSecond, arcPoint, text, styleId),
                Expected = layout.SweepRad,
                IsAngular = true,
                Vertex = Num.Round(vertex),
                Start = Num.Round(start),
                End = Num.Round(end),
                ArcRadius = Num.Round(layout.ArcRadius),
            };
        }

        // Radius and diameter.
        var shape = ReadRoundShape(tool, db, request.Handle ?? string.Empty);

        double angle;
        if (request.AngleDeg is { } given)
        {
            angle = DimensionMath.Mod360(given);
            if (shape.IsArc && !DimensionMath.AngleWithinArc(shape.StartDeg, shape.EndDeg, angle))
            {
                throw new InvalidOperationException(
                    $"{tool}: angleDeg {Num.Round(angle)} is not on the arc, which runs counter-clockwise from {Num.Round(shape.StartDeg)} to " +
                    $"{Num.Round(shape.EndDeg)} degrees. Pick a direction inside that range, or omit angleDeg for the middle of the arc.");
            }
        }
        else
        {
            angle = shape.IsArc ? DimensionMath.ArcMidAngleDeg(shape.StartDeg, shape.EndDeg) : DimensionMath.DefaultCircleAngleDeg;
        }

        var scale = request.TextHeight is { } height && metrics.Dimtxt > 0 ? height / metrics.Dimtxt : metrics.Dimscale;
        if (!(scale > 0))
        {
            scale = 1;
        }

        var minLeader = MinLeaderArrowheads * metrics.Dimasz * scale;
        var radial = Guard(tool, () => DimensionMath.Radial(
            request.Type, shape.Cx, shape.Cy, shape.Radius, angle, request.LeaderLength, minLeader));

        var centre = new Point3d(radial.CenterX, radial.CenterY, 0);
        var chord = new Point3d(radial.ChordX, radial.ChordY, 0);
        var farChord = new Point3d(radial.FarChordX, radial.FarChordY, 0);

        return new Placement
        {
            Create = () => request.Type == DimensionTypes.Radius
                ? new RadialDimension(centre, chord, radial.LeaderLength, text, styleId)
                : new DiametricDimension(chord, farChord, radial.LeaderLength, text, styleId),
            Expected = radial.Measurement,
            Of = shape.Handle,
            Center = Num.Round([radial.CenterX, radial.CenterY]),
            AngleDeg = Num.Round(radial.AngleDeg),
            ChordPoint = Num.Round([radial.ChordX, radial.ChordY]),
            LeaderLength = Num.Round(radial.LeaderLength),
        };
    }

    /// <summary>Opens the circle or arc named by <paramref name="handle"/> and reads what a dimension needs; anything else is refused with the reason.</summary>
    private static RoundShape ReadRoundShape(string tool, Database db, string handle)
    {
        using var tr = db.TransactionManager.StartOpenCloseTransaction();
        var entity = HandleResolver.TryResolve(tr, db, handle, out var error)
            ?? throw new InvalidOperationException($"{tool}: {error}");

        var shown = entity.Handle.ToString();
        switch (entity)
        {
            case Circle circle:
                RequireFlat(tool, shown, circle.Normal);
                return new RoundShape(circle.Center.X, circle.Center.Y, circle.Radius, false, 0, 0, shown);

            case Arc arc:
            {
                RequireFlat(tool, shown, arc.Normal);

                // As in the describer: an arc whose normal points to -Z runs clockwise in world coordinates, so its world-space
                // counter-clockwise start is its EndPoint. Everything is taken from the world-space end points.
                var flipped = arc.Normal.Z < 0;
                var startPoint = flipped ? arc.EndPoint : arc.StartPoint;
                var endPoint = flipped ? arc.StartPoint : arc.EndPoint;
                var center = arc.Center;
                var startDeg = DimensionMath.Mod360(Math.Atan2(startPoint.Y - center.Y, startPoint.X - center.X) * 180.0 / Math.PI);
                var endDeg = DimensionMath.Mod360(Math.Atan2(endPoint.Y - center.Y, endPoint.X - center.X) * 180.0 / Math.PI);
                return new RoundShape(center.X, center.Y, arc.Radius, true, startDeg, endDeg, shown);
            }

            default:
            {
                var kind = EntityKinds.FromDxfName(entity.GetRXClass().DxfName);
                var hint = kind == EntityKinds.Polyline
                    ? " (the rounded corners of a polyline are not separate arcs; to dimension one, draw a circle or arc of the same size, or use a linear dimension)"
                    : string.Empty;
                throw new InvalidOperationException(
                    $"{tool}: entity {shown} is a {kind}, but radius and diameter dimensions need a circle or an arc{hint}.");
            }
        }
    }

    private static void RequireFlat(string tool, string handle, Vector3d normal)
    {
        if (Math.Abs(normal.X) > 1e-9 || Math.Abs(normal.Y) > 1e-9)
        {
            throw new InvalidOperationException(
                $"{tool}: entity {handle} does not lie in the XY plane (its normal is not along Z), and dimensions are drawn in the XY plane only.");
        }
    }

    /// <summary>
    /// The self-check: what AutoCAD measured must be what the layout expected, else the layout convention is wrong and nothing is added.
    /// DIMLFAC (a linear scale factor, 1 by default) legitimately changes lengths, so lengths are only checked when it is 1.
    /// </summary>
    private static void CheckMeasurement(string tool, Dimension dim, Placement placement, double measured)
    {
        if (placement.IsAngular)
        {
            // AutoCAD documents the measurement of an angular dimension in radians; degrees are accepted too rather than refusing a good result.
            var degrees = placement.Expected * 180.0 / Math.PI;
            if (!Close(measured, placement.Expected) && !Close(measured, degrees))
            {
                throw new InvalidOperationException(
                    $"{tool}: AutoCAD measured {Num.Round(measured)} but {Num.Round(placement.Expected)} radians ({Num.Round(degrees)} degrees) was expected " +
                    "for these points. Nothing was added.");
            }

            return;
        }

        if (Math.Abs(dim.Dimlfac - 1) < 1e-12 && !Close(measured, placement.Expected))
        {
            throw new InvalidOperationException(
                $"{tool}: AutoCAD measured {Num.Round(measured)} but {Num.Round(placement.Expected)} was expected for these points. " +
                "Nothing was added.");
        }
    }

    private static bool Close(double a, double b) => Math.Abs(a - b) <= 1e-6 * Math.Max(1, Math.Abs(b));

    /// <summary>An angular measurement in degrees: it was accepted as radians or as degrees by <see cref="CheckMeasurement"/>.</summary>
    private static double AngularDegrees(double measured, double expectedRad) =>
        Close(measured, expectedRad) ? measured * 180.0 / Math.PI : measured;

    /// <summary>The numbers create_dimension needs from the current style. A style that is annotative cannot take <c>textHeight</c>, which works through DIMSCALE.</summary>
    private static StyleMetrics ReadStyle(string tool, Database db, ObjectId styleId, bool textHeightRequested)
    {
        using var tr = db.TransactionManager.StartOpenCloseTransaction();
        var style = (DimStyleTableRecord)tr.GetObject(styleId, OpenMode.ForRead);
        if (textHeightRequested && style.Annotative == AnnotativeStates.True)
        {
            throw new InvalidOperationException(
                $"{tool}: the current dimension style '{style.Name}' is annotative, so its size follows the annotation scale and 'textHeight' cannot " +
                "be applied. Omit textHeight, or ask the user to make a non-annotative dimension style current in AutoCAD.");
        }

        return new StyleMetrics(style.Dimtxt, style.Dimasz, style.Dimscale);
    }

    private static T Guard<T>(string tool, Func<T> compute)
    {
        try
        {
            return compute();
        }
        catch (ArgumentException ex)
        {
            throw new InvalidOperationException($"{tool}: {ex.Message}");
        }
    }

    /// <summary>
    /// The height of the text AutoCAD actually drew for <paramref name="dim"/>, read from the dimension's generated block, or null when
    /// that cannot be read. This, not DIMTXT, is the truth: a text style with a fixed height ignores DIMTXT.
    /// </summary>
    public static double? DrawnTextHeight(Dimension dim) => ReadFromBlock(dim, FirstTextHeight);

    /// <summary>
    /// The words of the text AutoCAD actually drew for <paramref name="dim"/>, in plain form, read from the dimension's generated block, or
    /// null when that cannot be read. The prefix of a radius ("R"), diameter and the degree sign of an angle are added when the block is
    /// built, so this, not the measurement formatter, is what the drawing shows.
    /// </summary>
    public static string? DrawnText(Dimension dim) => ReadFromBlock(dim, FirstText);

    /// <summary>Runs <paramref name="read"/> over the dimension's generated block; null when there is no block or anything goes wrong.</summary>
    private static T? ReadFromBlock<T>(Dimension dim, Func<Transaction, ObjectId, T?> read)
    {
        try
        {
            var blockId = dim.DimBlockId;
            if (blockId.IsNull)
            {
                return default;
            }

            // Inside a running transaction (create_dimension reads it before Commit) the block was built in THAT transaction, so it is
            // opened through it; with none running (get_entities) a short open-close transaction is enough.
            var manager = dim.Database.TransactionManager;
            if (manager.TopTransaction is { } running)
            {
                return read(running, blockId);
            }

            using var tr = manager.StartOpenCloseTransaction();
            return read(tr, blockId);
        }
        catch
        {
            // Not being able to read it only means we do not report it.
            return default;
        }
    }

    private static double? FirstTextHeight(Transaction tr, ObjectId blockId)
    {
        var block = (BlockTableRecord)tr.GetObject(blockId, OpenMode.ForRead);
        foreach (ObjectId childId in block)
        {
            var height = tr.GetObject(childId, OpenMode.ForRead) switch
            {
                MText mtext => mtext.TextHeight,
                DBText text => text.Height,
                _ => 0.0,
            };

            if (height > 0)
            {
                return Num.R(height);
            }
        }

        return null;
    }

    private static string? FirstText(Transaction tr, ObjectId blockId)
    {
        var block = (BlockTableRecord)tr.GetObject(blockId, OpenMode.ForRead);
        foreach (ObjectId childId in block)
        {
            var words = tr.GetObject(childId, OpenMode.ForRead) switch
            {
                MText mtext => mtext.Contents,
                DBText text => text.TextString,
                _ => null,
            };

            if (words is not null && TextEscape.ToPlain(words).Trim() is { Length: > 0 } plain)
            {
                return plain;
            }
        }

        return null;
    }

    /// <summary>
    /// What the dimension displays, as plain words: the text read from the dimension's block (which carries the R, diameter sign or degree
    /// sign), or, when the block cannot be read, the measurement formatted by the style. AutoCAD hands both back as MText, with codes such as
    /// <c>\A1;</c> in front when the text is centred in the dimension line, and symbol codes such as <c>%%d</c>; <c>ToPlain</c> removes them.
    /// </summary>
    public static string FormatShown(Dimension dim)
    {
        if (DrawnText(dim) is { Length: > 0 } drawn)
        {
            return drawn;
        }

        try
        {
            return TextEscape.ToPlain(dim.FormatMeasurement(dim.Measurement, dim.DimensionText)).Trim();
        }
        catch
        {
            return string.Empty;
        }
    }

    private static string SafeString(Func<string> read)
    {
        try
        {
            return read() ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }
}
