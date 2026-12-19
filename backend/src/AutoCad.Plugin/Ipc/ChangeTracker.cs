using Autodesk.AutoCAD.DatabaseServices;
using AutoCad.Plugin.Tools;
using Shared.Geometry;

namespace AutoCad.Plugin.Ipc;

/// <summary>The classified changes plus the object ids needed to describe the surviving entities.</summary>
public sealed record TrackedChanges(ChangeSet Set, IReadOnlyDictionary<long, ObjectId> Ids);

/// <summary>
/// Watches the drawing while a command such as TRIM (or any command the plugin drives) runs and works out what it did, from the database's own events:
/// appended, opened for modify, erased. A before/after list of handles would miss edits that keep their handle (trimming the
/// end off a line shortens the SAME entity), so each entity's geometry fingerprint is taken just before its first change.
/// The classification itself is a pure function of final states (see <see cref="ChangeClassifier"/>).
/// </summary>
public sealed class ChangeTracker : IDisposable
{
    private sealed class Touch
    {
        public bool Appended;
        public string? SignatureBefore;
    }

    private readonly Database _db;
    private readonly ObjectId _modelSpaceId;
    private readonly Dictionary<ObjectId, Touch> _touched = [];
    private readonly object _lock = new();
    private bool _subscribed;

    public ChangeTracker(Database db)
    {
        _db = db;
        _modelSpaceId = SymbolUtilityServices.GetBlockModelSpaceId(db);

        db.ObjectAppended += OnAppended;
        db.ObjectOpenedForModify += OnOpenedForModify;
        db.ObjectErased += OnErased;
        _subscribed = true;
    }

    public void Dispose()
    {
        if (!_subscribed)
        {
            return;
        }

        _db.ObjectAppended -= OnAppended;
        _db.ObjectOpenedForModify -= OnOpenedForModify;
        _db.ObjectErased -= OnErased;
        _subscribed = false;
    }

    // Handlers run inside AutoCAD's own operations: they must never throw and must only READ.

    private void OnAppended(object sender, ObjectEventArgs e)
    {
        try
        {
            if (TouchFor(e.DBObject) is { } touch)
            {
                touch.Appended = true;
            }
        }
        catch
        {
            // A missed event only costs us one line in the report.
        }
    }

    private void OnOpenedForModify(object sender, ObjectEventArgs e) => RememberBefore(e.DBObject);

    private void OnErased(object sender, ObjectErasedEventArgs e) => RememberBefore(e.DBObject);

    private void RememberBefore(DBObject obj)
    {
        try
        {
            if (obj is Entity entity && TouchFor(obj) is { } touch && !touch.Appended && touch.SignatureBefore is null)
            {
                touch.SignatureBefore = EntitySignature.Of(entity);
            }
        }
        catch
        {
            // See above.
        }
    }

    /// <summary>The record for a Model Space entity, created on first sight; null for anything else (layers, styles, ...).</summary>
    private Touch? TouchFor(DBObject obj)
    {
        if (obj is not Entity entity || entity.OwnerId != _modelSpaceId)
        {
            return null;
        }

        lock (_lock)
        {
            if (!_touched.TryGetValue(entity.ObjectId, out var touch))
            {
                touch = new Touch();
                _touched[entity.ObjectId] = touch;
            }

            return touch;
        }
    }

    /// <summary>Call once the command is over. Reads the final state of everything that was touched.</summary>
    public TrackedChanges Complete(Transaction tr)
    {
        List<KeyValuePair<ObjectId, Touch>> snapshot;
        lock (_lock)
        {
            snapshot = [.. _touched];
        }

        var touched = new List<TouchedEntity>(snapshot.Count);
        var ids = new Dictionary<long, ObjectId>(snapshot.Count);

        foreach (var (id, touch) in snapshot)
        {
            var alive = !id.IsErased;
            string? after = null;

            // The "after" fingerprint is only needed to tell a real in-place change from a mere touch.
            if (alive && !touch.Appended && touch.SignatureBefore is not null)
            {
                try
                {
                    after = tr.GetObject(id, OpenMode.ForRead) is Entity entity ? EntitySignature.Of(entity) : null;
                }
                catch (Autodesk.AutoCAD.Runtime.Exception)
                {
                    // Treated as unchanged: better to under-report one entity than to fail the whole report.
                }
            }

            var handle = id.Handle.Value;
            touched.Add(new TouchedEntity(handle, touch.Appended, alive, touch.SignatureBefore, after));
            ids[handle] = id;
        }

        return new TrackedChanges(ChangeClassifier.Classify(touched), ids);
    }
}
