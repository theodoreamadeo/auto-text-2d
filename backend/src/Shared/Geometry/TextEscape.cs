using System.Text;

namespace Shared.Geometry;

/// <summary>
/// Turns what the user wants printed into what AutoCAD stores. Multi-line text (MText) reads backslashes, braces and
/// line breaks as formatting, so plain text has to be escaped to appear exactly as written.
/// </summary>
public static class TextEscape
{
    /// <summary>A sanity cap per text object; a drawing label is not a document.</summary>
    public const int MaxContentsLength = 5000;

    public static bool HasLineBreak(string text) => text.Contains('\n') || text.Contains('\r');

    /// <summary>Formatting codes that end at a semicolon, such as <c>\A1;</c> (alignment), <c>\H2.5x;</c> (height) or <c>\fArial|b1;</c> (font).</summary>
    private const string SemicolonCodes = "AHWTQCcfFp";

    /// <summary>
    /// What the text SAYS, from stored MText: formatting codes are dropped (alignment, height, font, colour, underline and the like),
    /// <c>\\ \{ \}</c> become a backslash and braces, <c>\P</c> a line break, <c>\~</c> a space, and a stacked fraction <c>\S1/2;</c> its
    /// plain form "1/2". Grouping braces are dropped. A backslash that starts nothing we know is kept as it is. This is for text that
    /// AutoCAD formats itself, such as the value on a dimension, which comes back as <c>\A1;50.0000</c> for text centred in its line.
    /// </summary>
    public static string ToPlain(string stored)
    {
        var builder = new StringBuilder(stored.Length);
        for (var i = 0; i < stored.Length; i++)
        {
            var ch = stored[i];

            if (ch is '{' or '}')
            {
                continue;
            }

            // AutoCAD's own symbol codes, which angular, radius and diameter values are formatted with: %%d degree, %%p plus-minus, %%c diameter.
            if (ch == '%' && i + 2 < stored.Length && stored[i + 1] == '%')
            {
                var symbol = char.ToLowerInvariant(stored[i + 2]) switch
                {
                    'd' => '°',
                    'p' => '±',
                    'c' => '⌀',
                    _ => '\0',
                };

                if (symbol != '\0')
                {
                    builder.Append(symbol);
                    i += 2;
                    continue;
                }
            }

            if (ch != '\\' || i + 1 >= stored.Length)
            {
                builder.Append(ch);
                continue;
            }

            var code = stored[i + 1];
            switch (code)
            {
                case '\\':
                case '{':
                case '}':
                    builder.Append(code);
                    i++;
                    continue;
                case 'P':
                    builder.Append('\n');
                    i++;
                    continue;
                case '~':
                    builder.Append(' ');
                    i++;
                    continue;
                case 'L' or 'l' or 'O' or 'o' or 'K' or 'k':
                    i++;
                    continue;
                case 'S':
                {
                    var end = stored.IndexOf(';', i + 2);
                    if (end > 0)
                    {
                        builder.Append(stored[(i + 2)..end].Replace('#', '/').Replace('^', '/'));
                        i = end;
                        continue;
                    }

                    break;
                }

                default:
                    if (SemicolonCodes.Contains(code))
                    {
                        var end = stored.IndexOf(';', i + 2);
                        if (end > 0)
                        {
                            i = end;
                            continue;
                        }
                    }

                    break;
            }

            // Not a code we know: keep the backslash.
            builder.Append(ch);
        }

        return builder.ToString();
    }

    /// <summary>
    /// The reverse of <see cref="ToMText"/>, for reading stored text back as the user typed it: <c>\\</c>, <c>\{</c>, <c>\}</c> and the paragraph
    /// code <c>\P</c> are turned back into a backslash, braces and a line break. Any other formatting code (fonts, colours, stacking) is left
    /// exactly as it is, so what comes back is plain where it can be and never loses information.
    /// </summary>
    public static string FromMText(string stored)
    {
        var builder = new StringBuilder(stored.Length);
        for (var i = 0; i < stored.Length; i++)
        {
            var ch = stored[i];
            if (ch == '\\' && i + 1 < stored.Length)
            {
                var next = stored[i + 1];
                switch (next)
                {
                    case '\\':
                    case '{':
                    case '}':
                        builder.Append(next);
                        i++;
                        continue;
                    case 'P':
                        builder.Append('\n');
                        i++;
                        continue;
                }
            }

            builder.Append(ch);
        }

        return builder.ToString();
    }

    /// <summary>
    /// MText contents for <paramref name="plain"/>: <c>\</c> becomes <c>\\</c>, <c>{</c> and <c>}</c> become <c>\{</c> and <c>\}</c>, and each
    /// line break (<c>\r\n</c>, <c>\n</c> or a lone <c>\r</c>) becomes the paragraph code <c>\P</c>. One pass over the characters, so the
    /// backslash of a <c>\P</c> we just added is never escaped a second time.
    /// </summary>
    public static string ToMText(string plain)
    {
        var builder = new StringBuilder(plain.Length + 8);
        for (var i = 0; i < plain.Length; i++)
        {
            var ch = plain[i];
            switch (ch)
            {
                case '\\':
                    builder.Append("\\\\");
                    break;
                case '{':
                    builder.Append("\\{");
                    break;
                case '}':
                    builder.Append("\\}");
                    break;
                case '\r':
                    if (i + 1 < plain.Length && plain[i + 1] == '\n')
                    {
                        i++;
                    }

                    builder.Append("\\P");
                    break;
                case '\n':
                    builder.Append("\\P");
                    break;
                default:
                    builder.Append(ch);
                    break;
            }
        }

        return builder.ToString();
    }
}
