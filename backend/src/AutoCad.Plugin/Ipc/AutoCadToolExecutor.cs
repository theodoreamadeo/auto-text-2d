using System.Runtime.CompilerServices;
using Autodesk.AutoCAD.ApplicationServices.Core;
using AutoCad.Plugin.Tools;
using Shared.Ipc;

namespace AutoCad.Plugin.Ipc;

/// <summary>
/// Marshals a tool call from the pipe server's background thread onto AutoCAD's
/// main document thread, where Transaction/Database calls are actually safe to make.
///
/// A call is posted to AutoCAD's message queue and only runs when AutoCAD is idle. If AutoCAD is busy (the user is
/// mid-command, a dialog is open) the call can wait longer than we are willing to. Without care, such a call would
/// still run later, after the caller has been told "timed out" and has retried, so an edit would be applied twice.
/// Each call therefore has a three-state flag (pending -> running, or pending -> cancelled) flipped atomically:
/// whichever side gets there first wins, and a cancelled call never touches the drawing.
///
/// Tools that wait for a PERSON (pick_from_drawing) take a separate path, <see cref="ExecuteInteractive"/>: they must not
/// hold AutoCAD's UI thread while waiting, and they wait far longer than an ordinary call is allowed to.
/// </summary>
public sealed class AutoCadToolExecutor
{
    /// <summary>How long we wait for AutoCAD to START a call before giving up on it.</summary>
    private static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(10);

    /// <summary>Extra time granted to a call that had already started when the start timeout expired.</summary>
    private static readonly TimeSpan FinishGrace = TimeSpan.FromSeconds(20);

    /// <summary>After asking AutoCAD to abandon an unanswered prompt, how long to wait for it to actually end.</summary>
    private static readonly TimeSpan CancelGrace = TimeSpan.FromSeconds(5);

    private readonly SynchronizationContext _autoCadContext;
    private readonly IInteractiveHost? _interactiveHost;
    private readonly Func<ToolCallRequest, object?> _dispatcher;

    /// <summary>1 while a pick is waiting for the user: only one prompt can be on screen at a time.</summary>
    private int _interactiveBusy;

    /// <param name="dispatcher">
    /// Runs an ordinary tool on AutoCAD's UI thread. Defaults to the real one (under a document lock); a test passes its own so the
    /// executor's behavior can be checked without AutoCAD.
    /// </param>
    public AutoCadToolExecutor(
        SynchronizationContext autoCadContext,
        IInteractiveHost? interactiveHost = null,
        Func<ToolCallRequest, object?>? dispatcher = null)
    {
        _autoCadContext = autoCadContext;
        _interactiveHost = interactiveHost;
        _dispatcher = dispatcher ?? ExecuteInAutoCad;
    }

    public ToolCallResponse Execute(ToolCallRequest request) =>
        ToolDispatcher.IsInteractive(request.Tool) ? ExecuteInteractive(request) : ExecuteNormal(request);

    // ------------------------------------------------------------------ ordinary tools

    private ToolCallResponse ExecuteNormal(ToolCallRequest request)
    {
        var call = new PendingCall();
        _autoCadContext.Post(_ => Run(call, request, _dispatcher), null);

        if (call.Done.Wait(StartTimeout))
        {
            return Finish(call, request);
        }

        // Timed out. If AutoCAD has not started the call yet we can still cancel it, and then it is guaranteed
        // never to run, so the caller may safely retry.
        if (Interlocked.CompareExchange(ref call.State, PendingCall.Cancelled, PendingCall.Pending) == PendingCall.Pending)
        {
            return ToolCallResponse.Fail(
                $"AutoCAD did not start the tool call within {StartTimeout.TotalSeconds:0} seconds (it is probably busy " +
                "with a command or a dialog). The call was NOT executed and nothing changed, so it is safe to retry " +
                "once AutoCAD is idle.");
        }

        // It already started, so it will finish on its own; give it some time.
        if (call.Done.Wait(FinishGrace))
        {
            return Finish(call, request);
        }

        return ToolCallResponse.Fail(
            $"The tool call started in AutoCAD but had not finished after {(StartTimeout + FinishGrace).TotalSeconds:0} seconds. " +
            "It may still complete. Check the drawing (for example with list_entities) before retrying, so a change is not applied twice.");
    }

