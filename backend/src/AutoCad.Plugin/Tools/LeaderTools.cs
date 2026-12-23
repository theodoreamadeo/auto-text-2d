using Autodesk.AutoCAD.ApplicationServices.Core;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Shared.Geometry;
using Shared.Tools;

namespace AutoCad.Plugin.Tools;

/// <summary>A validated create_leader request.</summary>
/// <param name="Contents">Raw note text (escaped here).</param>
public sealed record CreateLeaderRequest(
    string Contents,
    double TargetX,
    double TargetY,
    double TextX,
    double TextY,
    double TextHeight,
    string? Layer,
    int? Color);

/// <summary>create_leader: a multileader (MLeader) with one straight line from an arrowhead to a note.</summary>
public static class LeaderTools
{
    /// <summary>A drawn text height this far (relatively) from the requested one is reported in the result's note.</summary>
    private const double HeightTolerance = 0.02;

    public static CreateLeaderResult CreateLeader(CreateLeaderRequest request)
    {
        const string tool = "create_leader";
        var db = (Application.DocumentManager.MdiActiveDocument
            ?? throw new InvalidOperationException("No active AutoCAD drawing.")).Database;

        var target = new Point3d(request.TargetX, request.TargetY, 0);
        var textPoint = new Point3d(request.TextX, request.TextY, 0);

        RequireScalableStyle(tool, db);

        // The text sits beside the point it is given: to its right when that point is right of the target, otherwise to its left.
        var textOnRight = request.TextX >= request.TargetX;

        var lineIndex = -1;
        Point3d arrowTip = target;
        double? drawnHeight = null;
        double[]? bbox = null;
        var style = string.Empty;
        var notes = new List<string>();

        var added = EntityWriter.Append(
            () =>
            {
                var leader = new MLeader();
                try
                {
                    lineIndex = Build(db, leader, request, target, textPoint, textOnRight);
                    return leader;
                }
                catch (Autodesk.AutoCAD.Runtime.Exception ex)
                {
                    leader.Dispose();
                    throw new InvalidOperationException(
                        $"{tool}: AutoCAD could not build the leader ({ex.ErrorStatus}: {ex.Message}). Nothing was added.");
                }
                catch
                {
                    leader.Dispose();
                    throw;
                }
            },
            request.Layer,
            request.Color,
            (entity, database) =>
            {
                var leader = (MLeader)entity;

                // The arrow tip must be where it was asked to be; anything else means the build did not do what it was meant to, so nothing is added.
                arrowTip = leader.GetFirstVertex(lineIndex);
                var tolerance = 1e-6 * Math.Max(1, Math.Max(Math.Abs(request.TargetX), Math.Abs(request.TargetY)));
                if (Math.Abs(arrowTip.X - request.TargetX) > tolerance || Math.Abs(arrowTip.Y - request.TargetY) > tolerance)
                {
                    throw new InvalidOperationException(
                        $"{tool}: AutoCAD put the arrow tip at ({Num.Round(arrowTip.X)}, {Num.Round(arrowTip.Y)}) instead of " +
                        $"({Num.Round(request.TargetX)}, {Num.Round(request.TargetY)}). Nothing was added.");
                }

                if (EntityDescriber.TryGetBox(leader) is { } box)
                {
                    bbox = Num.R(box.ToArray());

                    // The extents must reach the arrow tip; a note that landed far from where it was asked to go is reported, not refused.
                    var slack = request.TextHeight;
                    if (request.TargetX < box.MinX - tolerance || request.TargetX > box.MaxX + tolerance
                        || request.TargetY < box.MinY - tolerance || request.TargetY > box.MaxY + tolerance)
                    {
                        throw new InvalidOperationException(
                            $"{tool}: the leader AutoCAD drew does not reach its target point. Nothing was added.");
                    }

                    if (request.TextX < box.MinX - slack || request.TextX > box.MaxX + slack
                        || request.TextY < box.MinY - slack || request.TextY > box.MaxY + slack)
                    {
                        notes.Add("The note does not sit where textPoint was asked for; check the bbox.");
                    }
                }

                drawnHeight = SafeHeight(leader);
                style = SafeStyleName(database, leader);
            });

        if (drawnHeight is { } drawn && Math.Abs(drawn - request.TextHeight) > HeightTolerance * request.TextHeight)
        {
            notes.Add($"The text was drawn {drawn} tall, not the {Num.Round(request.TextHeight)} requested.");
        }

        return new CreateLeaderResult(
            added.Handle,
            request.Contents,
            Num.Round([arrowTip.X, arrowTip.Y]),
            Num.Round([request.TextX, request.TextY]),
            drawnHeight,
            style,
            added.Layer,
            bbox,
            notes.Count > 0 ? string.Join(" ", notes) : null);
    }

