using System.Text.Json;
using AutoCad.Plugin.Tools;
using Shared.Geometry;
using Shared.Tools;

namespace AutoCad.Plugin.Ipc;

public static partial class ToolDispatcher
{
    private static CreateTextResult DispatchCreateText(JsonElement args)
    {
        const string tool = "create_text";
        var parsed = ParseArgs<CreateTextArgs>(args, tool);

        var contents = RequireContents(parsed.Contents, tool);

        var position = RequirePoint3d(parsed.Position, tool, "position");
        if (!double.IsFinite(position.X) || !double.IsFinite(position.Y) || !double.IsFinite(position.Z))
        {
            throw new InvalidOperationException($"{tool}: 'position' must be finite numbers.");
        }

        if (!double.IsFinite(parsed.Height) || parsed.Height <= 0)
        {
            throw new InvalidOperationException(
                $"{tool}: 'height' is required and must be a number greater than 0 (the letter height in drawing units; " +
                "choose it from the drawing's size, see get_drawing_info).");
        }

        var rotation = parsed.RotationDeg ?? 0;
        if (!double.IsFinite(rotation))
        {
            throw new InvalidOperationException($"{tool}: 'rotationDeg' must be a finite number of degrees.");
        }

        var justify = TextJustifyNames.Default;
        if (!string.IsNullOrWhiteSpace(parsed.Justify) && !TextJustifyNames.TryParse(parsed.Justify, out justify))
        {
            throw new InvalidOperationException(
                $"{tool}: 'justify' must be one of {string.Join(", ", TextJustifyNames.All)} (got '{parsed.Justify}'). Omit it for bottom_left.");
        }

        if (parsed.Width is { } width && (!double.IsFinite(width) || width <= 0))
        {
            throw new InvalidOperationException($"{tool}: 'width' must be a number greater than 0, or omitted for no wrapping.");
        }

        // A wrap width only means something to multi-line text, so asking for one makes it multi-line.
        var multiline = TextEscape.HasLineBreak(contents) || parsed.Width is not null;

        return TextTools.CreateText(new CreateTextRequest(
            contents, position.X, position.Y, position.Z, parsed.Height, rotation, justify, parsed.Width,
            string.IsNullOrWhiteSpace(parsed.Style) ? null : parsed.Style.Trim(), parsed.Layer, parsed.Color, multiline));
    }

    private static EditTextResult DispatchEditText(JsonElement args)
    {
        const string tool = "edit_text";
        var parsed = ParseArgs<EditTextArgs>(args, tool);

        if (string.IsNullOrWhiteSpace(parsed.Handle))
        {
            throw new InvalidOperationException($"{tool}: 'handle' is required.");
        }

        if (parsed.Contents is null && parsed.Height is null && parsed.RotationDeg is null)
        {
            throw new InvalidOperationException(
                $"{tool}: nothing to change. Give at least one of 'contents', 'height' or 'rotationDeg'. " +
                "To move or scale the text use transform_entities.");
        }

        var contents = parsed.Contents is null ? null : RequireContents(parsed.Contents, tool);

        if (parsed.Height is { } height && (!double.IsFinite(height) || height <= 0))
        {
            throw new InvalidOperationException($"{tool}: 'height' must be a number greater than 0.");
        }

        if (parsed.RotationDeg is { } rotation && !double.IsFinite(rotation))
        {
            throw new InvalidOperationException($"{tool}: 'rotationDeg' must be a finite number of degrees.");
        }

        return ModifyTools.EditText(parsed.Handle.Trim(), contents, parsed.Height, parsed.RotationDeg);
    }

    private static string RequireContents(string? contents, string tool)
    {
        if (string.IsNullOrWhiteSpace(contents))
        {
            throw new InvalidOperationException($"{tool}: 'contents' is required and cannot be empty (it is the text to show).");
        }

        if (contents.Length > TextEscape.MaxContentsLength)
        {
            throw new InvalidOperationException(
                $"{tool}: 'contents' is {contents.Length} characters; at most {TextEscape.MaxContentsLength} per text. Split it into several texts.");
        }

        return contents;
    }
}
