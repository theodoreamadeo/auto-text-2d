using Autodesk.AutoCAD.ApplicationServices.Core;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Shared.Geometry;
using Shared.Tools;

namespace AutoCad.Plugin.Tools;

/// <summary>A validated create_text request (the dispatcher has already checked every field).</summary>
/// <param name="Multiline">True when the contents contain a line break or a wrap width was given: MText. Otherwise single-line text.</param>
public sealed record CreateTextRequest(
    string Contents,
    double X,
    double Y,
    double Z,
    double Height,
    double RotationDeg,
    TextJustify Justify,
    double? Width,
    string? Style,
    string? Layer,
    int? Color,
    bool Multiline);

/// <summary>create_text, and the text helpers shared with edit_text and the mirror fix.</summary>
public static class TextTools
{
    public static CreateTextResult CreateText(CreateTextRequest request)
    {
        const string tool = "create_text";
        var db = (Application.DocumentManager.MdiActiveDocument
            ?? throw new InvalidOperationException("No active AutoCAD drawing.")).Database;

        var styleId = ResolveStyle(tool, db, request.Style);
        var attachment = ToAttachment(request.Justify);
        var point = new Point3d(request.X, request.Y, request.Z);
        var rotation = ShapeMath.DegToRad(request.RotationDeg);

        double[]? bbox = null;
        var styleName = string.Empty;

        var added = EntityWriter.Append(
            () => request.Multiline
                ? NewMText(request, styleId, attachment, point, rotation)
                : NewText(request, styleId, attachment, point, rotation),
            request.Layer,
            request.Color,
            (entity, database) =>
            {
                // Single-line text with any justification but baseline-left stores its point in AlignmentPoint and only
                // gets its real insertion Position here, once it belongs to a database.
                AdjustAlignment(entity, database);

                bbox = EntityDescriber.TryGetBox(entity) is { } box ? Num.R(box.ToArray()) : null;
                styleName = StyleNameOf(entity);
            });

        return new CreateTextResult(
            added.Handle,
            request.Multiline,
            Num.Round([request.X, request.Y, request.Z]),
            Num.Round(request.Height),
            Num.Round(request.RotationDeg),
            TextJustifyNames.Name(request.Justify),
            request.Multiline && request.Width is { } width ? Num.Round(width) : null,
            styleName,
            added.Layer,
            bbox);
    }

    private static DBText NewText(
        CreateTextRequest request, ObjectId styleId, AttachmentPoint attachment, Point3d point, double rotation)
    {
        var text = new DBText
        {
            TextString = request.Contents,
            Height = request.Height,
            Rotation = rotation,
        };

        if (!styleId.IsNull)
        {
            text.TextStyleId = styleId;
        }

        // Order matters: the justification first, then BOTH points. Position is the insertion point for baseline-left text
        // and AlignmentPoint is the justification point for every other kind; AdjustAlignment reconciles them after append.
        text.Justify = attachment;
        text.Position = point;
        text.AlignmentPoint = point;
        return text;
    }

    private static MText NewMText(
        CreateTextRequest request, ObjectId styleId, AttachmentPoint attachment, Point3d point, double rotation)
    {
        var text = new MText
        {
            Contents = TextEscape.ToMText(request.Contents),
            TextHeight = request.Height,
            Location = point,
            Attachment = attachment,
        };

        if (!styleId.IsNull)
        {
            text.TextStyleId = styleId;
        }

        if (request.Width is { } width)
        {
            text.Width = width;
        }

        text.Rotation = rotation;
        return text;
    }

    /// <summary>
    /// Recomputes a single-line text's insertion point from its justification point. A no-op for baseline-left text, for
    /// text that is justified by two points (aligned/fit), and for anything that is not single-line text.
    /// </summary>
    public static void AdjustAlignment(Entity entity, Database db)
    {
        if (entity is DBText text && !text.IsDefaultAlignment)
        {
            text.AdjustAlignment(db);
        }
    }

    public static AttachmentPoint ToAttachment(TextJustify justify) => justify switch
    {
        TextJustify.TopLeft => AttachmentPoint.TopLeft,
        TextJustify.TopCenter => AttachmentPoint.TopCenter,
        TextJustify.TopRight => AttachmentPoint.TopRight,
        TextJustify.MiddleLeft => AttachmentPoint.MiddleLeft,
        TextJustify.MiddleCenter => AttachmentPoint.MiddleCenter,
        TextJustify.MiddleRight => AttachmentPoint.MiddleRight,
        TextJustify.BottomLeft => AttachmentPoint.BottomLeft,
        TextJustify.BottomCenter => AttachmentPoint.BottomCenter,
        TextJustify.BottomRight => AttachmentPoint.BottomRight,
        _ => throw new ArgumentOutOfRangeException(nameof(justify), justify, "Unknown text justification."),
    };

    public static string StyleNameOf(Entity entity)
    {
        try
        {
            return entity switch
            {
                DBText text => text.TextStyleName,
                MText mtext => mtext.TextStyleName,
                _ => string.Empty,
            };
        }
        catch
        {
            return string.Empty;
        }
    }

    /// <summary>
    /// The object id of the named text style, or the drawing's CURRENT style (TEXTSTYLE) when no name was given: it is always
    /// assigned explicitly, so the result never depends on what a new text object happens to default to.
    /// An unknown name is refused with the styles that do exist: creating styles is not something this tool does.
    /// </summary>
    private static ObjectId ResolveStyle(string tool, Database db, string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return db.Textstyle;
        }

        var wanted = name.Trim();
        using var tr = db.TransactionManager.StartTransaction();
        var table = (TextStyleTable)tr.GetObject(db.TextStyleTableId, OpenMode.ForRead);
        if (table.Has(wanted))
        {
            return table[wanted];
        }

        var names = new List<string>();
        foreach (ObjectId id in table)
        {
            var record = (TextStyleTableRecord)tr.GetObject(id, OpenMode.ForRead);
            if (!string.IsNullOrEmpty(record.Name))
            {
                names.Add(record.Name);
            }
        }

        const int cap = 30;
        var shown = string.Join(", ", names.Take(cap)) + (names.Count > cap ? ", ..." : string.Empty);
        throw new InvalidOperationException(
            $"{tool}: there is no text style named '{wanted}'. Styles in this drawing: {shown}. Omit 'style' to use the current one.");
    }
}
