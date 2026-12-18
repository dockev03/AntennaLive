using System.Globalization;
using AntennaLive.Integrations.AzuraCast;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AntennaLive.App;

/// <summary>
/// Affichage AzuraCast partagé par les fenêtres (UI.md) : pied « H24 AZURACAST » du 24" (AZC-02) et, dans le bandeau,
/// l'armement « Direct attendu » et l'alerte de prise d'antenne (AZC-06). Mis à jour sur le thread de l'interface.
/// </summary>
public sealed class AzuraCastPanel : ObservableObject
{
    private bool updating;

    /// <summary>Relais vers le service : armement par l'opérateur.</summary>
    internal Action<bool>? ExpectedChanged { get; set; }

    public bool IsActive { get; private set => SetProperty(ref field, value); }
    public string Header { get; private set => SetProperty(ref field, value); } = "";
    public string Current { get; private set => SetProperty(ref field, value); } = "";
    public string Next { get; private set => SetProperty(ref field, value); } = "";
    public string Listeners { get; private set => SetProperty(ref field, value); } = "";
    public bool IsStale { get; private set => SetProperty(ref field, value); }
    public string Stale { get; private set => SetProperty(ref field, value); } = "";
    public string LiveAlert { get; private set => SetProperty(ref field, value); } = "";
    public LightState LiveAlertLevel { get; private set => SetProperty(ref field, value); }

    public bool LiveExpected
    {
        get;
        set
        {
            if (SetProperty(ref field, value) && !updating)
                ExpectedChanged?.Invoke(value);
        }
    }

    internal void Apply(AzuraCastSnapshot snapshot, TimeZoneInfo zone)
    {
        updating = true;
        try { LiveExpected = snapshot.LiveExpected; }
        finally { updating = false; }

        IsActive = snapshot.Status is not AzuraCastStatus.Disabled;
        Header = string.Format(AzuraCastText.Footer, StatusText(snapshot));
        var playing = snapshot.NowPlaying;
        Current = string.Format(AzuraCastText.Current, Song(playing?.Current));
        Next = string.Format(AzuraCastText.Next, Song(playing?.Next));
        Listeners = playing?.Listeners is { } count
            ? string.Format(CultureInfo.CurrentCulture, AzuraCastText.Listeners, count) : AzuraCastText.ListenersUnknown;
        IsStale = playing is not null && snapshot.Status != AzuraCastStatus.Online;
        Stale = snapshot.Received is { } received
            ? string.Format(AzuraCastText.Stale, TimeZoneInfo.ConvertTime(received, zone).ToString("HH:mm:ss", CultureInfo.InvariantCulture))
            : "";
        (LiveAlertLevel, LiveAlert) = snapshot.Live switch
        {
            LiveCheck.Waiting => (LightState.Warning, AzuraCastText.LiveWaiting),
            LiveCheck.Live => (LightState.Ok, AzuraCastText.LiveReceived),
            LiveCheck.Missing => (LightState.Error, AzuraCastText.LiveMissing),
            LiveCheck.Unverified => (LightState.Error, AzuraCastText.LiveUnverified),
            _ => (LightState.Off, "")
        };
    }

    /// <summary>Texte d'état du voyant AZURACAST du bandeau, avec son niveau et son détail.</summary>
    internal static (LightState Light, string Text, string Detail) Light(AzuraCastSnapshot snapshot) => snapshot.Status switch
    {
        AzuraCastStatus.Online => (LightState.Ok,
            snapshot.NowPlaying?.IsLive == true ? AzuraCastText.OnlineLive : AzuraCastText.OnlineH24, AzuraCastText.OnlineDetail),
        AzuraCastStatus.Connecting => (LightState.Warning, IntegrationText.Connecting, AzuraCastText.ConnectingDetail),
        AzuraCastStatus.Degraded => (LightState.Error, AzuraCastText.Degraded, AzuraCastText.DegradedDetail),
        AzuraCastStatus.Unauthorized => (LightState.Error, AzuraCastText.Unauthorized, AzuraCastText.UnauthorizedDetail),
        AzuraCastStatus.StationNotFound => (LightState.Error, AzuraCastText.StationNotFound, AzuraCastText.StationNotFoundDetail),
        AzuraCastStatus.NotConfigured => (LightState.Warning, AzuraCastText.NotConfigured, AzuraCastText.NotConfiguredDetail),
        AzuraCastStatus.InvalidSettings => (LightState.Error, IntegrationText.InvalidSettings, IntegrationText.LoadError),
        _ => (LightState.Off, IntegrationText.Standalone, IntegrationText.StandaloneDetail)
    };

    private static string StatusText(AzuraCastSnapshot snapshot) => Light(snapshot).Text;

    private static string Song(AzuraCastSong? song) => song switch
    {
        null => AzuraCastText.Unknown,
        { Artist.Length: 0 } => song.Title,
        { Title.Length: 0 } => song.Artist,
        _ => string.Format(AzuraCastText.Song, song.Artist, song.Title)
    };
}
