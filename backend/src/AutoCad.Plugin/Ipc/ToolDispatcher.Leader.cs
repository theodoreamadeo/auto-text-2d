using System.Text.Json;
using AutoCad.Plugin.Tools;
using Shared.Tools;

namespace AutoCad.Plugin.Ipc;

public static partial class ToolDispatcher
{
    private static CreateLeaderResult DispatchCreateLeader(JsonElement args)
    {
        const string tool = "create_leader";
        var parsed = ParseArgs<CreateLeaderArgs>(args, tool);

        var contents = RequireContents(parsed.Contents, tool);
        var target = RequireFinitePoint2d(parsed.Target, tool, "target");
        var textPoint = RequireFinitePoint2d(parsed.TextPoint, tool, "textPoint");

        if (!double.IsFinite(parsed.TextHeight) || parsed.TextHeight <= 0)
        {
            throw new InvalidOperationException(
                $"{tool}: 'textHeight' is required and must be a number greater than 0 (the letter height in drawing units; " +
                "choose it from the drawing's size, see get_drawing_info).");
        }

        var distance = Math.Sqrt((target.X - textPoint.X) * (target.X - textPoint.X) + (target.Y - textPoint.Y) * (target.Y - textPoint.Y));
        if (!(distance > 1e-9))
        {
            throw new InvalidOperationException(
                $"{tool}: 'target' and 'textPoint' are the same point, so there is no leader line. Put the note beside the target, not on it.");
        }

        return LeaderTools.CreateLeader(new CreateLeaderRequest(
            contents, target.X, target.Y, textPoint.X, textPoint.Y, parsed.TextHeight, parsed.Layer, parsed.Color));
    }
}
