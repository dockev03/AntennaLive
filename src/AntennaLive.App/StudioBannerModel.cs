using AntennaLive.Audio;
using AntennaLive.Integrations.X32;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AntennaLive.App;

/// <summary>
/// Contexte du bandeau supérieur commun aux trois écrans (UI.md) : identité de la station (PER-03), mode, voyants d'état,
/// ON AIR et compteur de parole (ANI-02), horloge (ANI-01), bouton panique (ANI-03). Une seule instance, partagée par les fenêtres.
/// Une intégration en panne ou absente se voit au voyant et n'a jamais d'effet sur l'antenne.
/// </summary>
public sealed class StudioBannerModel : ObservableObject
{
    private readonly X32StatusViewModel? x32;
    private string rundownModeText = "";
    private bool isDegraded;

    public StudioBannerModel(StudioClock clock, MicOnAir? mic, PanicService panic, PanicHold hold,
        StationIdentity? station = null, X32StatusViewModel? x32 = null)
    {
        Clock = clock;
        Mic = mic;
        Panic = panic;
        Hold = hold;
        Station = station ?? StationIdentity.Default("");
        Audio.Set(LightState.Off, BannerText.AudioStopped, BannerText.AudioStoppedDetail);
        SetIntegrations(AzuraCastSnapshot.Off, OnAirDeskStatus.Disabled);
        SetSilence(ProgramSilence.Off, false);
        SetRemote(RemoteStatus.Disabled);
        SetHealth(RemoteStatus.Disabled);
        SetPortal(new PortalSnapshot());
        Lights = [Audio, X32, AzuraCast, OnAirDesk, Silence, Remote, Health, Portal];
        this.x32 = x32;
        RefreshX32();
        if (x32 is not null)
            x32.PropertyChanged += (_, _) => RefreshX32();
    }

    public StudioClock Clock { get; }
    public MicOnAir? Mic { get; }
    public PanicService Panic { get; }
    public PanicHold Hold { get; }
    public StationIdentity Station { get; }
    public FixedTimeView FixedTime { get; } = new();
    public PortalNotices Notices { get; } = new();
    public RehearsalState Rehearsal { get; } = new();

    public string RundownDrift { get; private set => SetProperty(ref field, value); } = BannerText.RundownDriftPending;
    public RundownAlertLevel RundownDriftLevel { get; private set => SetProperty(ref field, value); }

    internal void SetRundownDrift(TimeSpan? drift)
    {
        RundownDriftLevel = drift is { } gap ? FixedTimeView.DriftAlert(gap) : RundownAlertLevel.None;
        RundownDrift = drift is { } value
            ? string.Format(BannerText.RundownDrift, FormatDrift(value)) : BannerText.RundownDriftPending;

        static string FormatDrift(TimeSpan value)
        {
            string duration = RundownRow.FormatDuration(value.Duration());
            return value.Duration() < TimeSpan.FromSeconds(1) ? duration
                : string.Format(value > TimeSpan.Zero ? BannerText.RundownDriftLate : BannerText.RundownDriftAhead, duration);
        }
    }

    public StatusLight Audio { get; } = new("audio", BannerText.AudioLabel);
    public StatusLight X32 { get; } = new("x32", BannerText.X32Label);
    public StatusLight AzuraCast { get; } = new("azuracast", BannerText.AzuraCastLabel);
    public StatusLight OnAirDesk { get; } = new("onairdesk", BannerText.OnAirDeskLabel);
    public StatusLight Silence { get; } = new("silence", SilenceText.Label);
    public StatusLight Remote { get; } = new("remote", RemoteText.Light);
    public StatusLight Health { get; } = new("health", HealthText.Light);
    public StatusLight Portal { get; } = new("portal", PortalText.Light);
    public IReadOnlyList<StatusLight> Lights { get; }

    internal void SetPortal(PortalSnapshot portal)
    {
        var (light, label, detail) = PortalLight(portal);
        Portal.Set(light, label, detail);
    }

