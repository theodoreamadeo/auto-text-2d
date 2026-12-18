using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.ApplicationServices.Core;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using AutoCad.Plugin.Interop;
using AutoCad.Plugin.Tools;
using Shared.Geometry;
using Shared.Tools;

namespace AutoCad.Plugin.Ipc;

/// <summary>
/// The real interactive host: asks the user to click in AutoCAD. A prompt only works inside a command, and the normal tool
/// path holds AutoCAD's UI thread (under a document lock) until the call returns, which would deadlock a prompt that needs
/// that same thread. So a pick starts the prompt through <c>ExecuteInCommandContextAsync</c> and returns at once; the
/// callback runs the prompt and reports back when the user is done.
/// </summary>
public sealed class AutoCadInteractiveHost : IInteractiveHost
{
    public string? CheckReady()
    {
        var doc = Application.DocumentManager.MdiActiveDocument;
        if (doc is null)
        {
            return "No drawing is open in AutoCAD.";
        }

        if (!doc.Editor.IsQuiescent)
        {
            return "AutoCAD is busy with another command. Ask the user to finish or cancel it, then try again.";
        }

        if (!doc.Database.TileMode)
        {
            return "AutoCAD is showing a layout (paper space). Ask the user to switch to the Model tab, then try again.";
        }

        return null;
    }

    public void Start(IInteractivePlan plan, Action<object> complete, Action<Exception> fail)
    {
        var documents = Application.DocumentManager;
        var doc = documents.MdiActiveDocument
            ?? throw new InvalidOperationException("No drawing is open in AutoCAD.");

        WindowFocus.BringAutoCadToFront();

        // The caller must hear back exactly once, from whichever of these happens first.
        var signaled = 0;
        void Complete(object result)
        {
            if (Interlocked.Exchange(ref signaled, 1) == 0)
            {
                complete(result);
            }
        }

        void Fail(Exception ex)
        {
            if (Interlocked.Exchange(ref signaled, 1) == 0)
            {
                fail(ex);
            }
        }

        // Returns immediately; the callback runs once AutoCAD can host a command-context prompt. The callback returns a Task
        // that stays unfinished while the prompt or the whole command is still running: if it returned a finished task
        // straight away, command context could end underneath a TRIM that is still waiting for the user.
        var execution = documents.ExecuteInCommandContextAsync(
            async _ =>
            {
                try
                {
                    Complete(plan switch
                    {
                        PickPlan pick => Prompt(doc, pick),
                        TrimPlan trim => await RunTrimAsync(doc, trim),
                        _ => throw new InvalidOperationException($"Unknown interactive plan '{plan.GetType().Name}'."),
                    });
                }
                catch (Exception ex)
                {
                    Fail(ex);
                }
            },
            null);

        // If AutoCAD cannot enter command context at all (for example because a command is already active), this fails and
        // the callback above NEVER runs. Without watching for that, nothing would ever answer and the user would wait out
        // the whole timeout and then be told, wrongly, that they did not click.
        _ = ReportFailureAsync(execution, Fail);
    }

    // ------------------------------------------------------------------ trim_interactive: AutoCAD's own TRIM

    /// <summary>The most extra "wait for the user" rounds in one TRIM session: a guard against a loop that never ends.</summary>
    private const int MaxTrimPauses = 500;

