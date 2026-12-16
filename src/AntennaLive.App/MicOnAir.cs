using AntennaLive.Integrations.X32;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AntennaLive.App;

public enum MicState
{
    /// <summary>X32 désactivée ou aucune tranche micro choisie.</summary>
    Unused,
    /// <summary>Console injoignable ou positions pas encore reçues. Ne jamais l'afficher comme un micro fermé.</summary>
    Unknown,
    Closed,
    Open
}

/// <summary>
/// Voyant ON AIR micro (X32-04) : ouvert dès qu'une tranche micro est ON, fader levé. Le compteur va du premier micro
/// ouvert au dernier fermé, puis repart de zéro.
/// </summary>
public sealed class MicOnAir : ObservableObject, IDisposable
{
    private readonly IX32Console console;
    private readonly X32Channels channels;
    private readonly X32Preferences preferences;
    private readonly TimeProvider clock;
    private readonly Lock gate = new();
    private MicState state;
    private long openedAt;
    private string shown = "";

    public MicOnAir(IX32Console console, X32Channels channels, X32Preferences preferences, TimeProvider clock)
    {
        this.console = console;
        this.channels = channels;
        this.preferences = preferences;
        this.clock = clock;
        console.StateChanged += Update;
        channels.Changed += Update; // Couvre aussi les réglages, relayés par X32Channels.
        Update();
    }

    public MicState State { get { lock (gate) return state; } }

    /// <summary>Durée de la prise de parole en cours, zéro micro fermé.</summary>
    public TimeSpan Elapsed
    {
        get { lock (gate) return state == MicState.Open ? clock.GetElapsedTime(openedAt) : TimeSpan.Zero; }
    }

    public string Text
    {
        get
        {
            var elapsed = Elapsed;
            return State switch
            {
                MicState.Open => string.Format(X32Text.MicOpen, (int)elapsed.TotalMinutes, elapsed.Seconds),
                MicState.Closed => X32Text.MicClosed,
                MicState.Unknown => X32Text.MicUnknown,
                _ => ""
            };
        }
    }

    /// <summary>Appelé par les vues, sur le thread UI, pour faire avancer le compteur.</summary>
    public void Refresh()
    {
        string text = Text;
        if (text == shown)
            return;
        shown = text;
        OnPropertyChanged(nameof(Text));
    }

    private void Update()
    {
        lock (gate)
        {
            var next = Resolve();
            if (next == state)
                return;
            state = next;
            if (next == MicState.Open)
                openedAt = clock.GetTimestamp();
        }
        OnPropertyChanged(string.Empty); // WPF ramène ces notifications sur son thread.
    }

    private MicState Resolve()
    {
        var status = console.State.Status;
        var mics = preferences.Microphones;
        if (status == X32Status.Disabled || mics.Count == 0)
            return MicState.Unused;
        if (status != X32Status.Connected)
            return MicState.Unknown;
        bool unknown = false;
        foreach (int channel in mics)
        {
            bool? on = channels.IsOn(channel);
            bool? raised = channels.IsRaised(channel);
            if (on == true && raised == true)
                return MicState.Open;
            unknown |= on != false && raised != false;
        }
        return unknown ? MicState.Unknown : MicState.Closed;
    }

    public void Dispose()
    {
        console.StateChanged -= Update;
        channels.Changed -= Update;
    }
}
