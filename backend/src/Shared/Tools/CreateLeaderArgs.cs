namespace Shared.Tools;

/// <param name="Contents">The note to show, exactly as it should read. A line break starts a new line.</param>
/// <param name="Target">Where the arrowhead points [x, y]: the thing being called out.</param>
/// <param name="TextPoint">
/// Where the note goes [x, y]: the leader runs from the target to this point, and the text starts here (to the right of it when the point is to the
/// right of the target, otherwise the text ends here).
/// </param>
/// <param name="TextHeight">Letter height in drawing units (the arrowhead is made the same size). Required: there is no sensible default without knowing the drawing's scale.</param>
public sealed record CreateLeaderArgs(
    string? Contents,
    double[]? Target,
    double[]? TextPoint,
    double TextHeight,
    string? Layer = null,
    int? Color = null);
