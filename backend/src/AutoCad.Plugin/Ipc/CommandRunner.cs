using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.ApplicationServices.Core;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Shared.Commands;
using Shared.Geometry;

namespace AutoCad.Plugin.Ipc;

/// <summary>One scripted AutoCAD command, fully described by data.</summary>
/// <param name="Steps">The command and its answers, built only by <see cref="CommandScripts"/> from handles and numbers.</param>
/// <param name="Sysvars">System variables the command depends on: set, confirmed, restored. If AutoCAD will not keep one, the command is not started.</param>
/// <param name="OptionalSysvars">System variables that only make the command smoother (e.g. no selection-cycling chooser): set if possible, restored, never a reason to refuse.</param>
/// <param name="FrameOn">World box to frame in the view before running (for commands that select by a point); null = leave the view alone.</param>
/// <param name="Succeeded">The rule over what changed that must hold for the run to count as a success (see <see cref="ChangeRules"/>).</param>
/// <param name="NotChangedReason">What to tell Claude when <paramref name="Succeeded"/> does not hold.</param>
/// <param name="Verify">
/// An optional last check of the result itself (for example that an extended end really landed on a boundary, or that a break left
/// pieces ending exactly at the break points), run once the rule holds. It is given the drawing and what the command changed.
/// Returns why the result is wrong, or null if it is fine. A wrong result is undone like any other failure.
/// </param>
public sealed record ScriptedRun(
    IReadOnlyList<CommandStep> Steps,
    IReadOnlyList<(string Name, double Value)> Sysvars,
    IReadOnlyList<(string Name, double Value)> OptionalSysvars,
    Box? FrameOn,
    Func<ChangeSet, bool> Succeeded,
    string NotChangedReason,
    Func<Database, ChangeSet, string?>? Verify = null)
{
    /// <summary>The reason given when the target was not touched, used by trim-style runs.</summary>
    public const string TargetNotChanged =
        "the entity was not changed (AutoCAD may have picked a different object, or found nothing to cut)";

    /// <summary>A trim-style run: it succeeded if <paramref name="mustChange"/> (a handle) was erased or modified.</summary>
    public ScriptedRun(
        IReadOnlyList<CommandStep> steps,
        IReadOnlyList<(string Name, double Value)> sysvars,
        IReadOnlyList<(string Name, double Value)> optionalSysvars,
        Box? frameOn,
        long mustChange)
        : this(steps, sysvars, optionalSysvars, frameOn, ChangeRules.TargetChanged(mustChange), TargetNotChanged)
    {
    }
}

/// <summary>
/// Runs an AutoCAD command that the PLUGIN drives (no user input), all-or-nothing. The whole command sits in one UNDO group; when
/// it finishes, three things must hold: the group closed properly, the command has ended, and the entity it was meant to change did
/// change. If any fails, the group is undone and nothing is left behind. That also catches a wrong object picked next to a crossing,
/// prompts that did not match the script, and a target that crossed nothing. Must be called from command context (see
/// AutoCadInteractiveHost).
///
/// Inside command context this only ever awaits AutoCAD's own <c>CommandAsync</c>: waiting on anything else (a delay, a timer) could
/// resume outside command context, where the next command would fail. The executor's outer timeout is the backstop for a command that
/// never returns.
/// </summary>
public static class CommandRunner
{
    /// <summary>How many times a command that is still waiting after the whole script is answered with Enter before giving up on it.</summary>
    private const int MaxEnterAttempts = 3;

    /// <summary>How many times closing the UNDO group is tried before it is reported as left open.</summary>
    private const int MaxUndoEndAttempts = 3;