    /// <summary>Une horloge fausse passe devant tout le reste : les passages seraient mal datés sans que rien ne le montre.</summary>
    internal static (LightState Light, string Label, string Detail) PortalLight(PortalSnapshot portal) => portal switch
    {
        { Status: PortalStatus.NotPaired } => (LightState.Off, PortalText.Off, PortalText.OffDetail),
        { Status: PortalStatus.InvalidSettings } => (LightState.Error, PortalText.Invalid, PortalText.InvalidDetail),
        { Status: PortalStatus.Revoked } => (LightState.Error, PortalText.Revoked, PortalText.RevokedDetail),
        { Drift: ClockDrift.Alert } => (LightState.Error, PortalText.Clock, PortalText.ClockGap(portal.ClockOffset!.Value)),
        { Status: PortalStatus.Offline } => (LightState.Error, PortalText.Offline, PortalText.OfflineDetail),
        { Status: PortalStatus.InvalidPlan } => (LightState.Error, PortalText.BadPlan, PortalText.BadPlanDetail),
        { Rejected: > 0 } => (LightState.Error, PortalText.BadSound, PortalText.BadSoundDetail),
        { Drift: ClockDrift.Warning } => (LightState.Warning, PortalText.Clock, PortalText.ClockGap(portal.ClockOffset!.Value)),
        { PlayRefused: true } => (LightState.Warning, PortalText.BadPlay, PortalText.BadPlayDetail),
        { MarkerRefused: true } => (LightState.Warning, PortalText.BadMarker, PortalText.BadMarkerDetail),
        { Status: PortalStatus.Connecting } => (LightState.Warning, PortalText.Connecting, PortalText.ConnectingDetail),
        { Missing: > 0 } => (LightState.Warning, PortalText.Copying, PortalText.Sounds(portal)),
        _ => (LightState.Ok, PortalText.Connected, PortalText.Sounds(portal))
    };

    internal void SetRemote(RemoteStatus status)
    {
        var (light, label, detail) = RemoteLight(status);
        Remote.Set(light, label, detail);
    }

    internal static (LightState Light, string Label, string Detail) RemoteLight(RemoteStatus status) => status switch
    {
        RemoteStatus.Listening => (LightState.Ok, RemoteText.On, RemoteText.OnDetail),
        RemoteStatus.Starting => (LightState.Warning, RemoteText.Starting, RemoteText.StartingDetail),
        RemoteStatus.PortBusy => (LightState.Error, RemoteText.PortBusy, RemoteText.PortBusyDetail),
        RemoteStatus.Failed => (LightState.Error, RemoteText.Failed, RemoteText.FailedDetail),
        RemoteStatus.InvalidSettings => (LightState.Error, RemoteText.Invalid, RemoteText.InvalidDetail),
        _ => (LightState.Off, RemoteText.Off, RemoteText.OffDetail)
    };

    internal void SetHealth(RemoteStatus status)
    {
        var (light, label, detail) = HealthLight(status);
        Health.Set(light, label, detail);
    }

    internal static (LightState Light, string Label, string Detail) HealthLight(RemoteStatus status) => status switch
    {
        RemoteStatus.Listening => (LightState.Ok, HealthText.On, HealthText.OnDetail),
        RemoteStatus.Starting => (LightState.Warning, HealthText.Starting, HealthText.StartingDetail),
        RemoteStatus.PortBusy => (LightState.Error, HealthText.PortBusy, HealthText.PortBusyDetail),
        RemoteStatus.Failed => (LightState.Error, HealthText.Failed, HealthText.FailedDetail),
        RemoteStatus.InvalidSettings => (LightState.Error, HealthText.Invalid, HealthText.InvalidDetail),
        _ => (LightState.Off, HealthText.Off, HealthText.OffDetail)
    };

    internal void SetSilence(ProgramSilence state, bool automaticBackup)
    {
        var (light, label, detail) = state switch
        {
            ProgramSilence.Off => (LightState.Off, SilenceText.Off, SilenceText.OffDetail),
            ProgramSilence.Unavailable => (LightState.Warning, SilenceText.Unavailable, SilenceText.UnavailableDetail),
            _ when automaticBackup || state == ProgramSilence.Detected => (LightState.Error, SilenceText.Detected, SilenceText.DetectedDetail),
            ProgramSilence.WaitingForSignal => (LightState.Warning, SilenceText.Waiting, SilenceText.WaitingDetail),
            _ => (LightState.Ok, SilenceText.Monitoring, SilenceText.MonitoringDetail)
        };
        if (Silence.State != light || Silence.StateText != label)
            Silence.Set(light, label, detail);
    }

