using Autodesk.AutoCAD.DatabaseServices;
using AutoCad.Plugin.Tools;
using Shared.Geometry;
using Shared.Tools;

namespace AutoCad.Plugin.Ipc;

/// <summary>The classified changes of a command as handle text plus short descriptions, ready to put in a tool result.</summary>
public sealed record ChangeSummary(
    string[] Erased,
    string[] Created,
    string[] Modified,
    EntityInfo[] Entities,
    bool EntitiesTruncated);

public static class ChangeReport
{
    /// <summary>At most this many created/modified entities are described in a result.</summary>
    public const int MaxDescribed = 20;

    public static ChangeSummary Summarize(Database db, TrackedChanges changes)
    {
        var set = changes.Set;

        using var tr = db.TransactionManager.StartOpenCloseTransaction();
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

        return new ChangeSummary(
            [.. set.Erased.Select(HandleText.Format)],
            [.. set.Created.Select(HandleText.Format)],
            [.. set.Modified.Select(HandleText.Format)],
            [.. described],
            set.Created.Count + set.Modified.Count > MaxDescribed);
    }
}