    /// <summary>
    /// Runs AutoCAD's real TRIM command and keeps it open until the user finishes (Enter or right-click) or stops it (Esc).
    /// Native TRIM is NOT all-or-nothing: cuts made before an Esc stay, so the change lists are reported on every exit.
    /// </summary>
    private static async Task<TrimInteractiveResult> RunTrimAsync(Document doc, TrimPlan plan)
    {
        var db = doc.Database;
        var editor = doc.Editor;

        // Resolve the cutting edges BEFORE touching anything: a bad handle is then a plain error, with TRIM never started.
        var edgeIds = plan.BoundaryHandles is null ? null : ResolveBoundaryIds(db, plan.BoundaryHandles);

        var savedMode = ReadTrimExtendMode();
        using var tracker = new TrimChangeTracker(db);

        var status = "done";
        string? message = null;
        try
        {
            // Quick mode (1): every visible curve is a cutting edge and the first prompt is already "pick the part to remove".
            // Standard mode (0): we name the cutting edges first. Set explicitly so the prompt order is predictable, and READ IT
            // BACK: if the write silently failed while the user is in quick mode, our cutting-edge ObjectIds would be fed to
            // quick TRIM's "pick the object to trim" prompt, and the user's cutting edges would be trimmed or even deleted.
            if (!TrySetTrimExtendMode(edgeIds is null ? 1 : 0))
            {
                return TrimInteractiveResult.Empty(
                    "failed",
                    "Could not set AutoCAD's TRIM mode (TRIMEXTENDMODE), so TRIM was not started and nothing was changed.");
            }

            editor.WriteMessage("\n" + plan.Prompt + "\n");

            if (edgeIds is null)
            {
                await editor.CommandAsync("_.TRIM", Editor.PauseToken);
            }
            else
            {
                var args = new List<object> { "_.TRIM" };
                args.AddRange(edgeIds.Select(id => (object)id));
                args.Add("");                       // Enter: that is all the cutting edges
                args.Add(Editor.PauseToken);        // then the user picks the parts to remove
                await editor.CommandAsync([.. args]);
            }

            // TRIM keeps asking for more parts until the user presses Enter or right-clicks; keep handing it back to the user.
            for (var pauses = 0; pauses < MaxTrimPauses && IsTrimActive(doc); pauses++)
            {
                await editor.CommandAsync(Editor.PauseToken);
            }
        }
        catch (Autodesk.AutoCAD.Runtime.Exception ex) when (ex.ErrorStatus == Autodesk.AutoCAD.Runtime.ErrorStatus.UserBreak)
        {
            status = "cancelled";
            message = "The user pressed Esc, which stopped TRIM. Cuts made before that stay.";
        }
        catch (Autodesk.AutoCAD.Runtime.Exception ex)
        {
            status = "failed";
            message = $"AutoCAD stopped TRIM with an error ({ex.Message}). Cuts made before that stay.";
        }
        catch (Exception ex)
        {
            // Anything else (a cancelled awaiter, say) must not lose the change lists: cuts may already have been made.
            status = "failed";
            message = $"The trim session ended unexpectedly ({ex.GetType().Name}: {ex.Message}). Cuts made before that stay.";
        }
        finally
        {
            WriteTrimExtendMode(savedMode);
        }

        return DescribeTrim(db, tracker, status, message);
    }

    /// <summary>Turns the tracker's findings into the tool result, with short descriptions of up to 20 entities.</summary>
    private static TrimInteractiveResult DescribeTrim(Database db, TrimChangeTracker tracker, string status, string? message)
    {
        using var tr = db.TransactionManager.StartOpenCloseTransaction();
        var changes = tracker.Complete(tr);
        var set = changes.Set;

        var described = new List<EntityInfo>();
        foreach (var handle in set.Created.Concat(set.Modified).Take(MaxDescribed))
        {
            try
            {
                if (changes.Ids.TryGetValue(handle, out var id) && tr.GetObject(id, OpenMode.ForRead) is Entity entity)
                {
                    described.Add(EntityDescriber.Describe(entity, detailed: false));
                }
            }
            catch (Autodesk.AutoCAD.Runtime.Exception)
            {
                // Described entities are a convenience; the handle lists are what matters.
            }
        }

        // An honest empty result: TRIM ran (or was stopped) and changed nothing.
        if (message is null && set.IsEmpty)
        {
            message = "TRIM ended without changing anything.";
        }

        return new TrimInteractiveResult(
            status,
            message,
            [.. set.Erased.Select(HandleText.Format)],
            [.. set.Created.Select(HandleText.Format)],
            [.. set.Modified.Select(HandleText.Format)],
            [.. described],
            set.Created.Count + set.Modified.Count > MaxDescribed);
    }

    private static ObjectId[] ResolveBoundaryIds(Database db, IReadOnlyList<string> handles)
    {
        using var tr = db.TransactionManager.StartOpenCloseTransaction();
        try
        {
            return [.. HandleResolver.ResolveAll(tr, db, handles, OpenMode.ForRead).Select(e => e.ObjectId)];
        }
        catch (InvalidOperationException ex)
        {
            throw new InvalidOperationException($"trim_interactive: boundaryHandles: {ex.Message}");
        }
    }

