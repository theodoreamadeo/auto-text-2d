namespace Shared.Geometry;

/// <summary>
/// The nine justification points Claude may ask for. The same nine work for single-line and multi-line text,
/// and they are AutoCAD-free here: the plugin maps them to AutoCAD's own <c>AttachmentPoint</c>.
/// </summary>
public enum TextJustify
{
    TopLeft,
    TopCenter,
    TopRight,
    MiddleLeft,
    MiddleCenter,
    MiddleRight,
    BottomLeft,
    BottomCenter,
    BottomRight,
}

/// <summary>Wire names ("top_left", "middle_center", ...) for <see cref="TextJustify"/>.</summary>
public static class TextJustifyNames
{
    /// <summary>What an omitted 'justify' means: the text sits above and to the right of the point.</summary>
    public const TextJustify Default = TextJustify.BottomLeft;

    public static readonly IReadOnlyList<string> All =
    [
        "top_left", "top_center", "top_right",
        "middle_left", "middle_center", "middle_right",
        "bottom_left", "bottom_center", "bottom_right",
    ];

    public static string Name(TextJustify justify) => All[(int)justify];

    /// <summary>
    /// Accepts the wire names, ignoring case, spaces, hyphens and underscores, and the British spelling "centre"
    /// ("Top Centre" and "topcenter" both work). A bare "left" or "center" is ambiguous and is not accepted.
    /// </summary>
    public static bool TryParse(string? text, out TextJustify justify)
    {
        justify = Default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var key = Normalize(text);
        for (var i = 0; i < All.Count; i++)
        {
            if (Normalize(All[i]) == key)
            {
                justify = (TextJustify)i;
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// "BaseLeft" -> "base_left", "BottomFit" -> "bottom_fit": names an existing text's justification for Claude, including the
    /// ones we cannot create (baseline, aligned, fit), from whatever AutoCAD calls it.
    /// </summary>
    public static string FromAutoCadName(string pascalName)
    {
        var builder = new System.Text.StringBuilder(pascalName.Length + 4);
        for (var i = 0; i < pascalName.Length; i++)
        {
            var ch = pascalName[i];
            if (char.IsUpper(ch) && i > 0)
            {
                builder.Append('_');
            }

            builder.Append(char.ToLowerInvariant(ch));
        }

        return builder.ToString();
    }

    private static string Normalize(string text) =>
        text.Trim()
            .ToLowerInvariant()
            .Replace(" ", string.Empty, StringComparison.Ordinal)
            .Replace("-", string.Empty, StringComparison.Ordinal)
            .Replace("_", string.Empty, StringComparison.Ordinal)
            .Replace("centre", "center", StringComparison.Ordinal);
}
