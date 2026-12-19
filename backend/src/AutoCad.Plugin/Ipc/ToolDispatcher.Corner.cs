using System.Text.Json;
using Shared.Tools;

namespace AutoCad.Plugin.Ipc;

/// <summary>Validation of the corner tools: fillet_entities, fillet_polyline, chamfer_entities, chamfer_polyline.</summary>
public static partial class ToolDispatcher
{
    /// <summary>How long a scripted corner edit may take to start and finish; the command itself is over in well under a second.</summary>
    public const int ScriptedCornerTimeoutSeconds = 30;

    private static TimeSpan CornerTimeout => TimeSpan.FromSeconds(ScriptedCornerTimeoutSeconds);

    public static FilletEntitiesPlan PrepareFillet(JsonElement args)
    {
        const string tool = "fillet_entities";
        var parsed = ParseArgs<FilletEntitiesArgs>(args, tool);

        var radius = RequireNonNegative(tool, "radius", parsed.Radius, "0 makes a sharp corner");
        var (first, second, firstPoint, secondPoint) = ParsePair(tool, parsed.First, parsed.Second, parsed.FirstPoint, parsed.SecondPoint);
        var trim = parsed.Trim ?? true;

        RequireTrimMakesSense(tool, trim, radius > 0, sameEntity: SameHandle(first, second), "radius");

        return new FilletEntitiesPlan(first, second, radius, firstPoint, secondPoint, trim, CornerTimeout);
    }

    public static FilletPolylinePlan PrepareFilletPolyline(JsonElement args)
    {
        const string tool = "fillet_polyline";
        var parsed = ParseArgs<FilletPolylineArgs>(args, tool);

        var handle = RequireOneHandle(tool, parsed.Handle);
        var radius = RequireNonNegative(tool, "radius", parsed.Radius, "give a radius greater than 0");
        if (radius <= 0)
        {
            throw new InvalidOperationException(
                $"{tool}: 'radius' must be greater than 0 (rounding every corner of a polyline with radius 0 would change nothing).");
        }

        return new FilletPolylinePlan(handle, radius, CornerTimeout);
    }

    public static ChamferEntitiesPlan PrepareChamfer(JsonElement args)
    {
        const string tool = "chamfer_entities";
        var parsed = ParseArgs<ChamferEntitiesArgs>(args, tool);

        var distance1 = RequireNonNegative(tool, "distance1", parsed.Distance1, "0 makes a sharp corner");
        var distance2 = parsed.Distance2 is null ? distance1 : RequireNonNegative(tool, "distance2", parsed.Distance2, "omit it to use distance1");
        var (first, second, firstPoint, secondPoint) = ParsePair(tool, parsed.First, parsed.Second, parsed.FirstPoint, parsed.SecondPoint);
        var trim = parsed.Trim ?? true;

        RequireTrimMakesSense(tool, trim, distance1 > 0 || distance2 > 0, sameEntity: SameHandle(first, second), "distances");

        return new ChamferEntitiesPlan(first, second, distance1, distance2, firstPoint, secondPoint, trim, CornerTimeout);
    }

    public static ChamferPolylinePlan PrepareChamferPolyline(JsonElement args)
    {
        const string tool = "chamfer_polyline";
        var parsed = ParseArgs<ChamferPolylineArgs>(args, tool);

        var handle = RequireOneHandle(tool, parsed.Handle);
        var distance1 = RequireNonNegative(tool, "distance1", parsed.Distance1, "give a distance greater than 0");
        var distance2 = parsed.Distance2 is null ? distance1 : RequireNonNegative(tool, "distance2", parsed.Distance2, "omit it to use distance1");
        if (distance1 <= 0 || distance2 <= 0)
        {
            throw new InvalidOperationException(
                $"{tool}: 'distance1' and 'distance2' must both be greater than 0 (got {distance1} and {distance2}).");
        }

        return new ChamferPolylinePlan(handle, distance1, distance2, CornerTimeout);
    }

    // ------------------------------------------------------------------ shared validation for the corner tools

    private static string RequireOneHandle(string tool, string? handle)
    {
        if (string.IsNullOrWhiteSpace(handle))
        {
            throw new InvalidOperationException($"{tool}: 'handle' is required.");
        }

        return handle.Trim();
    }

    /// <summary>A required finite number of at least 0; <paramref name="hint"/> says what to do when it is missing.</summary>
    private static double RequireNonNegative(string tool, string name, double? value, string hint)
    {
        if (value is not { } number)
        {
            throw new InvalidOperationException($"{tool}: '{name}' is required ({hint}).");
        }

        if (!double.IsFinite(number) || number < 0)
        {
            throw new InvalidOperationException($"{tool}: '{name}' must be a number of 0 or more (got {number}).");
        }

        return number;
    }

    /// <summary>
    /// The two entities of a corner and the points that say which part of each to keep. Both points are optional for two different
    /// entities (the plugin then uses the middle of each), but the SAME entity twice (two segments of one polyline) needs both, since
    /// the points are the only way to say which two segments.
    /// </summary>
    private static (string First, string Second, (double X, double Y)? FirstPoint, (double X, double Y)? SecondPoint) ParsePair(
        string tool, string? first, string? second, double[]? firstPoint, double[]? secondPoint)
    {
        var firstHandle = RequireNamedHandle(tool, "first", first);
        var secondHandle = RequireNamedHandle(tool, "second", second);

        (double X, double Y)? p1 = firstPoint is null ? null : RequireFinitePoint2d(firstPoint, tool, "firstPoint");
        (double X, double Y)? p2 = secondPoint is null ? null : RequireFinitePoint2d(secondPoint, tool, "secondPoint");

        if (SameHandle(firstHandle, secondHandle) && (p1 is null || p2 is null))
        {
            throw new InvalidOperationException(
                $"{tool}: 'first' and 'second' are the same entity, which means two segments of one polyline, so both 'firstPoint' and " +
                "'secondPoint' are required: a point on each of the two segments that meet at the corner.");
        }

        return (firstHandle, secondHandle, p1, p2);
    }

    private static string RequireNamedHandle(string tool, string name, string? handle)
    {
        if (string.IsNullOrWhiteSpace(handle))
        {
            throw new InvalidOperationException($"{tool}: '{name}' is required (an entity handle).");
        }

        return handle.Trim();
    }

    /// <summary>True when both texts are the same handle ("2DE" and "0x2de" are). Unparseable text is never "the same"; the resolver reports it later.</summary>
    private static bool SameHandle(string a, string b) =>
        HandleText.TryParse(a, out var x) && HandleText.TryParse(b, out var y) && x == y;

    /// <summary>trim = false adds only the new arc or line and leaves the entities alone, which needs a real corner and two different entities.</summary>
    private static void RequireTrimMakesSense(string tool, bool trim, bool cornerIsNotSharp, bool sameEntity, string what)
    {
        if (trim)
        {
            return;
        }

        if (!cornerIsNotSharp)
        {
            throw new InvalidOperationException($"{tool}: 'trim' is false and the {what} are 0, so nothing would be created or changed.");
        }

        if (sameEntity)
        {
            throw new InvalidOperationException($"{tool}: 'trim' false needs two different entities; two segments of one polyline are always joined by the corner.");
        }
    }
}
