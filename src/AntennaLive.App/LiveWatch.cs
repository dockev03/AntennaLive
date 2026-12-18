namespace AntennaLive.App;

/// <summary>État du contrôle de prise d'antenne (AZC-06).</summary>
internal enum LiveCheck
{
    /// <summary>Direct non attendu : aucune vérification.</summary>
    None,
    /// <summary>Direct attendu, pas encore vu, délai de tolérance en cours.</summary>
    Waiting,
    /// <summary>AzuraCast voit le DJ connecté.</summary>
    Live,
    /// <summary>AzuraCast répond mais ne voit pas le direct depuis le délai : alerte.</summary>
    Missing,
    /// <summary>AzuraCast ne répond plus depuis le délai : le direct ne peut pas être vérifié.</summary>
    Unverified
}

/// <summary>
/// Règle du contrôle de prise d'antenne (AZC-06, ADR-37), sans horloge propre : l'appelant fournit l'heure. Le direct est
/// attendu quand l'opérateur l'arme (13b l'armera à la prise d'antenne). Une période « non confirmé » commence à l'armement
/// ou au décrochage ; au-delà du délai, elle devient une alerte. Un direct vu efface la période.
/// </summary>
internal sealed class LiveWatch
{
    private bool expected;
    private bool? observed;
    private DateTimeOffset? unconfirmedSince;

    public bool Expected => expected;

    public void SetExpected(bool value, DateTimeOffset now)
    {
        if (expected == value)
            return;
        expected = value;
        unconfirmedSince = observed == true ? null : now;
    }

    /// <summary>Dernière lecture d'AzuraCast : vrai ou faux si la réponse est arrivée, null si elle manque.</summary>
    public void Observe(bool? isLive, DateTimeOffset now)
    {
        if (isLive == true)
            unconfirmedSince = null;
        else if (observed == true || unconfirmedSince is null)
            unconfirmedSince = now;
        observed = isLive;
    }

    public LiveCheck Evaluate(DateTimeOffset now, TimeSpan grace)
    {
        if (!expected)
            return LiveCheck.None;
        if (unconfirmedSince is not { } since)
            return LiveCheck.Live;
        if (now - since < grace)
            return LiveCheck.Waiting;
        return observed == false ? LiveCheck.Missing : LiveCheck.Unverified;
    }
}