    /// <summary>
    /// The answer for a finished ordinary call. One case is not final: trim_entity's own engine cannot trim this shape (nothing
    /// was changed), so the trim is handed to AutoCAD's own TRIM, which needs command context and therefore the interactive path.
    /// </summary>
    private ToolCallResponse Finish(PendingCall call, ToolCallRequest request)
    {
        // create_hatch with a point: nothing was touched, and finding the area needs command context too.
        if (call.Error is HatchByPointRequiredException)
        {
            if (_interactiveHost is null)
            {
                return ToolCallResponse.Fail("create_hatch: filling the area around a point is not available in this build of the plugin.");
            }

            try
            {
                return RunInteractive(ToolDispatcher.PrepareHatchByPoint(request.Args));
            }
            catch (InvalidOperationException ex)
            {
                return ToolCallResponse.Fail(ex.Message);
            }
        }

        if (call.Error is not NativeTrimRequiredException)
        {
            return call.ToResponse();
        }

        if (_interactiveHost is null)
        {
            return ToolCallResponse.Fail(call.Error.Message);
        }

        try
        {
            return RunInteractive(ToolDispatcher.PrepareScriptedTrim(request.Args));
        }
        catch (InvalidOperationException ex)
        {
            return ToolCallResponse.Fail(ex.Message);
        }
    }

    private static void Run(PendingCall call, ToolCallRequest request, Func<ToolCallRequest, object?> dispatcher)
    {
        // Lost the race: the caller already gave up and cancelled us. Do nothing at all.
        if (Interlocked.CompareExchange(ref call.State, PendingCall.Running, PendingCall.Pending) != PendingCall.Pending)
        {
            return;
        }

        try
        {
            call.Result = dispatcher(request);
        }
        catch (Exception ex)
        {
            call.Error = ex;
        }
        finally
        {
            call.Done.Set();
        }
    }

    /// <summary>
    /// The only part that touches AutoCAD types. Kept out of <see cref="Run"/> (and never inlined into it) so the
    /// cancellation logic above does not depend on AutoCAD being loadable, which also lets it be tested on its own.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static object? ExecuteInAutoCad(ToolCallRequest request)
    {
        var document = Application.DocumentManager.MdiActiveDocument
            ?? throw new InvalidOperationException("No active AutoCAD drawing.");

        // This callback runs in application context, where AutoCAD does not
        // automatically lock the active document for database writes.
        using var documentLock = document.LockDocument();
        return ToolDispatcher.Dispatch(request.Tool, request.Args);
    }

    // ------------------------------------------------------------------ interactive tools (wait for the user)

    private ToolCallResponse ExecuteInteractive(ToolCallRequest request)
    {
        if (_interactiveHost is null)
        {
            return ToolCallResponse.Fail("Interactive picking is not available in this build of the plugin.");
        }

        IInteractivePlan plan;
        try
        {
            plan = ToolDispatcher.PrepareInteractive(request.Tool, request.Args);
        }
        catch (InvalidOperationException ex)
        {
            return ToolCallResponse.Fail(ex.Message);
        }

        return RunInteractive(plan);
    }

    /// <summary>Runs a validated plan in command context. Only one such request may be in flight: picks, trim sessions and scripted commands share one slot.</summary>
    private ToolCallResponse RunInteractive(IInteractivePlan plan)
    {
        if (_interactiveHost is null)
        {
            return ToolCallResponse.Fail("Interactive picking is not available in this build of the plugin.");
        }

        if (Interlocked.CompareExchange(ref _interactiveBusy, 1, 0) != 0)
        {
            return plan.Refused(
                "busy", "AutoCAD is already waiting for the user (another pick or trim is in progress). Finish or cancel that one first.");
        }

        try
        {
            return WaitForInteractive(_interactiveHost, plan);
        }
        finally
        {
            Volatile.Write(ref _interactiveBusy, 0);
        }
    }