    public static async Task<TrackedChanges> RunScriptedAsync(Document doc, ScriptedRun run)
    {
        CommandVocabulary.Validate(run.Steps);

        var db = doc.Database;
        var editor = doc.Editor;
        var commandName = ((TokenStep)run.Steps[0]).Text.TrimStart('_', '.');
        var ids = ResolveObjects(db, run.Steps);

        // Refuse BEFORE anything starts if AutoCAD will not take a setting the command depends on.
        using var sysvars = new SysvarScope();
        foreach (var (name, value) in run.Sysvars)
        {
            sysvars.Set(name, value);
        }

        foreach (var (name, value) in run.OptionalSysvars)
        {
            sysvars.TrySet(name, value);
        }

        using var tracker = new ChangeTracker(db);
        var framing = run.FrameOn is { } box ? ViewFraming.Frame(editor, box) : null;

        try
        {
            string? failure = null;
            var groupOpen = false;
            try
            {
                await editor.CommandAsync(ToArguments(CommandScripts.UndoBegin, ids, editor));
                groupOpen = true;

                failure = await RunAndSettleAsync(doc, editor, commandName, ToArguments(run.Steps, ids, editor));
            }
            catch (Exception ex)
            {
                failure = $"AutoCAD reported an error ({ex.Message}).{LastMessage()}";

                // AutoCAD can raise an error while the command is still open at a prompt. Left open, that command would take the
                // UNDO End below as an answer to its own prompt, and the undo group would stay open. End it first.
                await EndLeftOverCommandAsync(doc, editor, commandName);
            }

            // Close the UNDO group. This must NOT be ignored: with the group still open, "success" would be a lie and any later undo
            // would behave unpredictably. A first failure can be a leftover cancel from the command above, so it is tried a few times.
            var groupStillOpen = false;
            if (groupOpen)
            {
                Exception? endError = null;
                for (var attempt = 0; attempt < MaxUndoEndAttempts; attempt++)
                {
                    try
                    {
                        await editor.CommandAsync(ToArguments(CommandScripts.UndoEnd, ids, editor));
                        endError = null;
                        break;
                    }
                    catch (Exception ex)
                    {
                        endError = ex;
                    }
                }

                if (endError is not null)
                {
                    groupStillOpen = true;
                    failure ??= $"AutoCAD could not close the undo group ({endError.Message}).";
                }
            }

            // Classify, then CLOSE the transaction before anything else touches the drawing: an open-close transaction keeps every
            // entity it read (the target included) open for read until it is disposed, and the rollback below has to rewrite
            // exactly those entities. The tracker also stops watching here, so the undo is not mistaken for part of the command.
            TrackedChanges changes;
            using (var tr = db.TransactionManager.StartOpenCloseTransaction())
            {
                changes = tracker.Complete(tr);
            }

            tracker.Dispose();

            if (failure is null && !run.Succeeded(changes.Set))
            {
                failure = run.NotChangedReason;
            }

            // The command changed what it should; is the RESULT right? (A check that itself fails counts as a wrong result.)
            if (failure is null && run.Verify is { } verify)
            {
                try
                {
                    failure = verify(db, changes.Set);
                }
                catch (Exception ex)
                {
                    failure = $"the result could not be checked ({ex.Message})";
                }
            }

            if (failure is null)
            {
                return changes;
            }

            failure = Sentence(failure);

            // A group that would not close: do not try to undo (it is unclear what "undo" would reverse) and do not claim a rollback.
            if (groupStillOpen)
            {
                throw new InvalidOperationException(
                    $"{commandName} failed: {failure} The drawing may be partly changed and AutoCAD's undo grouping may have been left open. " +
                    "Check the drawing before doing anything else.");
            }

            // Roll back. Undo ONLY if the command really changed something: with an empty group "undo" would reverse the user's
            // own previous action, which is far worse than leaving a failed no-op behind.
            if (!changes.Set.IsEmpty)
            {
                try
                {
                    await editor.CommandAsync(ToArguments(CommandScripts.UndoOne, ids, editor));
                }
                catch (Exception)
                {
                    throw new InvalidOperationException(
                        $"{commandName} could not be completed: {failure} The attempt to undo it also failed, so the drawing may be partly changed: check it.");
                }
            }

            throw new InvalidOperationException($"{commandName} could not be completed: {failure} Everything was rolled back, so nothing was changed.");
        }
        finally
        {
            // The user's view goes back LAST, after any rollback: if AutoCAD records a view change as an undo step, restoring it
            // earlier would make the rollback undo the view instead of the command.
            framing?.Dispose();
        }
    }

    /// <summary>
    /// Feeds the whole script to AutoCAD. A script answers every prompt, so the command must be OVER afterwards; one that is still
    /// waiting means its prompts did not match the script, and it is ended by answering Enter (through CommandAsync, so this stays in
    /// command context). Returns why it failed, or null if the command finished cleanly.
    /// </summary>
    private static async Task<string?> RunAndSettleAsync(Document doc, Editor editor, string commandName, object[] arguments)
    {
        await AwaitCommandAsync(editor.CommandAsync(arguments));

        if (!IsActive(doc, commandName))
        {
            return null;
        }

        for (var attempt = 0; attempt < MaxEnterAttempts && IsActive(doc, commandName); attempt++)
        {
            await AwaitCommandAsync(editor.CommandAsync(""));
        }

        return IsActive(doc, commandName)
            ? $"it was still waiting for input after the whole script and could not be ended.{LastMessage()}"
            : "it was still waiting for input after the whole script (its prompts did not match what was expected) and was ended.";
    }

