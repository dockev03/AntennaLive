namespace AntennaLive.App;

/// <summary>
/// « En direct » pour les tâches de fond lourdes (ADR-39) : antenne prise (bouton PRENDRE L'ANTENNE, AZC-05) ou titre en
/// cours sur les lecteurs A/B du conducteur. Alimenté par l'interface, lu sans verrou par les services.
/// </summary>
internal sealed class StudioAir
{
    private int live;
    private int decks;

    public bool IsOnAir => Volatile.Read(ref live) != 0 || Volatile.Read(ref decks) != 0;

    /// <summary>Levé quand l'état change, sur le thread de l'appelant.</summary>
    public event Action? Changed;

    public void SetLive(bool value) => Set(ref live, value);
    public void SetDecksPlaying(bool value) => Set(ref decks, value);

    private void Set(ref int field, bool value)
    {
        bool before = IsOnAir;
        Volatile.Write(ref field, value ? 1 : 0);
        if (IsOnAir != before)
            Changed?.Invoke();
    }
}
