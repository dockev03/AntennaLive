namespace AntennaLive.Core;

/// <summary>
/// Piles annuler / rétablir (CON-24). Les états sont des instantanés complets, jamais des écarts : restaurer un état ne dépend
/// donc pas de l'ordre dans lequel les modifications ont été faites. Borné, en mémoire, sans effet sur l'antenne.
/// </summary>
public sealed class UndoHistory<T>(int capacity = UndoHistory<T>.DefaultCapacity, IEqualityComparer<T>? comparer = null)
{
    public const int DefaultCapacity = 50;

    private readonly List<T> undo = [];
    private readonly List<T> redo = [];
    private readonly IEqualityComparer<T> equality = comparer ?? EqualityComparer<T>.Default;

    public bool CanUndo => undo.Count > 0;
    public bool CanRedo => redo.Count > 0;

    /// <summary>Garde l'état d'avant une modification. Faux (rien n'est gardé) si cet état est déjà le dernier gardé.</summary>
    public bool Record(T before)
    {
        if (undo.Count > 0 && equality.Equals(undo[^1], before))
            return false;
        undo.Add(before);
        if (undo.Count > capacity)
            undo.RemoveAt(0);
        redo.Clear();
        return true;
    }

    /// <summary>Reprend le dernier état gardé ; <paramref name="current"/> devient rétablissable.</summary>
    public bool TryUndo(T current, out T state) => Move(undo, redo, current, out state);

    public bool TryRedo(T current, out T state) => Move(redo, undo, current, out state);

    public void Clear()
    {
        undo.Clear();
        redo.Clear();
    }

    private bool Move(List<T> from, List<T> to, T current, out T state)
    {
        if (from.Count == 0)
        {
            state = default!;
            return false;
        }
        state = from[^1];
        from.RemoveAt(from.Count - 1);
        to.Add(current);
        if (to.Count > capacity)
            to.RemoveAt(0);
        return true;
    }
}

/// <summary>Restauration de la partie encore modifiable d'une liste : ce qui est figé ne bouge jamais.</summary>
public static class TailRestore
{
    /// <summary>
    /// Liste obtenue en ramenant la fin de <paramref name="current"/> à <paramref name="target"/>. Les <paramref name="frozen"/>
    /// premiers éléments (déjà joués ou en cours) restent tels quels ; un élément de <paramref name="target"/> qui s'y trouve
    /// désormais n'est pas remis. Un élément <paramref name="isLocked"/> (verrouillé) absent de la cible n'est pas retiré.
    /// </summary>
    public static IReadOnlyList<T> Plan<T>(IReadOnlyList<T> current, int frozen, IReadOnlyList<T> target, Func<T, bool> isLocked)
        where T : class
    {
        frozen = Math.Clamp(frozen, 0, current.Count);
        var result = new List<T>(current.Take(frozen));
        var fixedPart = new HashSet<T>(result, ReferenceEqualityComparer.Instance as IEqualityComparer<T>);
        var wanted = new HashSet<T>(target, ReferenceEqualityComparer.Instance as IEqualityComparer<T>);
        foreach (var item in target)
        {
            if (fixedPart.Add(item))
                result.Add(item);
        }
        for (int i = frozen; i < current.Count; i++)
        {
            var item = current[i];
            if (!wanted.Contains(item) && isLocked(item))
                result.Insert(Math.Min(i, result.Count), item);
        }
        return result;
    }
}