    /// <summary>
    /// After an error, ends the command if it is still open by answering Enter (through CommandAsync, so this stays in command context).
    /// Bounded, and never throws: the caller is already reporting a failure.
    /// </summary>
    private static async Task EndLeftOverCommandAsync(Document doc, Editor editor, string commandName)
    {
        for (var attempt = 0; attempt < MaxEnterAttempts && IsActive(doc, commandName); attempt++)
        {
            try
            {
                await AwaitCommandAsync(editor.CommandAsync(""));
            }
            catch (Exception)
            {
                // Try again, up to the bound: whatever AutoCAD objects to, the command must not be left open.
            }
        }
    }

    /// <summary>
    /// The last message AutoCAD wrote on its command line (the LASTPROMPT variable), as a sentence for an error: it names the prompt a
    /// script went wrong at ("Specify first break point:", "Invalid point."). Empty if AutoCAD will not say.
    /// </summary>
    internal static string LastMessage()
    {
        try
        {
            var text = Convert.ToString(Application.GetSystemVariable("LASTPROMPT"))?.Trim();

            // A bare "Command:" only says AutoCAD is idle again, which tells the reader nothing.
            return string.IsNullOrEmpty(text) || text.Equals("Command:", StringComparison.OrdinalIgnoreCase)
                ? ""
                : $" AutoCAD's last command-line message was: \"{(text.Length > 200 ? text[..200] : text)}\".";
        }
        catch (Exception)
        {
            return "";
        }
    }

    private static async Task AwaitCommandAsync(Editor.CommandResult result) => await result;

    /// <summary>The reason as a full sentence, so it reads properly in front of "Everything was rolled back".</summary>
    private static string Sentence(string text) => text.EndsWith('.') || text.EndsWith('!') || text.EndsWith('?') ? text : text + ".";

    /// <summary>True while <paramref name="commandName"/> is running. CMDNAMES lists every active command, nested ones included.</summary>
    internal static bool IsActive(Document doc, string commandName)
    {
        if (doc.CommandInProgress.Contains(commandName, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        try
        {
            return Convert.ToString(Application.GetSystemVariable("CMDNAMES"))?.Contains(commandName, StringComparison.OrdinalIgnoreCase) == true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static Dictionary<long, ObjectId> ResolveObjects(Database db, IReadOnlyList<CommandStep> steps)
    {
        var ids = new Dictionary<long, ObjectId>();
        foreach (var handle in steps.OfType<ObjectStep>().Select(s => s.Handle).Distinct())
        {
            if (!db.TryGetObjectId(new Handle(handle), out var id) || id.IsNull || id.IsErased)
            {
                throw new InvalidOperationException($"Entity {handle:X} no longer exists, so the command was not started.");
            }

            ids[handle] = id;
        }

        return ids;
    }

    /// <summary>
    /// Turns steps into the arguments of <c>Editor.CommandAsync</c>. Points are WORLD coordinates in the script but commands read
    /// them in the current UCS, so they are converted here. The only place steps become command input.
    /// </summary>
    private static object[] ToArguments(IReadOnlyList<CommandStep> steps, IReadOnlyDictionary<long, ObjectId> ids, Editor editor)
    {
        var worldToUcs = editor.CurrentUserCoordinateSystem.Inverse();
        var arguments = new List<object>(steps.Count);

        foreach (var step in steps)
        {
            switch (step)
            {
                case TokenStep token:
                    arguments.Add(token.Text);
                    break;

                case ObjectStep obj:
                    arguments.Add(ids[obj.Handle]);
                    break;

                case PointStep point:
                    if (point.SnapOverride)
                    {
                        arguments.Add("_non");
                    }

                    arguments.Add(new Point3d(point.X, point.Y, 0).TransformBy(worldToUcs));
                    break;

                case PauseStep:
                    arguments.Add(Editor.PauseToken);
                    break;

                case EnterStep:
                    arguments.Add("");
                    break;
            }
        }

        return [.. arguments];
    }
}