    private ToolCallResponse WaitForInteractive(IInteractiveHost host, IInteractivePlan plan)
    {
        var call = new InteractiveCall();
        _autoCadContext.Post(_ => StartInteractive(host, call, plan), null);

        // Phase 1: AutoCAD must START promptly. If its UI is too busy, cancel before anything is shown.
        if (!call.Started.Wait(StartTimeout) &&
            Interlocked.CompareExchange(ref call.State, PendingCall.Cancelled, PendingCall.Pending) == PendingCall.Pending)
        {
            return plan.Refused(
                "busy",
                $"AutoCAD did not start it within {StartTimeout.TotalSeconds:0} seconds (it is probably busy with a command " +
                "or a dialog), so nothing was shown to the user. Ask them to finish or cancel what they are doing in AutoCAD, then try again.");
        }

        // Phase 2: wait for the person. This is deliberately long.
        if (call.Done.Wait(plan.Timeout))
        {
            return call.ToResponse();
        }

        // Nobody finished in time. Mark the call first so a late answer is ignored, then ask AutoCAD to abandon the prompt or
        // command. Whatever the host reports in return (for a trim: the cuts already made) is passed on with the timeout.
        call.TimedOut = true;
        host.CancelPrompt();
        var answeredAfterCancel = call.Done.Wait(CancelGrace);

        return plan.TimedOut(answeredAfterCancel ? call.Result : null, plan.Timeout);
    }

    /// <summary>Runs on AutoCAD's UI thread. Starts the prompt and returns at once; the host reports back later.</summary>
    private static void StartInteractive(IInteractiveHost host, InteractiveCall call, IInteractivePlan plan)
    {
        // Lost the race: the executor gave up before we started. Show nothing.
        if (Interlocked.CompareExchange(ref call.State, PendingCall.Running, PendingCall.Pending) != PendingCall.Pending)
        {
            return;
        }

        call.Started.Set();

        try
        {
            var refusal = host.CheckReady();
            if (refusal is not null)
            {
                // The plan's reply is already a complete response (a result for picks, an error for scripted edits): do not wrap it again.
                call.Reply = plan.Refused("busy", refusal);
                call.Done.Set();
                return;
            }

            host.Start(
                plan,
                result =>
                {
                    // Kept even after a timeout: the executor may be waiting for exactly this (a cancelled trim session
                    // reports the cuts it made). A late answer that arrives after the executor already replied is simply unread.
                    call.Result = result;
                    call.Done.Set();
                },
                ex =>
                {
                    call.Error = ex;
                    call.Done.Set();
                });
        }
        catch (Exception ex)
        {
            call.Error = ex;
            call.Done.Set();
        }
    }

    // ------------------------------------------------------------------ calls in flight

    /// <summary>
    /// One ordinary tool call in flight. Deliberately not disposed: after a timeout the callback may still touch it later,
    /// and a never-waited-on ManualResetEventSlim holds no unmanaged resources, so the GC reclaims it.
    /// </summary>
    private class PendingCall
    {
        public const int Pending = 0;
        public const int Running = 1;
        public const int Cancelled = 2;

        public int State = Pending;
        public object? Result;
        public Exception? Error;
        public readonly ManualResetEventSlim Done = new(false);

        /// <summary>A finished response that replaces the normal one (set when a plan refuses to start); null otherwise.</summary>
        public ToolCallResponse? Reply;

        public ToolCallResponse ToResponse() =>
            Reply ?? (Error is null ? ToolCallResponse.Ok(Result) : ToolCallResponse.Fail(Error.Message));
    }

    /// <summary>An interactive request in flight: like <see cref="PendingCall"/>, plus "started" and "the wait ran out".</summary>
    private sealed class InteractiveCall : PendingCall
    {
        public readonly ManualResetEventSlim Started = new(false);
        public volatile bool TimedOut;
    }
}
