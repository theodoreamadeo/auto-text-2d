using System.Globalization;

namespace Shared.Tools;

/// <summary>Entity handles travel as hexadecimal text (e.g. "2DE"). This is the one parser/formatter for them.</summary>
public static class HandleText
{
    /// <summary>Accepts "2DE", "2de", "0x2DE" (surrounding whitespace ignored). Rejects empty, non-hex, signed, zero and overlong input.</summary>
    public static bool TryParse(string? text, out long value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var s = text.Trim();
        if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            s = s[2..];
        }

        if (s.Length == 0 || s.Length > 16)
        {
            return false;
        }

        return long.TryParse(s, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value) && value > 0;
    }

    /// <summary>Formats like AutoCAD's own Handle.ToString(): uppercase hex, no prefix.</summary>
    public static string Format(long value) => value.ToString("X", CultureInfo.InvariantCulture);
}