    /// <summary>Mode du conducteur, déjà mis en forme (« MODE AUTO »).</summary>
    public string RundownModeText { get => rundownModeText; private set => SetProperty(ref rundownModeText, value); }

    /// <summary>Vrai quand le mixage interne remplace la X-USB demandée : le studio fonctionne, mais en mode dégradé.</summary>
    public bool IsDegraded { get => isDegraded; private set => SetProperty(ref isDegraded, value); }

    public void SetRundownMode(string localizedMode) =>
        RundownModeText = string.Format(BannerText.Mode, localizedMode.ToUpperInvariant());

    /// <summary>Now Playing H24 et contrôle de prise d'antenne (AZC-02, AZC-06), affichés dans le bandeau et au pied du 24".</summary>
    public AzuraCastPanel AzuraCastPanel { get; } = new();

    /// <summary>Retour H24 (AZC-12) : badge du bandeau et pied du 24".</summary>
    public H24ReturnPanel H24ReturnPanel { get; } = new();

    internal void SetIntegrations(AzuraCastSnapshot azuraCast, OnAirDeskStatus status, TimeZoneInfo? zone = null,
        LiveMetadataStatus metadata = LiveMetadataStatus.Off)
    {
        AzuraCastPanel.ApplyMetadata(metadata);
        var (azuraLight, azuraText, azuraDetail) = AzuraCastPanel.Light(azuraCast);
        AzuraCast.Set(azuraLight, azuraText, azuraDetail);
        AzuraCastPanel.Apply(azuraCast, zone ?? TimeZoneInfo.Local);
        var (light, label, detail) = status switch
        {
            OnAirDeskStatus.Connected => (LightState.Ok, IntegrationText.Connected, IntegrationText.ConnectedDetail),
            OnAirDeskStatus.Connecting => (LightState.Warning, IntegrationText.Connecting, IntegrationText.ConnectingDetail),
            OnAirDeskStatus.Offline => (LightState.Error, IntegrationText.Offline, IntegrationText.OfflineDetail),
            OnAirDeskStatus.Pending => (LightState.Off, IntegrationText.Pending, IntegrationText.OnAirDeskPending),
            OnAirDeskStatus.InvalidSettings => (LightState.Error, IntegrationText.InvalidSettings, IntegrationText.LoadError),
            _ => (LightState.Off, IntegrationText.Disabled, IntegrationText.DisabledDetail)
        };
        OnAirDesk.Set(light, label, detail);
    }

    public void SetAudio(OutputMode mode, bool fallback = false)
    {
        bool degraded = fallback && mode == OutputMode.Mix;
        switch (mode)
        {
            case OutputMode.XUsb:
                Audio.Set(LightState.Ok, BannerText.AudioXUsb, BannerText.AudioXUsbDetail);
                break;
            case OutputMode.Mix:
                Audio.Set(degraded ? LightState.Warning : LightState.Ok, BannerText.AudioMix,
                    degraded ? BannerText.DegradedHelp : BannerText.AudioMixDetail);
                break;
            default:
                Audio.Set(LightState.Off, BannerText.AudioStopped, BannerText.AudioStoppedDetail);
                break;
        }
        IsDegraded = degraded;
    }

    private void RefreshX32()
    {
        if (x32 is null)
        {
            X32.Set(LightState.Off, BannerText.X32Disabled, "");
            return;
        }
        var (state, text) = x32.Status switch
        {
            X32Status.Connected => (LightState.Ok, BannerText.X32Connected),
            X32Status.Searching => (LightState.Warning, BannerText.X32Searching),
            X32Status.Offline => (LightState.Error, BannerText.X32Offline),
            _ => (LightState.Off, BannerText.X32Disabled)
        };
        X32.Set(state, text, x32.Detail);
    }
}
