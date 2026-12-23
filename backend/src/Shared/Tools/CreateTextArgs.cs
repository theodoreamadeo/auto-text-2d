namespace Shared.Tools;

/// <param name="Contents">The text to show, exactly as it should read. A line break (or a <paramref name="Width"/>) makes it multi-line text.</param>
/// <param name="Position">The justification point [x, y] or [x, y, z]: with 'middle_center' the text is centred on it.</param>
/// <param name="Height">Letter height in drawing units. Required: there is no sensible default without knowing the drawing's scale.</param>
/// <param name="RotationDeg">Counter-clockwise degrees; default 0.</param>
/// <param name="Justify">One of <c>TextJustifyNames.All</c>; default "bottom_left".</param>
/// <param name="Width">Wrap width for multi-line text; omit for no wrapping.</param>
/// <param name="Style">Name of an existing text style; omit for the drawing's current style.</param>
public sealed record CreateTextArgs(
    string? Contents,
    double[]? Position,
    double Height,
    double? RotationDeg = null,
    string? Justify = null,
    double? Width = null,
    string? Style = null,
    string? Layer = null,
    int? Color = null);
