namespace Shared.Geometry;

/// <summary>What set_layer was asked to change (validated by <see cref="LayerRules.CheckSettings"/>).</summary>
public sealed record LayerSettings(
    int? Color, bool? On, bool? Frozen, bool? Locked, bool? Current, string? NewName, bool Create);

/// <summary>Pure rules for the layer tools: which names are allowed, which combinations make no sense, and which layers are protected.</summary>
public static class LayerRules
{
    /// <summary>The most layers one set_layer call may change.</summary>
    public const int MaxNames = 50;

    /// <summary>AutoCAD's longest layer name.</summary>
    public const int MaxNameLength = 255;

    public const int MinColor = 1;
    public const int MaxColor = 255;

    /// <summary>Characters AutoCAD does not allow in a layer name.</summary>
    public const string InvalidNameCharacters = "<>/\\\":;?*|,=`";

    /// <summary>The layer every drawing has, which cannot be renamed or deleted.</summary>
    public const string Zero = "0";

    /// <summary>The layer AutoCAD makes for dimension definition points; it cannot be deleted.</summary>
    public const string Defpoints = "Defpoints";

    public static bool IsZero(string name) => string.Equals(name, Zero, StringComparison.OrdinalIgnoreCase);

    public static bool IsDefpoints(string name) => string.Equals(name, Defpoints, StringComparison.OrdinalIgnoreCase);

    /// <summary>True for the name of a layer that belongs to an attached drawing (an xref): "drawing|layer". Those cannot be changed here.</summary>
    public static bool IsXrefLayer(string name) => name.Contains('|', StringComparison.Ordinal);

    /// <summary>
    /// A layer name that is to be CREATED or used as a new name: trimmed, 1 to 255 characters, none of the characters AutoCAD forbids.
    /// </summary>
    public static string NormalizeNewName(string? name, string what)
    {
        var trimmed = RequireText(name, what);
        if (trimmed.Length > MaxNameLength)
        {
            throw new ArgumentException($"{what} is {trimmed.Length} characters long; a layer name has at most {MaxNameLength}.");
        }

        var bad = trimmed.FirstOrDefault(c => InvalidNameCharacters.Contains(c) || char.IsControl(c));
        if (bad != default)
        {
            throw new ArgumentException(
                $"{what} '{trimmed}' is not a valid layer name: it contains '{(char.IsControl(bad) ? "a control character" : bad.ToString())}'. " +
                "Layer names cannot contain < > / \\ \" : ; ? * | , = or `.");
        }

        return trimmed;
    }

    /// <summary>
    /// The name of a layer that is to be FOUND (it may be refused later if it does not exist). Same trimming; names from an attached drawing
    /// are refused here with the reason, since nothing about them can be changed.
    /// </summary>
    public static string NormalizeExistingName(string? name, string what)
    {
        var trimmed = RequireText(name, what);
        if (IsXrefLayer(trimmed))
        {
            throw new ArgumentException($"{what} '{trimmed}' is a layer of an attached drawing (an xref), which cannot be changed from here.");
        }

        return trimmed;
    }

    /// <summary>1 to <see cref="MaxNames"/> trimmed names with no repeats (the comparison ignores case).</summary>
    public static IReadOnlyList<string> NormalizeNames(string[]? names)
    {
        if (names is null || names.Length == 0)
        {
            throw new ArgumentException("'names' needs at least one layer name.");
        }

        if (names.Length > MaxNames)
        {
            throw new ArgumentException($"'names' has {names.Length} layers; at most {MaxNames} per call.");
        }

        var result = new List<string>(names.Length);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < names.Length; i++)
        {
            var name = NormalizeExistingName(names[i], $"layer name number {i + 1}");
            if (!seen.Add(name))
            {
                throw new ArgumentException($"layer '{name}' is listed twice.");
            }

            result.Add(name);
        }

