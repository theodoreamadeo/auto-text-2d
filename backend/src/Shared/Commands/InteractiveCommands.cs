namespace Shared.Commands;

/// <summary>
/// The AutoCAD commands that trim_interactive can hand to the USER to drive by clicking, and everything the plugin types for them
/// before the user takes over. Pure: the plugin only turns these into AutoCAD calls. Trim itself runs through its own original code
/// path and is listed here only as a valid name.
/// </summary>
public static class InteractiveCommands
{
    public const string Trim = "trim";
    public const string Extend = "extend";
    public const string Fillet = "fillet";
    public const string FilletPolyline = "fillet_polyline";
    public const string Chamfer = "chamfer";
    public const string ChamferPolyline = "chamfer_polyline";
    public const string Break = "break";

    /// <summary>The values of trim_interactive's 'command' argument.</summary>
    public static readonly IReadOnlyList<string> Names = [Trim, Extend, Fillet, FilletPolyline, Chamfer, ChamferPolyline, Break];

    public static bool IsKnown(string command) => Names.Contains(command);

    /// <summary>The AutoCAD command name, upper case, for messages and for checking whether it is still running.</summary>
    public static string AutoCadName(string command) => command switch
    {
        Trim => "TRIM",
        Extend => "EXTEND",
        Fillet or FilletPolyline => "FILLET",
        Chamfer or ChamferPolyline => "CHAMFER",
        Break => "BREAK",
        _ => throw new ArgumentException($"'{command}' is not an interactive command."),
    };

    /// <summary>The short instruction shown on AutoCAD's command line when Claude gives none.</summary>
    public static string DefaultPrompt(string command) => command switch
    {
        Trim => "Click each part to remove.",
        Extend => "Click each object to extend, near the end that should grow.",
        Fillet => "Click the first object, then the second, on the parts to keep.",
        Chamfer => "Click the first object, then the second, on the parts to keep.",
        FilletPolyline or ChamferPolyline => "Click the polyline.",
        Break => "Click the object where the gap starts, then click where it ends.",
        _ => throw new ArgumentException($"'{command}' is not an interactive command."),
    };

    /// <summary>
    /// What the plugin types before handing over: the command, its option if any, and the named edges (extend only). The LAST step
    /// is always a pause: the user's first click. Built only from the closed command vocabulary, and from nothing Claude wrote.
    /// Trim is not built here (it keeps its own original code path).
    /// </summary>
    /// <param name="command">One of <see cref="Names"/>, except trim.</param>
    /// <param name="edgeHandles">Extend only: the boundary edges to name first; null = every visible curve (quick mode).</param>
    public static IReadOnlyList<CommandStep> StartSteps(string command, IReadOnlyList<long>? edgeHandles)
    {
        List<CommandStep> steps;

        switch (command)
        {
            case Extend:
                steps = [new TokenStep("_.EXTEND")];
                if (edgeHandles is not null)
                {
                    steps.AddRange(edgeHandles.Select(h => (CommandStep)new ObjectStep(h)));
                    steps.Add(new EnterStep());   // that is all the boundary edges
                }

                break;

            case Fillet:
                steps = [new TokenStep("_.FILLET")];
                break;

            case FilletPolyline:
                steps = [new TokenStep("_.FILLET"), new TokenStep("_Polyline")];
                break;

            case Chamfer:
                steps = [new TokenStep("_.CHAMFER")];
                break;

            case ChamferPolyline:
                steps = [new TokenStep("_.CHAMFER"), new TokenStep("_Polyline")];
                break;

            case Break:
                // The user's first click picks the object AND is the first break point; the second click is the second break point.
                steps = [new TokenStep("_.BREAK")];
                break;

            default:
                throw new ArgumentException($"'{command}' has no start steps here (trim keeps its own code path, and unknown commands are refused).");
        }

        if (edgeHandles is not null && command != Extend)
        {
            throw new ArgumentException($"Only extend takes boundary edges, not '{command}'.");
        }

        steps.Add(new PauseStep());
        CommandVocabulary.Validate(steps);
        return steps;
    }

    /// <summary>
    /// The system variables the command depends on, set (and confirmed, and restored) for the user because they cannot type them.
    /// AutoCAD must keep every one or the command is not started: a fillet that silently used some other radius would be wrong.
    /// </summary>
    /// <param name="command">One of <see cref="Names"/>, except trim.</param>
    /// <param name="hasBoundaries">Extend: whether boundary edges are named (standard mode) or not (quick mode: every visible curve).</param>
    public static IReadOnlyList<(string Name, double Value)> Sysvars(
        string command, bool hasBoundaries, double? radius, double? distance1, double? distance2)
    {
        switch (command)
        {
            case Extend:
                // Quick mode (1) when there are no named edges, standard mode (0) when there are; EDGEMODE 0 = only real boundary
                // objects count, never their imaginary continuation (the same pin as extend_entity).
                return [("TRIMEXTENDMODE", hasBoundaries ? 0 : 1), ("EDGEMODE", 0)];

            case Fillet or FilletPolyline:
                return [("FILLETRAD", radius ?? throw new ArgumentException("A fillet needs a radius.")), ("TRIMMODE", 1)];

            case Chamfer or ChamferPolyline:
                var first = distance1 ?? throw new ArgumentException("A chamfer needs distance1.");

                // CHAMMODE 0 = chamfer by two distances (the other method uses a length and an angle, which is never used here).
                return [("CHAMMODE", 0), ("CHAMFERA", first), ("CHAMFERB", distance2 ?? first), ("TRIMMODE", 1)];

            case Break:
                return [];

            default:
                throw new ArgumentException($"'{command}' has no settings here (trim keeps its own code path, and unknown commands are refused).");
        }
    }
}
