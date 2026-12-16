using AntennaLive.Integrations.X32;

namespace AntennaLive.App;

/// <summary>
/// État des 32 tranches de la console (X32-02, X32-04), tenu à jour hors du thread UI. Inconnu à la connexion et après
/// une panne, jusqu'à ce que la console donne ses positions : cette première lecture n'est jamais un geste.
/// </summary>
public sealed class X32Channels : IDisposable
{
    private static readonly TimeSpan ConfirmRetry = TimeSpan.FromMilliseconds(10);

    private readonly IX32Console console;
    private readonly X32Preferences preferences;
    private readonly TimeProvider clock;
    private readonly ITimer confirmation;
    private readonly Lock gate = new();
    private readonly X32FaderState[] faders = new X32FaderState[X32ChannelValue.ChannelCount];
    private readonly bool?[] switches = new bool?[X32ChannelValue.ChannelCount];
    private readonly bool[] links = new bool[X32ChannelValue.ChannelCount / 2];
    private int threshold;

    public X32Channels(IX32Console console, X32Preferences preferences, TimeProvider clock)
    {
        this.console = console;
        this.preferences = preferences;
        this.clock = clock;
        threshold = preferences.ThresholdPercent;
        confirmation = clock.CreateTimer(_ => ConfirmLowered(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        Forget();
        console.Synchronizing += Reset;
        console.ValueReceived += Receive;
        preferences.ChannelsChanged += ApplyPreferences;
    }

    /// <summary>
    /// Geste franchissant le seuil. Levé sous le verrou, pour que montées et descentes arrivent dans l'ordre :
    /// le traitement se limite à une commande au moteur.
    /// </summary>
    internal event Action<int, bool>? FaderMoved;

    /// <summary>Un état lisible ici a changé. Levé hors du thread UI et hors du verrou.</summary>
    public event Action? Changed;

    /// <summary>Null tant que la position est inconnue.</summary>
    public bool? IsRaised(int channel) { lock (gate) return faders[channel - 1].IsRaised; }

    /// <summary>Null tant que la touche ON est inconnue.</summary>
    public bool? IsOn(int channel) { lock (gate) return switches[channel - 1]; }

    /// <summary>
    /// Tranche impaire de la même paire stéréo quand celle-ci pilote déjà un lecteur : un seul geste lancerait les deux,
    /// seule l'impaire est donc écoutée. Null si la tranche reste utilisable.
    /// </summary>
    public int? IgnoredFor(int channel)
    {
        lock (gate)
            return channel % 2 == 0 && links[(channel - 1) / 2] && preferences.Channels.PlayerOf(channel - 1) is not null
                ? channel - 1 : null;
    }

    private TimeSpan Elapsed => clock.GetElapsedTime(0);

    private void Forget()
    {
        for (int i = 0; i < faders.Length; i++)
            faders[i] = new X32FaderState();
        Array.Clear(switches);
        Array.Clear(links);
    }

    private void Reset()
    {
        lock (gate)
            Forget();
        Changed?.Invoke();
    }

    private void Receive(X32ChannelValue value)
    {
        bool changed;
        lock (gate)
        {
            int index = value.Channel - 1;
            bool flag = value.Level != 0;
            switch (value.Parameter)
            {
                case X32Parameter.Fader:
                    var fader = faders[index];
                    bool? before = fader.IsRaised;
                    bool lowering = fader.IsLowering;
                    if (fader.Update(value.Level, threshold, Elapsed) == X32FaderMove.Raised)
                        FaderMoved?.Invoke(value.Channel, true);
                    if (fader.IsLowering && !lowering)
                        confirmation.Change(X32FaderState.LowerDelay, Timeout.InfiniteTimeSpan);
                    changed = before != fader.IsRaised;
                    break;
                case X32Parameter.On:
                    changed = switches[index] != flag;
                    switches[index] = flag;
                    break;
                default:
                    changed = links[index / 2] != flag;
                    links[index / 2] = flag;
                    break;
            }
        }
        if (changed)
            Changed?.Invoke();
    }

    private void ConfirmLowered()
    {
        bool changed = false;
        lock (gate)
        {
            bool pending = false;
            for (int i = 0; i < faders.Length; i++)
            {
                if (faders[i].Confirm(Elapsed) == X32FaderMove.Lowered)
                {
                    changed = true;
                    FaderMoved?.Invoke(i + 1, false);
                }
                pending |= faders[i].IsLowering;
            }
            if (pending)
                confirmation.Change(ConfirmRetry, Timeout.InfiniteTimeSpan);
        }
        if (changed)
            Changed?.Invoke();
    }

    private void ApplyPreferences()
    {
        lock (gate)
        {
            // Les réglages sont aussi relus sans changement : une descente en cours de confirmation doit y survivre.
            if (threshold != preferences.ThresholdPercent)
            {
                threshold = preferences.ThresholdPercent;
                foreach (var fader in faders)
                    fader.Rebase(threshold);
            }
        }
        Changed?.Invoke();
    }

    public void Dispose()
    {
        console.Synchronizing -= Reset;
        console.ValueReceived -= Receive;
        preferences.ChannelsChanged -= ApplyPreferences;
        confirmation.Dispose();
    }
}
