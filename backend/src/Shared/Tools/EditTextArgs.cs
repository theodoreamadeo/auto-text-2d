namespace Shared.Tools;

/// <param name="Handle">The text to change (single-line or multi-line).</param>
/// <param name="Contents">New contents, replacing ALL the old text (and any formatting it had). Omit to keep.</param>
/// <param name="Height">New letter height. Omit to keep.</param>
/// <param name="RotationDeg">New ABSOLUTE rotation, counter-clockwise degrees. Omit to keep.</param>
public sealed record EditTextArgs(
    string? Handle,
    string? Contents = null,
    double? Height = null,
    double? RotationDeg = null);
