using System.Text.RegularExpressions;

namespace Shared.Geometry;

/// <summary>Pure rules for create_hatch: pattern names, how dense a pattern may get, and what area a correct fill must have.</summary>
public static partial class HatchMath
{
    public const string Solid = "SOLID";

    /// <summary>A guard against a runaway request; a drawing rarely has more than a handful of loops in one fill.</summary>
    public const int MaxBoundaries = 20;

    /// <summary>A pattern that would draw more lines than this is refused. AutoCAD itself warns about "too dense" long before.</summary>
    public const int MaxPatternLines = 100_000;

    /// <summary>
    /// Distance between the lines of the ANSI line patterns at scale 1, which depends on the drawing's MEASUREMENT setting: AutoCAD reads
    /// the metric pattern file (acadiso.pat) or the imperial one (acad.pat). The same scale is about 25 times denser in an imperial drawing.
    /// </summary>
    public const double MetricBaseSpacing = 3.175;

    /// <inheritdoc cref="MetricBaseSpacing"/>
    public const double ImperialBaseSpacing = 0.125;

    /// <summary>A pattern is refused when the estimate of its line count over the shapes' diagonal is above this.</summary>
    public const double MaxEstimatedLines = 16_000;

    /// <summary>When no scale is given, the lines are about this fraction of the shapes' smaller side apart.</summary>
    public const double AutoSpacingFraction = 0.03;

    /// <summary>The standard AutoCAD patterns worth suggesting (the full list is whatever the user's pattern file has).</summary>
    public static readonly IReadOnlyList<string> CommonPatterns =
    [
        Solid, "ANSI31", "ANSI32", "ANSI37", "ANSI38", "LINE", "NET", "DOTS", "EARTH", "GRASS", "BRICK", "HONEY", "CROSS", "STEEL", "ZIGZAG", "GRAVEL",
    ];

    [GeneratedRegex(@"^[A-Za-z0-9_$\-]{1,31}$")]
    private static partial Regex PatternNameShape();

    /// <summary>
    /// The pattern name to use: <see cref="Solid"/> when none is given, otherwise the name in capitals (AutoCAD's pattern names are upper case).
    /// Only the shape of the name is checked here; whether the pattern exists is up to the user's pattern file.
    /// </summary>
    /// <exception cref="ArgumentException">The name has characters a pattern name cannot have.</exception>
    public static string NormalizePattern(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return Solid;
        }

        var trimmed = name.Trim();
        if (!PatternNameShape().IsMatch(trimmed))
        {
            throw new ArgumentException(
                $"'pattern' \"{trimmed}\" is not a pattern name (letters, digits, _ - $, at most 31). Common ones: {string.Join(", ", CommonPatterns)}.");
        }

        return trimmed.ToUpperInvariant();
    }

    /// <summary>
    /// The pattern scale to use when none is given: it puts the lines of an ANSI-style pattern about <see cref="AutoSpacingFraction"/> of the
    /// shapes' smaller side apart, rounded to two significant figures. 1 when the size is unknown.
    /// </summary>
    public static double AutoScale(double smallerSide, double baseSpacing)
    {
        if (!double.IsFinite(smallerSide) || !(smallerSide > 0) || !(baseSpacing > 0))
        {
            return 1;
        }

        var raw = AutoSpacingFraction * smallerSide / baseSpacing;
        var magnitude = Math.Pow(10, Math.Floor(Math.Log10(raw)) - 1);
        return Math.Round(raw / magnitude) * magnitude;
    }

    /// <summary>Refuses a pattern scale that would draw an absurd number of lines over shapes of this size.</summary>
    /// <exception cref="ArgumentException">With the smallest scale that would be attempted.</exception>
    public static void CheckDensity(double diagonal, double scale, double baseSpacing)
    {
        if (!(scale > 0) || !double.IsFinite(scale))
        {
            throw new ArgumentException("'scale' must be a number greater than 0.");
        }

        if (!double.IsFinite(diagonal) || !(baseSpacing > 0))
        {
            return;
        }

        var estimate = diagonal / (scale * baseSpacing);
        if (estimate > MaxEstimatedLines)
        {
            var smallest = diagonal / (MaxEstimatedLines * baseSpacing);
            throw new ArgumentException(
                $"scale {scale} is far too small for shapes this big (their diagonal is {Math.Round(diagonal, 4)}, and at this drawing's pattern spacing of " +
                $"{baseSpacing} the pattern would be about {Math.Round(estimate)} tiny lines). Use a scale of at least {Math.Round(smallest, 4)}, usually much larger, or SOLID.");
        }
    }

    /// <summary>
    /// The area a correct fill must have, when the shapes are the simple case "the first is the outer boundary and every other lies inside its box,
    /// as a hole": the outer area minus the holes. Null when the shapes are not that case (then nothing can be checked this way).
    /// </summary>
    public static double? ExpectedNetArea(IReadOnlyList<(double Area, Box Box)> shapes)
    {
        if (shapes.Count == 0 || !(shapes[0].Area > 0))
        {
            return null;
        }

        var net = shapes[0].Area;
        for (var i = 1; i < shapes.Count; i++)
        {
            if (!(shapes[i].Area > 0) || !shapes[0].Box.Contains(shapes[i].Box))
            {
                return null;
            }

            net -= shapes[i].Area;
        }

        return net > 0 ? net : null;
    }

    /// <summary>True when <paramref name="actual"/> is within <paramref name="relative"/> of <paramref name="expected"/>.</summary>
    public static bool AreaMatches(double actual, double expected, double relative = 0.01) =>
        double.IsFinite(actual) && Math.Abs(actual - expected) <= relative * Math.Max(Math.Abs(expected), 1e-9);
}
