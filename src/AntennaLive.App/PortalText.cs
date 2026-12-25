using System.Globalization;
using System.Resources;
using AntennaLive.Core;
using AntennaLive.Integrations.Portal;

namespace AntennaLive.App;

public static class PortalText
{
    private static readonly ResourceManager Resources = new("AntennaLive.App.PortalText", typeof(PortalText).Assembly);
    public static string Title => Get(nameof(Title));
    public static string Open => Get(nameof(Open));
    public static string Intro => Get(nameof(Intro));
    public static string Address => Get(nameof(Address));
    public static string Code => Get(nameof(Code));
    public static string Pair => Get(nameof(Pair));
    public static string Dissociate => Get(nameof(Dissociate));
    public static string ConfirmDissociate => Get(nameof(ConfirmDissociate));
    public static string Station => Get(nameof(Station));
    public static string LastSync => Get(nameof(LastSync));
    public static string Never => Get(nameof(Never));
    public static string Light => Get(nameof(Light));
    public static string Off => Get(nameof(Off));
    public static string OffDetail => Get(nameof(OffDetail));
    public static string Connecting => Get(nameof(Connecting));
    public static string ConnectingDetail => Get(nameof(ConnectingDetail));
    public static string Connected => Get(nameof(Connected));
    public static string Copying => Get(nameof(Copying));
    public static string Offline => Get(nameof(Offline));
    public static string OfflineDetail => Get(nameof(OfflineDetail));
    public static string Revoked => Get(nameof(Revoked));
    public static string RevokedDetail => Get(nameof(RevokedDetail));
    public static string BadPlan => Get(nameof(BadPlan));
    public static string BadPlanDetail => Get(nameof(BadPlanDetail));
    public static string BadSound => Get(nameof(BadSound));
    public static string BadSoundDetail => Get(nameof(BadSoundDetail));
    public static string Clock => Get(nameof(Clock));
    public static string Invalid => Get(nameof(Invalid));
    public static string InvalidDetail => Get(nameof(InvalidDetail));

    public static string Fallback => Get(nameof(Fallback));
    public static string Unavailable => Get(nameof(Unavailable));
    public static string DueAt => Get(nameof(DueAt));
    public static string ExpiresAt => Get(nameof(ExpiresAt));
    public static string ScheduleColumn => Get(nameof(ScheduleColumn));
    public static string IntroColumn => Get(nameof(IntroColumn));
    public static string Locked => Get(nameof(Locked));
    public static string LoadRundown => Get(nameof(LoadRundown));
    public static string ReloadRundown => Get(nameof(ReloadRundown));
    public static string RundownChanged => Get(nameof(RundownChanged));
    public static string RundownOrphan => Get(nameof(RundownOrphan));
    public static string OrphanMark => Get(nameof(OrphanMark));
    public static string ChooseRundown => Get(nameof(ChooseRundown));
    public static string Load => Get(nameof(Load));
    public static string CancelLoad => Get(nameof(CancelLoad));
    public static string NoRundown => Get(nameof(NoRundown));
    public static string RundownLoaded => Get(nameof(RundownLoaded));
    public static string RundownReloaded => Get(nameof(RundownReloaded));
    public static string RundownFailed => Get(nameof(RundownFailed));
    public static string ConfirmReload => Get(nameof(ConfirmReload));
    public static string SoundUnavailable => Get(nameof(SoundUnavailable));
    public static string ScreenPending => Get(nameof(ScreenPending));
    public static string ScreenMissing => Get(nameof(ScreenMissing));
    public static string StrictAt => Get(nameof(StrictAt));
    public static string StartBefore => Get(nameof(StartBefore));
    public static string SendPlays => Get(nameof(SendPlays));
    public static string BadPlay => Get(nameof(BadPlay));
    public static string BadPlayDetail => Get(nameof(BadPlayDetail));

