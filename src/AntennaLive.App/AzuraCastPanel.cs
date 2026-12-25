using System.Globalization;
using AntennaLive.Integrations.AzuraCast;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AntennaLive.App;

/// <summary>
/// Affichage AzuraCast partagé par les fenêtres (UI.md) : pied « H24 AZURACAST » du 24" (AZC-02) et, dans le bandeau,
/// la prise et le rendu d'antenne (AZC-05), l'alerte de prise d'antenne (AZC-06) et le badge des métadonnées du direct
/// (AZC-04). Pied : heure de reprise du H24 (« REPREND À », AZC-05). Mis à jour sur le thread de l'interface.
/// </summary>
public sealed class AzuraCastPanel : ObservableObject
{
    private bool updating;

    public AzuraCastPanel() => ToggleAirCommand = new RelayCommand(ToggleAir);

    /// <summary>Relais vers le service : prise (vrai) ou rendu (faux) d'antenne par l'opérateur.</summary>
    internal Action<bool>? ExpectedChanged { get; set; }

    /// <summary>Confirmation du rendu d'antenne (boîte de dialogue) ; sans elle, le rendu est immédiat.</summary>
    internal Func<bool>? ConfirmRelease { get; set; }

    /// <summary>Refus de la prise d'antenne (répétition en cours) : renvoie le message à montrer, nul si elle est permise.</summary>
    internal Func<string?>? TakeRefusal { get; set; }

    /// <summary>Affiche le refus de prise d'antenne.</summary>
    internal Action<string>? ShowRefusal { get; set; }

    /// <summary>Bouton PRENDRE L'ANTENNE / RENDRE L'ANTENNE du bandeau.</summary>
    public IRelayCommand ToggleAirCommand { get; }

    /// <summary>Portail associé : la prise d'antenne lui dit à qui sont les écrans publicitaires (POR-16).</summary>
    public bool IsPortalPaired { get; internal set => SetProperty(ref field, value); }

    public bool OnAirDeskEnabled { get; internal set => SetProperty(ref field, value); }

    public bool IsActive { get; private set => SetProperty(ref field, value); }
    public string Header { get; private set => SetProperty(ref field, value); } = "";
    public string Current { get; private set => SetProperty(ref field, value); } = "";
    public string Next { get; private set => SetProperty(ref field, value); } = "";
    public string Listeners { get; private set => SetProperty(ref field, value); } = "";
    public bool IsStale { get; private set => SetProperty(ref field, value); }
    public string Stale { get; private set => SetProperty(ref field, value); } = "";
    public string LiveAlert { get; private set => SetProperty(ref field, value); } = "";
    public LightState LiveAlertLevel { get; private set => SetProperty(ref field, value); }
    public string AirLabel { get; private set => SetProperty(ref field, value); } = AzuraCastText.AirTake;
    public string Resume { get; private set => SetProperty(ref field, value); } = "";
    public bool IsResumeStale { get; private set => SetProperty(ref field, value); }
    /// <summary>Grille H24 au pied (AZC-11) : créneaux en cours et suivant, ou « indisponible ».</summary>
    public string Grid { get; private set => SetProperty(ref field, value); } = "";
    public bool IsGridStale { get; private set => SetProperty(ref field, value); }
    /// <summary>Note de la fenêtre de la grille : heure de la dernière lecture, ou grille indisponible.</summary>
    public string GridNote { get; private set => SetProperty(ref field, value); } = "";
    public IReadOnlyList<H24GridRow> GridRows { get; private set => SetProperty(ref field, value); } = [];

    public string MetadataAlert { get; private set => SetProperty(ref field, value); } = "";
    public LightState MetadataAlertLevel { get; private set => SetProperty(ref field, value); }

    public bool LiveExpected
    {
        get;
        set
        {
            if (!SetProperty(ref field, value))
                return;
            AirLabel = value ? AzuraCastText.AirRelease : AzuraCastText.AirTake;
            if (!updating)
                ExpectedChanged?.Invoke(value);
        }
    }

    internal void Apply(AzuraCastSnapshot snapshot, TimeZoneInfo zone)
    {
        updating = true;
        try { LiveExpected = snapshot.LiveExpected; }
        finally { updating = false; }

        IsActive = snapshot.Status is not AzuraCastStatus.Disabled;
        Resume = snapshot.ResumeAt is { } resume
            ? string.Format(AzuraCastText.ResumeAt, TimeZoneInfo.ConvertTime(resume, zone).ToString("HH:mm", CultureInfo.InvariantCulture))
            : snapshot.LiveExpected && IsActive ? AzuraCastText.ResumeUnknown : "";
        IsResumeStale = snapshot.ResumeStale;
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
        var rows = H24Grid.Rows(snapshot.Schedule, snapshot.ScheduleMinute ?? default, zone);
        if (!rows.SequenceEqual(GridRows))
            GridRows = rows;
        Grid = H24Grid.Summary(snapshot.Schedule is null ? null : rows, snapshot.ScheduleStale);
        IsGridStale = snapshot.ScheduleStale;
        GridNote = snapshot.ScheduleReceived is { } read
            ? string.Format(snapshot.ScheduleStale ? AzuraCastText.GridStale : AzuraCastText.GridRead,
                TimeZoneInfo.ConvertTime(read, zone).ToString("HH:mm", CultureInfo.InvariantCulture))
            : snapshot.ScheduleStale ? AzuraCastText.GridUnavailable : AzuraCastText.GridPending;
        (LiveAlertLevel, LiveAlert) = snapshot.Live switch
        {
            LiveCheck.Waiting => (LightState.Warning, AzuraCastText.LiveWaiting),
            LiveCheck.Live => (LightState.Ok, AzuraCastText.LiveReceived),
            LiveCheck.Missing => (LightState.Error, AzuraCastText.LiveMissing),
            LiveCheck.Unverified => (LightState.Error, AzuraCastText.LiveUnverified),
            _ => (LightState.Off, "")
        };
    }

    /// <summary>Badge MÉTADONNÉES du bandeau : rien tant que l'envoi se passe bien.</summary>
    internal void ApplyMetadata(LiveMetadataStatus status) =>
        (MetadataAlertLevel, MetadataAlert) = status switch
        {
            LiveMetadataStatus.Failed => (LightState.Error, AzuraCastText.MetadataFailed),
            LiveMetadataStatus.Refused => (LightState.Error, AzuraCastText.MetadataRefused),
            LiveMetadataStatus.NotConfigured => (LightState.Warning, AzuraCastText.MetadataNotConfigured),
            LiveMetadataStatus.NotTakenUp => (LightState.Warning, AzuraCastText.MetadataNotTakenUp),
            _ => (LightState.Off, "")
        };

    private void ToggleAir()
    {
        if (!LiveExpected && TakeRefusal?.Invoke() is { } refusal)
        {
            ShowRefusal?.Invoke(refusal);
            return;
        }
        if (LiveExpected && ConfirmRelease is { } confirm && !confirm())
            return;
        LiveExpected = !LiveExpected;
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
