using Autodesk.AutoCAD.DatabaseServices;
using Shared.Tools;

namespace AutoCad.Plugin.Tools;

/// <summary>
/// Turns the hexadecimal handle text Claude sends back into a live Model Space entity, with an error message
/// Claude can act on whenever it cannot. Never throws for bad input.
/// </summary>
public static class HandleResolver
{
    /// <summary>
    /// Resolves one handle. Returns null (and sets <paramref name="error"/>) when the text is not a handle, no such
    /// object exists, it was erased, it is not a drawing entity (e.g. a layer), or it is not in Model Space.
    /// </summary>
    public static Entity? TryResolve(
        Transaction tr, Database db, string? text, out string? error, OpenMode mode = OpenMode.ForRead)
    {
        error = null;

        if (!HandleText.TryParse(text, out var value))
        {
            error = $"'{text}' is not a valid entity handle (expected hexadecimal such as 2DE).";
            return null;
        }

        var shown = HandleText.Format(value);

        if (!db.TryGetObjectId(new Handle(value), out var id) || id.IsNull)
        {
            error = $"No entity with handle {shown} exists in this drawing.";
            return null;
        }

        if (id.IsErased)
        {
            error = $"Entity {shown} has been erased.";
            return null;
        }

        DBObject obj;
        try
        {
            obj = tr.GetObject(id, mode);
        }
        catch (Autodesk.AutoCAD.Runtime.Exception ex)
        {
            error = $"Entity {shown} could not be opened ({ex.ErrorStatus}).";
            return null;
        }

        if (obj is not Entity entity)
        {
            error = $"Handle {shown} is a {obj.GetRXClass().Name}, not a drawing entity.";
            return null;
        }

        if (entity.OwnerId != SymbolUtilityServices.GetBlockModelSpaceId(db))
        {
            error = $"Entity {shown} is not in Model Space (only Model Space entities can be used).";
            return null;
        }

        return entity;
    }

    /// <summary>
    /// All-or-nothing: resolves every handle or throws one <see cref="InvalidOperationException"/> that lists every
    /// problem. Duplicates are collapsed. Built for the modify tools, which must not half-apply an edit.
    /// </summary>
    public static List<Entity> ResolveAll(
        Transaction tr, Database db, IReadOnlyList<string> handles, OpenMode mode = OpenMode.ForRead)
    {
        var entities = new List<Entity>(handles.Count);
        var seen = new HashSet<ObjectId>();
        var problems = new List<string>();

        foreach (var handle in handles)
        {
            var entity = TryResolve(tr, db, handle, out var error, mode);
            if (entity is null)
            {
                problems.Add(error!);
            }
            else if (seen.Add(entity.ObjectId))
            {
                entities.Add(entity);
            }
        }

        if (problems.Count > 0)
        {
            throw new InvalidOperationException(string.Join(" ", problems));
        }

        return entities;
    }
}
