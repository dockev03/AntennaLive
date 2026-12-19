using CommunityToolkit.Mvvm.ComponentModel;

namespace AntennaLive.App;

/// <summary>
/// Retour H24 à l'écran (AZC-12, UI.md) : pied « RETOUR H24 » du 24" avec son voyant de réception et le bouton PFL H24,
/// badge du bandeau en cas de perte. Mis à jour sur le thread de l'interface ; l'alerte ne touche jamais l'antenne.
/// </summary>
public sealed class H24ReturnPanel : ObservableObject
{
    private bool updating;

    /// <summary>Relais vers le service ; rend l'état PFL réellement appliqué.</summary>
    internal Func<bool, bool>? PflChanged { get; set; }

    public bool IsConfigured { get; private set => SetProperty(ref field, value); }
    public bool CanPfl { get; private set => SetProperty(ref field, value); }
    public string PflHelp { get; private set => SetProperty(ref field, value); } = H24ReturnText.PflHelp;
    public string StatusText { get; private set => SetProperty(ref field, value); } = H24ReturnText.Off;
    public LightState Level { get; private set => SetProperty(ref field, value); }
    public string Fader { get; private set => SetProperty(ref field, value); } = "";
    public string Alert { get; private set => SetProperty(ref field, value); } = "";
    public LightState AlertLevel { get; private set => SetProperty(ref field, value); }

    public bool IsPflOn
    {
        get;
        set
        {
            if (!SetProperty(ref field, value) || updating || PflChanged is not { } relay)
                return;
            bool applied = relay(value);
            if (applied != value)
                SetProperty(ref field, applied);
        }
    }

    internal void Apply(H24ReturnSnapshot snapshot)
    {
        updating = true;
        try { IsPflOn = snapshot.Pfl; }
        finally { updating = false; }

        IsConfigured = snapshot.IsConfigured;
        CanPfl = snapshot.CanPfl;
        PflHelp = snapshot.CanPfl ? H24ReturnText.PflHelp : H24ReturnText.PflUnavailable;
        (Level, StatusText) = snapshot.Status switch
        {
            H24ReturnStatus.Connecting => (LightState.Warning, H24ReturnText.Connecting),
            H24ReturnStatus.Receiving => (LightState.Ok, H24ReturnText.Receiving),
            H24ReturnStatus.Lost => (LightState.Error, H24ReturnText.Lost),
            H24ReturnStatus.Failed => (LightState.Error, H24ReturnText.Failed),
            _ => (LightState.Off, H24ReturnText.Off)
        };
        (AlertLevel, Alert) = snapshot.Status switch
        {
            H24ReturnStatus.Lost => (LightState.Error, H24ReturnText.AlertLost),
            H24ReturnStatus.Failed => (LightState.Error, H24ReturnText.AlertFailed),
            _ => (LightState.Off, "")
        };
        Fader = snapshot.Channel is not { } channel ? H24ReturnText.NoChannel : snapshot.Fader switch
        {
            true => string.Format(H24ReturnText.FaderRaised, channel),
            false => string.Format(H24ReturnText.FaderLow, channel),
            _ => string.Format(H24ReturnText.FaderUnknown, channel)
        };
    }
}
