namespace Shared.Geometry;

/// <summary>
/// One Model Space entity that AutoCAD touched while a command ran, with just enough to decide what really happened to it.
/// </summary>
/// <param name="Handle">The entity's handle as a number.</param>
/// <param name="Appended">It was added to the drawing during the command (a new piece).</param>
/// <param name="AliveAtEnd">It exists when the command is over (it may have been erased and later restored by Undo).</param>
/// <param name="SignatureBefore">A fingerprint of its geometry taken just before it was first changed; null if never captured.</param>
/// <param name="SignatureAfter">The same fingerprint once the command is over; null if it is gone or was not captured.</param>
public readonly record struct TouchedEntity(
    long Handle,
    bool Appended,
    bool AliveAtEnd,
    string? SignatureBefore,
    string? SignatureAfter);

/// <summary>What a command did to the drawing, as handles in ascending order.</summary>
public sealed record ChangeSet(IReadOnlyList<long> Erased, IReadOnlyList<long> Created, IReadOnlyList<long> Modified)
{
    public bool IsEmpty => Erased.Count == 0 && Created.Count == 0 && Modified.Count == 0;
}

/// <summary>
/// Turns "AutoCAD touched these entities" into "this was erased, this was created, this was modified".
/// Decides by each entity's FINAL state, never by the order events arrived in, because AutoCAD's own Undo option inside a
/// command fires events too (it erases what was just created and restores what was just erased).
/// </summary>
public static class ChangeClassifier
{
    public static ChangeSet Classify(IEnumerable<TouchedEntity> touched)
    {
        var erased = new List<long>();
        var created = new List<long>();
        var modified = new List<long>();

        foreach (var t in touched)
        {
            if (t.Appended)
            {
                // Added during the command: a real new piece only if it is still there. Created and then undone = nothing.
                if (t.AliveAtEnd)
                {
                    created.Add(t.Handle);
                }

                continue;
            }

            if (!t.AliveAtEnd)
            {
                erased.Add(t.Handle);
                continue;
            }

            // Still there and not new: it counts as modified only if its geometry really differs from before. This drops
            // entities that were merely opened for write, or erased and then restored by Undo.
            if (t.SignatureBefore is not null && t.SignatureAfter is not null && t.SignatureBefore != t.SignatureAfter)
            {
                modified.Add(t.Handle);
            }
        }

        erased.Sort();
        created.Sort();
        modified.Sort();
        return new ChangeSet(erased, created, modified);
    }
}
