namespace AntennaLive.App;

internal enum ShortcutAssign
{
    Done,
    Reserved,
    Conflict,
    UnknownAction
}

/// <summary>Association action vers touche (PER-07). Une touche ne sert qu'à une action ; une touche réservée ne se lie pas.</summary>
internal sealed class ShortcutMap
{
    private readonly Dictionary<string, ShortcutChord> byAction = [];
    private readonly Dictionary<ShortcutChord, string> byChord = [];
    private readonly Lock gate = new();

    public ShortcutMap() => ResetToDefaults();

    public event Action? Changed;

    public ShortcutChord? ChordOf(string id)
    {
        lock (gate)
            return byAction.TryGetValue(id, out var chord) ? chord : null;
    }

    public string? ActionOf(ShortcutChord chord)
    {
        lock (gate)
            return byChord.GetValueOrDefault(chord);
    }

    public IReadOnlyDictionary<string, ShortcutChord> Snapshot()
    {
        lock (gate)
            return new Dictionary<string, ShortcutChord>(byAction);
    }

    /// <summary>Lie <paramref name="chord"/> à <paramref name="id"/>, ou retire la touche si <paramref name="chord"/> est nul.</summary>
    public ShortcutAssign TryAssign(string id, ShortcutChord? chord, out string? conflict)
    {
        conflict = null;
        if (ShortcutCatalog.Find(id) is null)
            return ShortcutAssign.UnknownAction;
        lock (gate)
        {
            if (chord is { } wanted)
            {
                if (wanted.IsReserved)
                    return ShortcutAssign.Reserved;
                if (byChord.TryGetValue(wanted, out var owner) && owner != id)
                {
                    conflict = owner;
                    return ShortcutAssign.Conflict;
                }
            }
            if (byAction.Remove(id, out var previous))
                byChord.Remove(previous);
            if (chord is { } added)
            {
                byAction[id] = added;
                byChord[added] = id;
            }
        }
        Changed?.Invoke();
        return ShortcutAssign.Done;
    }

    public void ResetToDefaults()
    {
        lock (gate)
        {
            byAction.Clear();
            byChord.Clear();
            foreach (var (id, chord) in ShortcutCatalog.Defaults)
            {
                byAction[id] = chord;
                byChord[chord] = id;
            }
        }
        Changed?.Invoke();
    }
}
