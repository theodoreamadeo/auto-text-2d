using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Shared.Commands;
using Shared.Tools;

namespace AutoCad.Plugin.Ipc;

/// <summary>
/// trim_interactive for every command except trim (which keeps its own, verified code path): extend, fillet, chamfer and break,
/// started by the plugin and then DRIVEN BY THE USER with clicks. The plugin types only the command, its option and (for extend) the
/// named edges, then hands over with a pause and keeps handing back while the command is still running. A fillet radius or chamfer
/// distance is set through its system variable, confirmed, and restored afterwards, because the user cannot type it.
/// Like native trim this is NOT all-or-nothing: the user is in charge, so whatever they did before an Esc or a timeout stays, and the
/// result lists exactly what changed (see <see cref="ChangeTracker"/>).
/// </summary>
internal static class NativeHandoff
{
    /// <summary>The most extra "wait for the user" rounds in one session: a guard against a loop that never ends.</summary>
    private const int MaxPauses = 500;

    public static async Task<TrimInteractiveResult> RunAsync(Document doc, TrimPlan plan)
    {
        var db = doc.Database;
        var editor = doc.Editor;
        var name = InteractiveCommands.AutoCadName(plan.Command);

        // Resolve and build everything BEFORE touching anything: a bad handle is then a plain error, with the command never started.
        var edgeIds = plan.BoundaryHandles is null ? null : AutoCadInteractiveHost.ResolveBoundaryIds(db, plan.BoundaryHandles);

        IReadOnlyList<CommandStep> steps;
        IReadOnlyList<(string Name, double Value)> settings;
        try
        {
            steps = InteractiveCommands.StartSteps(plan.Command, edgeIds?.Select(id => id.Handle.Value).ToList());
            settings = InteractiveCommands.Sysvars(plan.Command, edgeIds is not null, plan.Radius, plan.Distance1, plan.Distance2);
        }
        catch (ArgumentException ex)
        {
            throw new InvalidOperationException($"trim_interactive: {ex.Message}");
        }

        var idsByHandle = edgeIds?.ToDictionary(id => id.Handle.Value) ?? [];
        var arguments = steps.Select(step => Argument(step, idsByHandle)).ToArray();

        // The user's own settings are put back when this method ends, on every exit path.
        using var sysvars = new SysvarScope();
        using var tracker = new ChangeTracker(db);

        var status = "done";
        string? message = null;
        try
        {
            // A setting AutoCAD will not keep means the command is not started at all: a fillet that used some other radius,
            // or an extend in the wrong mode, would be wrong in a way the user cannot see.
            try
            {
                foreach (var (variable, value) in settings)
                {
                    sysvars.Set(variable, value);
                }
            }
            catch (InvalidOperationException ex)
            {
                return TrimInteractiveResult.Empty("failed", $"{ex.Message} {name} was not started and nothing was changed.");
            }

            editor.WriteMessage("\n" + plan.Prompt + "\n");

            // The command and its option, ending in the user's first pause.
            await editor.CommandAsync(arguments);

            // Keep handing the command back to the user for as long as it is still asking (the second object of a fillet, the
            // second point of a break, the next object of an extend).
            for (var pauses = 0; pauses < MaxPauses && CommandRunner.IsActive(doc, name); pauses++)
            {
                await editor.CommandAsync(Editor.PauseToken);
            }
        }
        catch (Autodesk.AutoCAD.Runtime.Exception ex) when (ex.ErrorStatus == Autodesk.AutoCAD.Runtime.ErrorStatus.UserBreak)
        {
            status = "cancelled";
            message = $"The user pressed Esc, which stopped {name}. Changes made before that stay.";
        }
        catch (Autodesk.AutoCAD.Runtime.Exception ex)
        {
            status = "failed";
            message = $"AutoCAD stopped {name} with an error ({ex.Message}). Changes made before that stay.{CommandRunner.LastMessage()}";
        }
        catch (Exception ex)
        {
            // Anything else (a cancelled awaiter, say) must not lose the change lists: edits may already have been made.
            status = "failed";
            message = $"The {name} session ended unexpectedly ({ex.GetType().Name}: {ex.Message}). Changes made before that stay.";
        }

        return AutoCadInteractiveHost.DescribeTrim(
            db, tracker, status, message, $"{name} ended without changing anything.{CommandRunner.LastMessage()}");
    }

    /// <summary>One step as the argument <c>Editor.CommandAsync</c> takes. Only the kinds an interactive start can contain.</summary>
    private static object Argument(CommandStep step, IReadOnlyDictionary<long, ObjectId> idsByHandle)
    {
        switch (step)
        {
            case TokenStep token:
                return token.Text;

            case ObjectStep obj:
                return idsByHandle[obj.Handle];

            case EnterStep:
                return "";

            case PauseStep:
                return Editor.PauseToken;

            default:
                throw new InvalidOperationException($"A {step.GetType().Name} cannot be part of an interactive hand-off.");
        }
    }
}