    /// <summary>
    /// True while TRIM is still running (the user has not pressed Enter or right-clicked yet). TRIM runs nested inside the
    /// command-context wrapper, so "the command in progress" may name the wrapper instead; CMDNAMES lists every active
    /// command, nested ones included, so both are checked. Reading the wrong one would end the session after a single click.
    /// </summary>
    private static bool IsTrimActive(Document doc)
    {
        if (doc.CommandInProgress.Contains("TRIM", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        try
        {
            return Convert.ToString(Application.GetSystemVariable("CMDNAMES"))?.Contains("TRIM", StringComparison.OrdinalIgnoreCase) == true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    // TRIMEXTENDMODE (0 = standard, 1 = quick) decides TRIM's prompt order. It is the user's setting, so it is saved and put
    // back on every exit path. If it cannot be set (and confirmed by reading it back) TRIM is not started at all: running in
    // an unknown mode could make our cutting-edge arguments trim or delete the edges themselves.

    private static object? ReadTrimExtendMode()
    {
        try
        {
            return Application.GetSystemVariable("TRIMEXTENDMODE");
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Sets TRIMEXTENDMODE (as a short, the type AutoCAD uses) and confirms by reading it back.</summary>
    private static bool TrySetTrimExtendMode(int mode)
    {
        try
        {
            Application.SetSystemVariable("TRIMEXTENDMODE", (short)mode);
            return Convert.ToInt32(Application.GetSystemVariable("TRIMEXTENDMODE")) == mode;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static void WriteTrimExtendMode(object? value)
    {
        if (value is null)
        {
            return;
        }

        try
        {
            Application.SetSystemVariable("TRIMEXTENDMODE", value);
        }
        catch (Exception)
        {
            // Nothing sensible to do: see above.
        }
    }

    /// <summary>ExecuteInCommandContextAsync returns an awaitable (not a Task); awaiting it rethrows any failure.</summary>
    private static async Task ReportFailureAsync(DocumentCollection.ExecutionResult execution, Action<Exception> fail)
    {
        try
        {
            await execution;
        }
        catch (Exception ex)
        {
            fail(ex);
        }
    }

    public void CancelPrompt() => WindowFocus.SendEscape();

    /// <summary>How many times an entity pick is repeated when the click hits empty space or something not allowed.</summary>
    private const int MaxEntityAttempts = 3;

    /// <summary>Handles returned by one entities pick, and how many of them are described in full.</summary>
    private const int MaxSelectedHandles = 200;

    private const int MaxDescribed = 20;

    private static readonly PickFromDrawingResult Cancelled =
        new("cancelled", "The user cancelled the pick (Esc or right-click).");

    private static PickFromDrawingResult Prompt(Document doc, PickPlan plan) => plan.Mode switch
    {
        "point" => PromptForPoint(doc, plan),
        "entity" => PromptForEntity(doc, plan),
        "entities" => PromptForEntities(doc, plan),
        _ => throw new InvalidOperationException($"Unknown pick mode '{plan.Mode}'."),
    };

    /// <summary>
    /// One clicked object: its handle, where it was clicked, and what it is. Clicking empty space, or an object that is not
    /// allowed, asks again (up to <see cref="MaxEntityAttempts"/> times) with the reason shown on the command line.
    /// </summary>
    private static PickFromDrawingResult PromptForEntity(Document doc, PickPlan plan)
    {
        var editor = doc.Editor;
        var db = doc.Database;
        string? problem = null;

        for (var attempt = 1; attempt <= MaxEntityAttempts; attempt++)
        {
            // AllowNone makes Enter / right-click return "none", which we treat as a cancel, like Esc.
            var options = new PromptEntityOptions("\n" + (problem is null ? "" : problem + " ") + plan.Prompt + " ") { AllowNone = true };
            var result = editor.GetEntity(options);

            if (result.Status == PromptStatus.Error || (result.Status == PromptStatus.OK && result.ObjectId.IsNull))
            {
                problem = "Nothing was clicked: click ON an object.";   // the click hit empty space
                continue;
            }

            if (result.Status != PromptStatus.OK)
            {
                return Cancelled;
            }

            // Read-only, and only while describing the one object: nothing here changes the drawing.
            using var tr = db.TransactionManager.StartOpenCloseTransaction();
            if (tr.GetObject(result.ObjectId, OpenMode.ForRead) is not Entity entity ||
                entity.OwnerId != SymbolUtilityServices.GetBlockModelSpaceId(db))
            {
                problem = "That is not an object in Model Space.";
                continue;
            }

            var kind = EntityKinds.FromDxfName(entity.GetRXClass().DxfName);
            if (plan.AllowedTypes is { } allowed && !allowed.Contains(kind))
            {
                problem = $"That is a {kind}; click one of: {string.Join(", ", allowed)}.";
                continue;
            }

            var point = ResolvePickedPoint(editor, entity, result.PickedPoint);
            if (point is null)
            {
                problem = "AutoCAD returned a point that could not be used.";
                continue;
            }

            return new PickFromDrawingResult(
                "picked", null, point, entity.Handle.ToString(), EntityDescriber.Describe(entity, detailed: false));
        }

        return new PickFromDrawingResult(
            "cancelled", $"No suitable object was clicked after {MaxEntityAttempts} tries" + (problem is null ? "." : $" (last problem: {problem})"));
    }

    /// <summary>
    /// Several objects, picked by clicking or window-selecting and finished with Enter or right-click. Returns up to
    /// <see cref="MaxSelectedHandles"/> handles, and describes the first <see cref="MaxDescribed"/>.
    /// </summary>
    private static PickFromDrawingResult PromptForEntities(Document doc, PickPlan plan)
    {
        var editor = doc.Editor;
        var db = doc.Database;

        // In a selection prompt right-click / Enter FINISHES the selection (only Esc cancels), so say so on the command line.
        var result = editor.GetSelection(new PromptSelectionOptions
        {
            MessageForAdding = "\n" + plan.Prompt + " (click or window-select, then right-click or Enter when done) ",
        });
        if (result.Status != PromptStatus.OK)
        {
            return Cancelled;
        }

        // The type comes from the class name, so objects of other types are never opened.
        var selected = result.Value.GetObjectIds();
        var ids = selected
            .Where(id => plan.AllowedTypes is not { } allowed || allowed.Contains(EntityKinds.FromDxfName(id.ObjectClass.DxfName)))
            .ToList();
        var leftOut = selected.Length - ids.Count;

        if (ids.Count == 0)
        {
            return new PickFromDrawingResult(
                "cancelled",
                plan.AllowedTypes is { } types
                    ? $"None of the selected objects were of an allowed type ({string.Join(", ", types)})."
                    : "No objects were selected.");
        }

        // Anything dropped or capped is said out loud, so Claude can tell the user instead of silently using a smaller set.
        var notes = new List<string>();
        if (leftOut > 0)
        {
            notes.Add($"{leftOut} selected object{(leftOut == 1 ? " was" : "s were")} not of an allowed type ({string.Join(", ", plan.AllowedTypes!)}) and left out.");
        }

        if (ids.Count > MaxSelectedHandles)
        {
            notes.Add($"{ids.Count} objects were selected; only the first {MaxSelectedHandles} handles are returned.");
        }

        var handles = ids.Take(MaxSelectedHandles).Select(id => id.Handle.ToString()).ToArray();

        using var tr = db.TransactionManager.StartOpenCloseTransaction();
        var described = new List<EntityInfo>();
        foreach (var id in ids.Take(MaxDescribed))
        {
            if (tr.GetObject(id, OpenMode.ForRead) is Entity entity)
            {
                described.Add(EntityDescriber.Describe(entity, detailed: false));
            }
        }

        return new PickFromDrawingResult(
            "picked",
            notes.Count > 0 ? string.Join(" ", notes) : null,
            Count: ids.Count,
            Handles: handles,
            Entities: [.. described],
            EntitiesTruncated: ids.Count > MaxDescribed);
    }

    /// <summary>
    /// The point where the object was clicked, in world coordinates. It is not documented whether PickedPoint arrives in
    /// world or UCS coordinates, and a wrong guess would silently remove the wrong piece in trim under a rotated UCS.
    /// Since the user clicked ON the object, the right reading is the one that lands on it: try both, keep the closer.
    /// </summary>
    private static double[]? ResolvePickedPoint(Editor editor, Entity entity, Point3d picked)
    {
        var fromUcs = picked.TransformBy(editor.CurrentUserCoordinateSystem);
        var chosen = fromUcs;

        if (entity is Curve curve)
        {
            try
            {
                var viaUcs = curve.GetClosestPointTo(fromUcs, false).DistanceTo(fromUcs);
                var asWorld = curve.GetClosestPointTo(picked, false).DistanceTo(picked);
                chosen = viaUcs <= asWorld ? fromUcs : picked;
            }
            catch (Autodesk.AutoCAD.Runtime.Exception)
            {
                // Keep the UCS reading; with the default UCS both are the same anyway.
            }
        }

        return Num.R(new[] { chosen.X, chosen.Y });
    }

    private static PickFromDrawingResult PromptForPoint(Document doc, PickPlan plan)
    {
        var editor = doc.Editor;

        // AllowNone makes Enter / right-click return "none", which we treat as a cancel, like Esc.
        var options = new PromptPointOptions("\n" + plan.Prompt + " ") { AllowNone = true };
        var result = editor.GetPoint(options);

        if (result.Status != PromptStatus.OK)
        {
            return Cancelled;
        }

        // GetPoint answers in the current UCS; every other tool works in world coordinates.
        var world = result.Value.TransformBy(editor.CurrentUserCoordinateSystem);
        var point = Num.R(new[] { world.X, world.Y });
        return point is null
            ? new PickFromDrawingResult("cancelled", "AutoCAD returned a point that could not be used.")
            : new PickFromDrawingResult("picked", null, point);
    }
}
