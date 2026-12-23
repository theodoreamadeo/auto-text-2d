using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Shared.Geometry;
using Shared.Tools;

namespace AutoCad.Plugin.Tools;

public static partial class ModifyTools
{
    // ------------------------------------------------------------------ edit_text

    /// <summary>
    /// Changes the contents, height and/or rotation of one single-line or multi-line text, in place (the handle stays).
    /// At least one of the three must be given (the dispatcher has checked). Same three phases as every edit tool.
    /// </summary>
    public static EditTextResult EditText(string handle, string? contents, double? height, double? rotationDeg)
    {
        const string tool = "edit_text";
        var db = ActiveDatabase();

        using var tr = db.TransactionManager.StartTransaction();
        var entity = OpenForEdit(tool, tr, db, [handle], upgrade: true)[0];
        var shown = HandleOf(entity);
        var changed = new List<string>();

        switch (entity)
        {
            case DBText text:
                // Text justified between two points (aligned/fit) has its rotation, and for aligned also its height, worked out from
                // those two points; the closing AdjustAlignment would silently undo such an edit while 'changed' still listed it.
                if (rotationDeg is not null && text.HorizontalMode is TextHorizontalMode.TextAlign or TextHorizontalMode.TextFit)
                {
                    throw new InvalidOperationException(
                        $"{tool}: entity {shown} is justified between two points (aligned or fit), so its rotation follows those points " +
                        "and cannot be set. Use transform_entities (rotate) instead. Nothing was changed.");
                }

                if (height is not null && text.HorizontalMode == TextHorizontalMode.TextAlign)
                {
                    throw new InvalidOperationException(
                        $"{tool}: entity {shown} is aligned text, whose height follows the distance between its two points and cannot be set. " +
                        "Use transform_entities (scale) instead. Nothing was changed.");
                }

                if (contents is not null)
                {
                    if (TextEscape.HasLineBreak(contents))
                    {
                        throw new InvalidOperationException(
                            $"{tool}: entity {shown} is single-line text and cannot hold a line break. " +
                            "Erase it and make new text with create_text (a line break makes multi-line text). Nothing was changed.");
                    }

                    Edit(tool, shown, () => text.TextString = contents);
                    changed.Add("contents");
                }

                if (height is { } newHeight)
                {
                    Edit(tool, shown, () => text.Height = newHeight);
                    changed.Add("height");
                }

                if (rotationDeg is { } newRotation)
                {
                    Edit(tool, shown, () => text.Rotation = ShapeMath.DegToRad(newRotation));
                    changed.Add("rotationDeg");
                }

                // Justified text keeps its justification point; its insertion point has to follow the new size or contents.
                Edit(tool, shown, () => TextTools.AdjustAlignment(text, db));
                break;

            case MText mtext:
                if (contents is not null)
                {
                    Edit(tool, shown, () => mtext.Contents = TextEscape.ToMText(contents));
                    changed.Add("contents");
                }

                if (height is { } newMHeight)
                {
                    Edit(tool, shown, () => mtext.TextHeight = newMHeight);
                    changed.Add("height");
                }

                if (rotationDeg is { } newMRotation)
                {
                    Edit(tool, shown, () => mtext.Rotation = ShapeMath.DegToRad(newMRotation));
                    changed.Add("rotationDeg");
                }

                break;

            default:
                var dxf = entity.GetRXClass().DxfName;
                throw new InvalidOperationException(
                    $"{tool}: entity {shown} is a {EntityKinds.FromDxfName(dxf)} ({dxf}), not text. Only single-line and multi-line text can be edited this way.");
        }

        var described = EntityDescriber.Describe(entity, detailed: true);

        tr.Commit();
        return new EditTextResult(shown, [.. changed], described);
    }

    // ------------------------------------------------------------------ readable text in a mirror

    /// <summary>What a text looked like before it was mirrored.</summary>
    internal abstract record TextSnapshot;

    internal sealed record SingleLineSnapshot(
        Point3d Position,
        Point3d AlignmentPoint,
        bool IsDefaultAlignment,
        AttachmentPoint Justify,
        double Rotation,
        bool MirroredX,
        bool MirroredY,
        Vector3d Normal) : TextSnapshot;

    internal sealed record MultiLineSnapshot(
        Point3d Location,
        Vector3d Direction,
        Vector3d Normal,
        AttachmentPoint Attachment) : TextSnapshot;

    /// <summary>
    /// What AutoCAD's MIRROR command does when MIRRTEXT is 0, which is its default: the text moves to the mirrored position but is
    /// NOT flipped, so it still reads left to right. <c>Entity.TransformBy</c> with a mirror matrix always flips it (the MIRRTEXT rule
    /// belongs to the command, not to the entity), so after transforming, a text gets its original direction, justification and
    /// mirror flags back, and its justification point lands on the mirror image of where it was.
    /// <para>
    /// The comparison with native MIRROR is a checkpoint item: the rule here is "same reading direction, justification point mirrored".
    /// </para>
    /// </summary>
    internal sealed class ReadableTextMirror(Database db, (double X, double Y) lineStart, (double X, double Y) lineEnd)
    {
        /// <summary>The state to restore afterwards, or null when the entity is not text or is one we leave exactly as TransformBy made it.</summary>
        public TextSnapshot? Capture(Entity entity)
        {
            switch (entity)
            {
                case DBText text:
                    // Two-point justification (aligned/fit) stretches the text between two points; there is no "same direction" to keep.
                    if (!IsFlat(text.Normal) || text.HorizontalMode is TextHorizontalMode.TextAlign or TextHorizontalMode.TextFit)
                    {
                        return null;
                    }

                    return new SingleLineSnapshot(
                        text.Position, text.AlignmentPoint, text.IsDefaultAlignment, text.Justify, text.Rotation,
                        text.IsMirroredInX, text.IsMirroredInY, text.Normal);

                case MText mtext:
                    return IsFlat(mtext.Normal)
                        ? new MultiLineSnapshot(mtext.Location, mtext.Direction, mtext.Normal, mtext.Attachment)
                        : null;

                default:
                    return null;
            }
        }

        /// <summary>Call after <c>TransformBy</c>, with the entity open for write and already in the database.</summary>
        public void Apply(Entity entity, TextSnapshot? snapshot)
        {
            switch (snapshot, entity)
            {
                case (SingleLineSnapshot s, DBText text):
                    text.Normal = s.Normal;
                    text.Justify = s.Justify;
                    text.IsMirroredInX = s.MirroredX;
                    text.IsMirroredInY = s.MirroredY;
                    text.Rotation = s.Rotation;
                    text.Position = Mirrored(s.Position);
                    if (!s.IsDefaultAlignment)
                    {
                        text.AlignmentPoint = Mirrored(s.AlignmentPoint);
                        TextTools.AdjustAlignment(text, db);
                    }

                    break;

                case (MultiLineSnapshot s, MText mtext):
                    mtext.Normal = s.Normal;
                    mtext.Direction = s.Direction;
                    mtext.Attachment = s.Attachment;
                    mtext.Location = Mirrored(s.Location);
                    break;
            }
        }

        private Point3d Mirrored(Point3d point)
        {
            var (x, y) = MirrorMath.Reflect(point.X, point.Y, lineStart.X, lineStart.Y, lineEnd.X, lineEnd.Y);
            return new Point3d(x, y, point.Z);
        }

        private static bool IsFlat(Vector3d normal) => normal.IsEqualTo(Vector3d.ZAxis, new Tolerance(1e-9, 1e-9));
    }
}