        return result;
    }

    /// <summary>Refuses a set_layer request that asks for nothing, or for something contradictory. <paramref name="names"/> is already normalized.</summary>
    public static void CheckSettings(IReadOnlyList<string> names, LayerSettings s)
    {
        if (s.Color is { } color && (color < MinColor || color > MaxColor))
        {
            throw new ArgumentException($"'color' must be an AutoCAD color index from {MinColor} to {MaxColor} (got {color}).");
        }

        if (s.Current is false)
        {
            throw new ArgumentException("'current' can only be true. To stop using a layer as the current one, make another layer current.");
        }

        if (s.Current is true && names.Count != 1)
        {
            throw new ArgumentException($"only one layer can be current, but {names.Count} names were given.");
        }

        if (s.Frozen is true && s.Current is true)
        {
            throw new ArgumentException("a frozen layer cannot be the current layer: use frozen false with current true, or drop one of them.");
        }

        if (s.NewName is not null)
        {
            if (names.Count != 1)
            {
                throw new ArgumentException($"'newName' renames one layer, but {names.Count} names were given.");
            }

            if (s.Create)
            {
                throw new ArgumentException("'create' and 'newName' do not go together: create the layer with its final name instead.");
            }

            if (IsZero(names[0]))
            {
                throw new ArgumentException($"layer '{Zero}' cannot be renamed.");
            }

            if (string.Equals(names[0], s.NewName, StringComparison.Ordinal))
            {
                throw new ArgumentException($"'newName' is the same as the layer's name ('{names[0]}').");
            }
        }

        var asksForSomething = s.Color is not null || s.On is not null || s.Frozen is not null || s.Locked is not null
            || s.Current is not null || s.NewName is not null || s.Create;
        if (!asksForSomething)
        {
            throw new ArgumentException(
                "nothing to change: give at least one of color, on, frozen, locked, current, newName, or create (to make a missing layer).");
        }
    }

    /// <summary>Why a layer cannot be deleted by name alone, or null when it may be tried.</summary>
    public static string? DeleteRefusal(string name)
    {
        if (IsZero(name))
        {
            return $"layer '{Zero}' is built into every drawing and cannot be deleted.";
        }

        if (IsDefpoints(name))
        {
            return $"layer '{Defpoints}' is made by AutoCAD for dimension definition points and cannot be deleted.";
        }

        return null;
    }

    /// <summary>Up to <paramref name="max"/> existing names that look like <paramref name="name"/> (a typo, another case, a part of it), closest first.</summary>
    public static IReadOnlyList<string> Similar(string name, IEnumerable<string> existing, int max = 3)
    {
        var allowed = Math.Max(2, name.Length / 3);
        return [.. existing
            .Select(candidate => (Name: candidate, Score: Score(name, candidate, allowed)))
            .Where(x => x.Score is not null)
            .OrderBy(x => x.Score)
            .ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
            .Take(max)
            .Select(x => x.Name)];
    }

    /// <summary>0 for the same name in another case, a small number for a near miss or a name that contains the other; null when unrelated.</summary>
    private static int? Score(string wanted, string candidate, int allowedDistance)
    {
        if (string.Equals(wanted, candidate, StringComparison.OrdinalIgnoreCase))
        {
            return 0;
        }

        if (candidate.Contains(wanted, StringComparison.OrdinalIgnoreCase) || wanted.Contains(candidate, StringComparison.OrdinalIgnoreCase))
        {
            return 1;
        }

        var distance = EditDistance(wanted.ToUpperInvariant(), candidate.ToUpperInvariant());
        return distance <= allowedDistance ? distance + 1 : null;
    }

    private static int EditDistance(string a, string b)
    {
        var previous = new int[b.Length + 1];
        var current = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++)
        {
            previous[j] = j;
        }

        for (var i = 1; i <= a.Length; i++)
        {
            current[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                current[j] = Math.Min(Math.Min(current[j - 1] + 1, previous[j] + 1), previous[j - 1] + cost);
            }

            (previous, current) = (current, previous);
        }

        return previous[b.Length];
    }

    private static string RequireText(string? name, string what)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException($"{what} is blank.");
        }

        return name.Trim();
    }
}