    /// <summary>
    /// Fills a new, not yet database-resident multileader: MText content, one straight leader line from the arrow tip to the note, no
    /// landing (so the line runs straight into the text) and an arrowhead the size of the text. Returns the index of the leader line.
    /// </summary>
    private static int Build(Database db, MLeader leader, CreateLeaderRequest request, Point3d target, Point3d textPoint, bool textOnRight)
    {
        leader.SetDatabaseDefaults(db);

        // The current multileader style, named explicitly rather than trusting the defaults to pick it.
        leader.MLeaderStyle = db.MLeaderstyle;
        leader.ContentType = ContentType.MTextContent;

        // Scale 1, so the sizes below are the sizes drawn (MLEADERSCALE would otherwise multiply them).
        leader.Scale = 1.0;

        using (var content = new MText())
        {
            content.SetDatabaseDefaults(db);
            content.Contents = TextEscape.ToMText(request.Contents);
            content.TextHeight = request.TextHeight;
            content.Attachment = textOnRight ? AttachmentPoint.MiddleLeft : AttachmentPoint.MiddleRight;

            // The leader keeps its own copy of the content.
            leader.MText = content;
        }

        leader.TextHeight = request.TextHeight;
        leader.ArrowSize = request.TextHeight;
        leader.EnableLanding = false;
        leader.EnableDogleg = false;
        leader.TextLocation = textPoint;
        leader.SetTextAttachmentType(
            TextAttachmentType.AttachmentMiddle, textOnRight ? LeaderDirectionType.LeftLeader : LeaderDirectionType.RightLeader);

        // First vertex is the arrow end, last vertex the end that meets the note.
        var leaderIndex = leader.AddLeader();
        var lineIndex = leader.AddLeaderLine(leaderIndex);
        leader.AddFirstVertex(lineIndex, target);
        leader.AddLastVertex(lineIndex, textPoint);
        return lineIndex;
    }

    /// <summary>
    /// The sizes are set directly (scale 1, text height, arrow size), which an annotative style ignores in favour of the annotation scale,
    /// so such a style is refused with the reason, as <c>create_dimension</c> does for <c>textHeight</c>.
    /// </summary>
    private static void RequireScalableStyle(string tool, Database db)
    {
        using var tr = db.TransactionManager.StartOpenCloseTransaction();
        var style = (MLeaderStyle)tr.GetObject(db.MLeaderstyle, OpenMode.ForRead);
        if (style.Annotative == AnnotativeStates.True)
        {
            throw new InvalidOperationException(
                $"{tool}: the current multileader style '{style.Name}' is annotative, so its size follows the annotation scale and the text height " +
                "cannot be applied. Ask the user to make a non-annotative multileader style current in AutoCAD (for example Standard), then try again.");
        }
    }

    private static double? SafeHeight(MLeader leader)
    {
        try
        {
            using var content = leader.MText;
            var height = content.TextHeight * leader.Scale;
            return height > 0 ? Num.R(height) : null;
        }
        catch
        {
            return null;
        }
    }

    private static string SafeStyleName(Database db, MLeader leader)
    {
        try
        {
            var transaction = db.TransactionManager.TopTransaction;
            if (transaction is null)
            {
                return string.Empty;
            }

            return ((MLeaderStyle)transaction.GetObject(leader.MLeaderStyle, OpenMode.ForRead)).Name;
        }
        catch
        {
            return string.Empty;
        }
    }
}
