namespace Shared.Commands;

/// <summary>
/// One step of an AutoCAD command that the plugin drives itself. A command is a LIST of these, never free text: Claude passes
/// typed arguments (handles, points), and only the builders below turn them into steps, from a closed vocabulary.
/// </summary>
public abstract record CommandStep;

/// <summary>A fixed word: a command name or an option keyword from <see cref="CommandVocabulary"/>.</summary>
public sealed record TokenStep(string Text) : CommandStep;

/// <summary>An existing object, by handle; the plugin turns it into the object's id (an object selection).</summary>
public sealed record ObjectStep(long Handle) : CommandStep;

/// <summary>
/// A point in WORLD coordinates. Commands read points in the current UCS, so the plugin converts it. With
/// <paramref name="SnapOverride"/> the plugin also types "_non" first, so a running object snap cannot move a point the
/// command reads as a COORDINATE. Picks that select an object (TRIM's "object to trim") do not use snaps and need none.
/// </summary>
public sealed record PointStep(double X, double Y, bool SnapOverride) : CommandStep;

/// <summary>Hand control to the user until they answer the prompt (a click, or Enter).</summary>
public sealed record PauseStep : CommandStep;

/// <summary>Press Enter (an empty answer), e.g. to end an object selection or finish the command.</summary>
public sealed record EnterStep : CommandStep;

/// <summary>The closed set of words a command script may contain.</summary>
public static class CommandVocabulary
{
    /// <summary>Commands a script may start with.</summary>
    public static readonly IReadOnlySet<string> Commands = new HashSet<string>(StringComparer.Ordinal)
    {
        "_.TRIM",
        "_.UNDO",
        "_.U",
    };

    /// <summary>Every word a script may contain: the commands above plus option keywords.</summary>
    public static readonly IReadOnlySet<string> Tokens = new HashSet<string>(StringComparer.Ordinal)
    {
        "_.TRIM",
        "_.UNDO",
        "_.U",
        "_Begin",
        "_End",
        "_non",
    };

    /// <summary>Throws <see cref="ArgumentException"/> unless the script starts with an allowed command and contains only allowed words and finite points.</summary>
    public static void Validate(IReadOnlyList<CommandStep> steps)
    {
        if (steps.Count == 0)
        {
            throw new ArgumentException("A command script cannot be empty.");
        }

        if (steps[0] is not TokenStep { Text: var first } || !Commands.Contains(first))
        {
            throw new ArgumentException("A command script must start with an allowed command name.");
        }

        foreach (var step in steps)
        {
            switch (step)
            {
                case TokenStep token when !Tokens.Contains(token.Text):
                    throw new ArgumentException($"'{token.Text}' is not an allowed command word.");

                case PointStep point when !double.IsFinite(point.X) || !double.IsFinite(point.Y):
                    throw new ArgumentException("A point in a command script must be finite.");
            }
        }
    }
}

/// <summary>The scripts the plugin knows how to run. Each is built only from handles and numbers.</summary>
public static class CommandScripts
{
    public static readonly IReadOnlyList<CommandStep> UndoBegin = [new TokenStep("_.UNDO"), new TokenStep("_Begin")];
    public static readonly IReadOnlyList<CommandStep> UndoEnd = [new TokenStep("_.UNDO"), new TokenStep("_End")];
    public static readonly IReadOnlyList<CommandStep> UndoOne = [new TokenStep("_.U")];

    /// <summary>
    /// TRIM in standard mode (TRIMEXTENDMODE 0): name the cutting edges, end that selection, pick the part to remove, finish.
    /// The cutting edges are ALWAYS named, never "all objects": quick mode deletes an object that crosses nothing.
    /// </summary>
    public static IReadOnlyList<CommandStep> ScriptedTrim(IReadOnlyList<long> edgeHandles, double pickX, double pickY)
    {
        if (edgeHandles.Count == 0)
        {
            throw new ArgumentException("A scripted trim needs at least one cutting edge.");
        }

        var steps = new List<CommandStep> { new TokenStep("_.TRIM") };
        steps.AddRange(edgeHandles.Select(h => (CommandStep)new ObjectStep(h)));
        steps.Add(new EnterStep());                                   // that is all the cutting edges
        steps.Add(new PointStep(pickX, pickY, SnapOverride: false));  // the part to remove (an object pick: snaps do not apply)
        steps.Add(new EnterStep());                                   // no more parts: end TRIM

        CommandVocabulary.Validate(steps);
        return steps;
    }
}
