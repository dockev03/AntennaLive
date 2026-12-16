namespace AntennaLive.Integrations.X32;

[Flags]
internal enum X32LinkActions
{
    None = 0,
    /// <summary>Envoyer `/info` : recherche et preuve de vie.</summary>
    Poll = 1,
    /// <summary>Envoyer `/xremote` : l'abonnement de la console expire après 10 s.</summary>
    Renew = 2
}

/// <summary>Règles de délai de la liaison X32 (X32-01), sans réseau ni horloge : l'appelant fournit le temps écoulé.</summary>
internal sealed class X32LinkState(TimeSpan start)
{
    public static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);
    /// <summary>Un renouvellement perdu est rattrapé à 8 s, avant l'expiration à 10 s.</summary>
    public static readonly TimeSpan RenewInterval = TimeSpan.FromSeconds(4);
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(6);

    private TimeSpan lastHeard = start;
    private TimeSpan nextPoll = start;
    private TimeSpan nextRenew;

    public X32Status Status { get; private set; } = X32Status.Searching;

    public X32LinkActions Advance(TimeSpan now)
    {
        if (now - lastHeard >= Timeout)
            Status = X32Status.Offline;

        var actions = X32LinkActions.None;
        if (now >= nextPoll)
        {
            actions |= X32LinkActions.Poll;
            nextPoll = now + PollInterval;
        }
        if (Status == X32Status.Connected && now >= nextRenew)
        {
            actions |= X32LinkActions.Renew;
            nextRenew = now + RenewInterval;
        }
        return actions;
    }

    /// <summary>La console a répondu. À la connexion, l'abonnement est demandé sans attendre.</summary>
    public void Heard(TimeSpan now)
    {
        lastHeard = now;
        if (Status == X32Status.Connected)
            return;
        Status = X32Status.Connected;
        nextRenew = now;
    }
}