    public static string Seen => Get(nameof(Seen));
    public static string Marker => Get(nameof(Marker));
    public static string MarkerHelp => Get(nameof(MarkerHelp));
    public static string MarkerLabel => Get(nameof(MarkerLabel));
    public static string MarkerValidate => Get(nameof(MarkerValidate));
    public static string MarkerAbandon => Get(nameof(MarkerAbandon));
    public static string MarkerFailed => Get(nameof(MarkerFailed));
    public static string BadMarker => Get(nameof(BadMarker));
    public static string BadMarkerDetail => Get(nameof(BadMarkerDetail));

    internal static string Alert(PortalChange change, string label, DateTimeOffset dueAt) =>
        string.Format(CultureInfo.CurrentCulture, Get("Alert" + change), dueAt, label);

    /// <summary>Envois gardés pour une autre adresse : passages, marqueurs, ou les deux.</summary>
    internal static string Elsewhere(int plays, int markers) => string.Join(" ",
        new[]
        {
            plays > 0 ? PlaysElsewhere(plays) : null,
            markers > 0 ? string.Format(CultureInfo.CurrentCulture, Get("MarkersElsewhere"), markers) : null
        }.OfType<string>());

    internal static string Plays(PortalSnapshot portal)
    {
        string text = string.Format(CultureInfo.CurrentCulture, Get("PlaysPending"), portal.Plays.Pending);
        return portal.Plays.Rejected == 0 ? text
            : text + " · " + string.Format(CultureInfo.CurrentCulture, Get("PlaysRefused"), portal.Plays.Rejected);
    }

    internal static string PlaysElsewhere(int count) => string.Format(CultureInfo.CurrentCulture, Get("PlaysElsewhere"), count);

    internal static string Sounds(PortalSnapshot portal)
    {
        string text = string.Format(CultureInfo.CurrentCulture, Get("SoundCount"), portal.Sounds - portal.Missing, portal.Sounds);
        return portal.Rejected == 0 ? text
            : text + " · " + string.Format(CultureInfo.CurrentCulture, Get("SoundRejected"), portal.Rejected);
    }

    /// <summary>Écart serveur moins PC : négatif quand le PC avance.</summary>
    internal static string ClockGap(TimeSpan offset)
    {
        var gap = offset.Duration();
        string text = gap < TimeSpan.FromMinutes(1)
            ? $"{(int)gap.TotalSeconds} s" : $"{(int)gap.TotalMinutes} min {gap.Seconds:00} s";
        return string.Format(CultureInfo.CurrentCulture, Get(offset < TimeSpan.Zero ? "Ahead" : "Behind"), text);
    }

    public static string AirWaiting => Get(nameof(AirWaiting));
    public static string AirResumed => Get(nameof(AirResumed));
    public static string AirReleasing => Get(nameof(AirReleasing));
    public static string ReleaseIntro => Get(nameof(ReleaseIntro));
    public static string ReleaseFinish => Get(nameof(ReleaseFinish));
    public static string ReleaseStop => Get(nameof(ReleaseStop));
    public static string ReleaseCancel => Get(nameof(ReleaseCancel));
    public static string ScreenTooEarly => Get(nameof(ScreenTooEarly));
    public static string ScreenStrict => Get(nameof(ScreenStrict));

    /// <summary>Pourquoi un écran ne part pas (POR-16, POR-17).</summary>
    internal static string Refusal(AdBreakRefusal refusal, bool airTaken) =>
        Get("Refusal" + (refusal == AdBreakRefusal.NotConfirmed && !airTaken ? "NotTaken" : refusal.ToString()));

    internal static string ScreenRefused(DateTimeOffset due, string reason) =>
        string.Format(CultureInfo.CurrentCulture, Get("ScreenRefusedText"), due, reason);

    internal static string ScreenOutside(DateTimeOffset due, DateTimeOffset end) =>
        string.Format(CultureInfo.CurrentCulture, Get("ScreenOutsideText"), due, end);

    internal static string Outcome(PortalPairOutcome outcome) => Get(outcome switch
    {
        PortalPairOutcome.TooManyAttempts => "TooMany",
        _ => outcome.ToString()
    });

    private static string Get(string name) => Resources.GetString(name)!;
}
