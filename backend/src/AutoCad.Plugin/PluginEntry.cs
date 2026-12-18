using Autodesk.AutoCAD.ApplicationServices.Core;
using Autodesk.AutoCAD.Runtime;
using AutoCad.Plugin.Ipc;
using Shared.Ipc;

[assembly: ExtensionApplication(typeof(AutoCad.Plugin.PluginEntry))]
[assembly: CommandClass(typeof(AutoCad.Plugin.Commands.HelloCommand))]

namespace AutoCad.Plugin;

/// <summary>
/// Loaded by AutoCAD at startup (see the ApplicationPlugins bundle), usually BEFORE any drawing is open and possibly
/// before the UI loop is running. Anything that needs a drawing or the UI context is therefore retried from
/// <c>Application.Idle</c>, which keeps firing once AutoCAD is up, instead of silently never happening. (A document-activated
/// event would not do: it may already have fired, and a user who cannot type commands may never switch drawings.)
/// </summary>
public class PluginEntry : IExtensionApplication
{
    private PipeServer? _pipeServer;
    private readonly List<string> _pendingMessages = [];
    private bool _watchingIdle;

    public void Initialize()
    {
        Say("\nAuto Text 2D Plugin Loaded Successfully.\n");

        if (TryStartPipeServer())
        {
            Say("\nAuto Text 2D is ready: the chat app can now talk to AutoCAD.\n");
        }
        else
        {
            // The UI synchronization context is not available yet; keep trying until it is.
            WatchIdle();
        }
    }

    public void Terminate()
    {
        StopWatchingIdle();
        _pipeServer?.Stop();
    }

    private bool TryStartPipeServer()
    {
        var autoCadContext = Autodesk.AutoCAD.Runtime.SynchronizationContext.Current;
        if (autoCadContext is null)
        {
            return false;
        }

        var executor = new AutoCadToolExecutor(autoCadContext, new AutoCadInteractiveHost());
        _pipeServer = new PipeServer(PipeConstants.PipeName, executor.Execute);
        _pipeServer.Start();
        return true;
    }

    /// <summary>Writes to the active drawing's command line now, or holds the message until there is one.</summary>
    private void Say(string message)
    {
        var doc = Application.DocumentManager.MdiActiveDocument;
        if (doc is not null)
        {
            doc.Editor.WriteMessage(message);
            return;
        }

        _pendingMessages.Add(message);
        WatchIdle();
    }

    private void WatchIdle()
    {
        if (_watchingIdle)
        {
            return;
        }

        _watchingIdle = true;
        Application.Idle += OnIdle;
    }

    private void StopWatchingIdle()
    {
        if (!_watchingIdle)
        {
            return;
        }

        Application.Idle -= OnIdle;
        _watchingIdle = false;
    }

    /// <summary>Cheap by design: it runs every time AutoCAD is idle until its work is done, then unsubscribes.</summary>
    private void OnIdle(object? sender, EventArgs e)
    {
        var doc = Application.DocumentManager.MdiActiveDocument;

        if (doc is not null && _pendingMessages.Count > 0)
        {
            foreach (var message in _pendingMessages)
            {
                doc.Editor.WriteMessage(message);
            }

            _pendingMessages.Clear();
        }

        if (_pipeServer is null && TryStartPipeServer())
        {
            Say("\nAuto Text 2D is ready: the chat app can now talk to AutoCAD.\n");
        }

        // Done once the listener is up and nothing is left waiting for a drawing to be shown in.
        if (_pipeServer is not null && _pendingMessages.Count == 0)
        {
            StopWatchingIdle();
        }
    }
}
