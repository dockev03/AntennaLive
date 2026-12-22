using System.Globalization;
using System.Text.Json;
using AntennaLive.Core;
using AntennaLive.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AntennaLive.App;

/// <summary>Ce qui est figé au clic sur « Incident… » : l'heure, le profil et le conducteur ouvert.</summary>
public sealed record IncidentDraft(DateTimeOffset At, string Author, long? RundownId);

/// <summary>
/// Colonne régie du 24" (ADR-53) : chrono / minuteur (ANI-04), bloc-notes d'émission (ANI-05) et note du dernier titre
/// lancé sur A/B (MED-14), main courante (ANI-11). Tout vit sur le thread de l'interface : une panne d'écriture des notes se signale ici et n'a
/// aucun effet sur l'antenne. Rafraîchi par le minuteur à 30 Hz du cartoucheur.
/// </summary>
public sealed class RegieColumnModel : ObservableObject
{
    internal const string NotesKey = "regie.notes.v1";
    public const int NotesMaxLength = 20000;
    public const int MaxTimerMinutes = 180;

    /// <summary>Pause après la dernière frappe avant d'écrire les notes.</summary>
    internal static readonly TimeSpan SaveDelay = TimeSpan.FromSeconds(1);

    private readonly SettingRepository settings;
    private readonly MediaNoteRepository mediaNotes;
    private readonly TimeProvider time;
    private readonly IncidentNoteRepository? incidents;
    private readonly StudioChrono chrono;
    private long? showNotesDirtyAt;
    private long? titleNoteDirtyAt;
    private long? titleId;
    private int titleVersion;
    private Task? saving;
    private string showNotes = "";
    private string titleNote = "";
    private bool saveError;

    public RegieColumnModel(SettingRepository settings, MediaNoteRepository mediaNotes, TimeProvider time,
        IncidentNoteRepository? incidents = null)
    {
        this.incidents = incidents;
        this.settings = settings;
        this.mediaNotes = mediaNotes;
        this.time = time;
        chrono = new StudioChrono(time);
        StartPauseCommand = new RelayCommand(StartPause);
        ResetCommand = new RelayCommand(Reset);
        UseStopwatchCommand = new RelayCommand(UseStopwatch);
        PresetCommand = new RelayCommand<string>(minutes => SetTimerMinutes(int.Parse(minutes!, CultureInfo.InvariantCulture)));
        CustomTimerCommand = new RelayCommand(() => SetTimerText(CustomMinutes));
        AcknowledgeCommand = new RelayCommand(() => Acknowledge());
        Refresh();
    }

    // Régie OnAir-Desk (OAD-12, OAD-13)

    internal Action Acknowledge { get; set; } = () => { };
    public IRelayCommand AcknowledgeCommand { get; }

    public bool HasMessage { get; private set => SetProperty(ref field, value); }
    public string MessageHeader { get; private set => SetProperty(ref field, value); } = "";
    public string MessageText { get; private set => SetProperty(ref field, value); } = "";
    public bool IsUrgent { get; private set => SetProperty(ref field, value); }
    public bool CanAcknowledge { get; private set => SetProperty(ref field, value); }
    public bool ShowSeenButton { get; private set => SetProperty(ref field, value); }
    public string SeenLabel { get; private set => SetProperty(ref field, value); } = RegieText.Seen;
    public bool HasLiners { get; private set => SetProperty(ref field, value); }
    public IReadOnlyList<string> Liners { get; private set => SetProperty(ref field, value); } = [];
    public string RegieStatus { get; private set => SetProperty(ref field, value); } = "";

    private IReadOnlyList<Integrations.OnAirDesk.OnAirDeskLiner>? shownLiners;

    /// <summary>Appelé avec le cartoucheur, à 30 Hz : seules les valeurs changées sont notifiées.</summary>
    internal void ShowRegie(RegieSnapshot regie)
    {
        RegieStatus = regie.Status switch
        {
            OnAirDeskRegieStatus.Offline => RegieText.RegieOffline,
            OnAirDeskRegieStatus.Unsupported => RegieText.RegieUnsupported,
            _ => ""
        };
        if (!ReferenceEquals(shownLiners, regie.Liners))
        {
            shownLiners = regie.Liners;
            var texts = regie.Liners.Select(liner => liner.Text).ToArray();
            if (!Liners.SequenceEqual(texts))
                Liners = texts;
            HasLiners = Liners.Count > 0;
        }
        var message = regie.Message;
        HasMessage = message is not null;
        IsUrgent = message?.Urgent == true;
        MessageText = message?.Text ?? "";
        MessageHeader = message is null ? "" : Header(message);
        ShowSeenButton = message is not null && (message.Seen || regie.SeenAllowed);
        CanAcknowledge = message is { Seen: false } && regie.SeenAllowed && !regie.SeenPending;
        SeenLabel = message?.Seen == true ? RegieText.SeenDone : regie.SeenPending ? RegieText.SeenSending : RegieText.Seen;
    }

    private string Header(Integrations.OnAirDesk.OnAirDeskRegieMessage message)
    {
        string kind = message.Kind switch
        {
            "order" => RegieText.KindOrder,
            "liner" => RegieText.KindLiner,
            _ => RegieText.KindMessage
        };
        if (message.Urgent)
            kind = $"{RegieText.Urgent} · {kind}";
        string at = TimeZoneInfo.ConvertTime(message.SentAt, time.LocalTimeZone).ToString("HH:mm", CultureInfo.InvariantCulture);
        return string.IsNullOrWhiteSpace(message.ByName) ? $"{kind} · {at}" : $"{kind} · {message.ByName} · {at}";
    }

    public IRelayCommand StartPauseCommand { get; }
    public IRelayCommand ResetCommand { get; }
    public IRelayCommand UseStopwatchCommand { get; }
    public IRelayCommand<string> PresetCommand { get; }
    public IRelayCommand CustomTimerCommand { get; }

    // Chrono (ANI-04)

    public string ChronoLabel { get; private set => SetProperty(ref field, value); } = RegieText.Stopwatch;
    public string ChronoText { get; private set => SetProperty(ref field, value); } = "00:00";
    public string StartPauseLabel { get; private set => SetProperty(ref field, value); } = RegieText.Start;
    public bool IsWarning { get; private set => SetProperty(ref field, value); }
    public bool IsOverrun { get; private set => SetProperty(ref field, value); }
    public string CustomMinutes { get; set => SetProperty(ref field, value); } = "";
    public string ChronoStatus { get; private set => SetProperty(ref field, value); } = "";

    internal StudioChrono Chrono => chrono;

    public void StartPause()
    {
        if (chrono.IsRunning)
            chrono.Pause();
        else
            chrono.Start();
        Refresh();
    }

    public void Reset()
    {
        chrono.Reset();
        Refresh();
    }

    public void UseStopwatch()
    {
        chrono.UseStopwatch();
        ChronoStatus = "";
        Refresh();
    }

    public bool SetTimerMinutes(int minutes)
    {
        if (minutes is < 1 or > MaxTimerMinutes)
        {
            ChronoStatus = RegieText.TimerInvalid;
            return false;
        }
        chrono.UseTimer(TimeSpan.FromMinutes(minutes));
        ChronoStatus = "";
        Refresh();
        return true;
    }

    private void SetTimerText(string text)
    {
        if (!int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int minutes))
            ChronoStatus = RegieText.TimerInvalid;
        else
            SetTimerMinutes(minutes);
    }

    // Bloc-notes d'émission (ANI-05) : un texte unique, persistant, enregistré après une pause de frappe.

    public string ShowNotes
    {
        get => showNotes;
        set
        {
            if (SetProperty(ref showNotes, Clip(value)))
                showNotesDirtyAt = time.GetTimestamp();
        }
    }

    public bool HasSaveError => saveError;
    public string SaveStatus => HasSaveError ? RegieText.SaveFailed : "";

    /// <summary>Faux si le texte enregistré est illisible : le bloc-notes reste vide et rien n'est écrasé avant la première frappe.</summary>
    public async Task<bool> LoadAsync(CancellationToken token)
    {
        await LoadIncidentsAsync(token).ConfigureAwait(true);
        var json = await settings.GetAsync(NotesKey, token).ConfigureAwait(true);
        if (json is null)
            return true;
        try
        {
            var text = JsonSerializer.Deserialize<string>(json);
            if (text is null)
                return false;
            if (showNotesDirtyAt is null) // Une frappe déjà faite prime sur le texte lu.
                SetProperty(ref showNotes, Clip(text), nameof(ShowNotes));
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    // Note du dernier titre lancé sur A/B (MED-14)

    public string CurrentTitle { get; private set => SetProperty(ref field, value); } = RegieText.NoTitle;
    public bool HasTitle => titleId is not null;

    public string TitleNote
    {
        get => titleNote;
        set
        {
            if (titleId is not null && SetProperty(ref titleNote, Clip(value, MediaNoteRepository.MaxLength)))
                titleNoteDirtyAt = time.GetTimestamp();
        }
    }

    /// <summary>Un nouveau titre est lancé : la note modifiée du précédent est écrite d'abord, puis celle du nouveau est lue.</summary>
    public async Task SetCurrentTitleAsync(long mediaId, string title, string? artist, CancellationToken token)
    {
        if (titleId == mediaId)
            return;
        await FlushAsync(token).ConfigureAwait(true);
        int version = ++titleVersion;
        titleId = mediaId;
        OnPropertyChanged(nameof(HasTitle));
        CurrentTitle = string.IsNullOrWhiteSpace(artist) ? title : $"{artist} · {title}";
        SetTitleNoteQuietly("");
        string? note = null;
        try
        {
            note = await mediaNotes.GetAsync(mediaId, token).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            SetSaveError(true);
        }
        if (version == titleVersion)
            SetTitleNoteQuietly(note ?? "");
    }

    private void SetTitleNoteQuietly(string value)
    {
        SetProperty(ref titleNote, value, nameof(TitleNote));
        titleNoteDirtyAt = null;
    }

    // Minuteur de séquence (ANI-07) et backtiming de fin d'émission (ANI-08), poussés par le conducteur.

    public bool HasSequence { get; private set => SetProperty(ref field, value); }
    public string SequenceText { get; private set => SetProperty(ref field, value); } = "";
    public bool IsSequenceSoon { get; private set => SetProperty(ref field, value); }
    public bool IsSequenceOver { get; private set => SetProperty(ref field, value); }

    public bool HasEnd { get; private set => SetProperty(ref field, value); }
    public string EndLabel { get; private set => SetProperty(ref field, value); } = "";
    public string EndText { get; private set => SetProperty(ref field, value); } = "";
    public string BalanceText { get; private set => SetProperty(ref field, value); } = "";
    public bool IsEndSoon { get; private set => SetProperty(ref field, value); }
    public bool IsEndNow { get; private set => SetProperty(ref field, value); }
    public bool IsBalanceSoon { get; private set => SetProperty(ref field, value); }
    public bool IsBalanceNow { get; private set => SetProperty(ref field, value); }

    /// <summary>Élément en cours sur A/B ; nul quand rien ne joue ni n'est en pause. Figé en pause (la position l'est).</summary>
    public void ShowSequence(SequenceState? state)
    {
        HasSequence = state is not null;
        if (state is not { } s)
        {
            SequenceText = "";
            IsSequenceSoon = IsSequenceOver = false;
            return;
        }
        SequenceText = s.Remaining switch
        {
            null => string.Format(CultureInfo.CurrentCulture, RegieText.SequenceRunning, Format(s.Elapsed, false)),
            { } left when left < TimeSpan.Zero => "+" + Format(left.Negate(), false),
            { } left => string.Format(CultureInfo.CurrentCulture, RegieText.SequenceLeft, Format(left, true))
        };
        IsSequenceSoon = s.Level == TimingLevel.Soon;
        IsSequenceOver = s.Level == TimingLevel.Now;
    }

    /// <summary>Fin imposée du conducteur ouvert ; nulle s'il n'en a pas (le bloc est alors masqué).</summary>
    public void ShowEnd(EndBacktime? backtime)
    {
        HasEnd = backtime is not null;
        if (backtime is not { } b)
        {
            EndLabel = EndText = BalanceText = "";
            IsEndSoon = IsEndNow = IsBalanceSoon = IsBalanceNow = false;
            return;
        }
        var local = TimeZoneInfo.ConvertTime(b.EndAt, time.LocalTimeZone);
        EndLabel = string.Format(CultureInfo.CurrentCulture, RegieText.EndAt, local.ToString("HH:mm", CultureInfo.InvariantCulture));
        EndText = b.Remaining >= TimeSpan.Zero
            ? string.Format(CultureInfo.CurrentCulture, RegieText.EndLeft, Format(b.Remaining, true))
            : string.Format(CultureInfo.CurrentCulture, RegieText.EndPassed, Format(b.Remaining.Negate(), false));
        string balance = b.Balance >= TimeSpan.Zero
            ? string.Format(CultureInfo.CurrentCulture, RegieText.Fill, Format(b.Balance, false))
            : string.Format(CultureInfo.CurrentCulture, RegieText.Cut, Format(b.Balance.Negate(), false));
        BalanceText = b.CutSuffices ? $"{balance} · {RegieText.CutSuffices}" : balance;
        IsEndSoon = b.EndLevel == TimingLevel.Soon;
        IsEndNow = b.EndLevel == TimingLevel.Now;
        IsBalanceSoon = b.BalanceLevel == TimingLevel.Soon;
        IsBalanceNow = b.BalanceLevel == TimingLevel.Now;
    }

    // Main courante (ANI-11)

    private const int RecentIncidentCount = 3;

    internal Func<long?> CurrentRundown { get; set; } = () => null;
    internal Func<bool> IsRehearsing { get; set; } = () => false;
    internal Func<string> Author { get; set; } = () => AccessService.Current?.ProfileName ?? "";

    public bool HasIncidentLog => incidents is not null;
    public IReadOnlyList<string> RecentIncidents { get; private set => SetProperty(ref field, value); } = [];
    public string IncidentStatus { get; private set => SetProperty(ref field, value); } = "";

    /// <summary>L'heure est prise maintenant, pas à la validation. Nul en répétition : rien n'est alors enregistré.</summary>
    public IncidentDraft? BeginIncident()
    {
        bool rehearsing = IsRehearsing();
        IncidentStatus = rehearsing ? RegieText.IncidentRehearsal : "";
        return incidents is null || rehearsing ? null : new(time.GetUtcNow(), Author(), CurrentRundown());
    }

    /// <summary>Faux si le texte est vide ou si l'écriture échoue : la saisie reste alors à l'écran pour réessayer.</summary>
    public async Task<bool> SaveIncidentAsync(IncidentDraft draft, string text, CancellationToken token)
    {
        if (incidents is null || string.IsNullOrWhiteSpace(text))
            return false;
        try
        {
            await incidents.AddAsync(draft.At, draft.Author, draft.RundownId, Clip(text.Trim(), IncidentNoteRepository.MaxLength),
                token).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return false;
        }
        await LoadIncidentsAsync(token).ConfigureAwait(true);
        return true;
    }

    private async Task LoadIncidentsAsync(CancellationToken token)
    {
        if (incidents is null)
            return;
        try
        {
            var recent = await incidents.RecentAsync(RecentIncidentCount, token).ConfigureAwait(true);
            RecentIncidents = [.. recent.Select(note => string.Format(CultureInfo.CurrentCulture, "{0:HH:mm} · {1}",
                TimeZoneInfo.ConvertTime(note.RecordedUtc, time.LocalTimeZone), note.Text))];
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            IncidentStatus = RegieText.IncidentReadFailed;
        }
    }

    // Enregistrement différé

    /// <summary>À appeler souvent : met à jour l'affichage du chrono et lance l'écriture des notes après la pause de frappe.</summary>
    public void Refresh()
    {
        var elapsed = chrono.Elapsed;
        var shown = chrono.Mode == ChronoMode.Timer ? chrono.Remaining : elapsed;
        ChronoText = Format(shown, chrono.Mode == ChronoMode.Timer);
        ChronoLabel = chrono.Mode == ChronoMode.Timer
            ? string.Format(CultureInfo.CurrentCulture, "{0} · {1}", RegieText.Timer, Format(chrono.Target, false))
            : RegieText.Stopwatch;
        StartPauseLabel = chrono.IsRunning ? RegieText.Pause : RegieText.Start;
        IsWarning = chrono.Phase == ChronoPhase.Warning;
        IsOverrun = chrono.Phase == ChronoPhase.Overrun;

        if (saving is { IsCompleted: false })
            return;
        if (IsDue(showNotesDirtyAt) || IsDue(titleNoteDirtyAt))
            saving = SaveDirtyAsync(CancellationToken.None);
    }

    private bool IsDue(long? dirtyAt) => dirtyAt is { } at && time.GetElapsedTime(at) >= SaveDelay;

    /// <summary>Écrit tout de suite ce qui est en attente (changement de titre, fermeture).</summary>
    public async Task FlushAsync(CancellationToken token)
    {
        if (saving is { } running)
            await running.ConfigureAwait(true);
        await SaveDirtyAsync(token).ConfigureAwait(true);
    }

    private async Task SaveDirtyAsync(CancellationToken token)
    {
        try
        {
            if (showNotesDirtyAt is not null)
            {
                string text = ShowNotes;
                showNotesDirtyAt = null;
                try
                {
                    await settings.SetAsync(NotesKey, JsonSerializer.Serialize(text), token).ConfigureAwait(true);
                }
                catch
                {
                    if (ShowNotes == text)
                        showNotesDirtyAt = time.GetTimestamp(); // Nouvel essai après la pause.
                    throw;
                }
            }
            if (titleNoteDirtyAt is not null && titleId is { } id)
            {
                string text = TitleNote;
                titleNoteDirtyAt = null;
                try
                {
                    await mediaNotes.SaveAsync(id, text, token).ConfigureAwait(true);
                }
                catch
                {
                    if (titleId == id && TitleNote == text)
                        titleNoteDirtyAt = time.GetTimestamp();
                    throw;
                }
            }
            SetSaveError(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            SetSaveError(true);
        }
    }

    private void SetSaveError(bool value)
    {
        if (!SetProperty(ref saveError, value, nameof(HasSaveError)))
            return;
        OnPropertyChanged(nameof(SaveStatus));
    }

    private static string Clip(string? value, int max = NotesMaxLength) =>
        value is null ? "" : value.Length > max ? value[..max] : value;

    private static string Format(TimeSpan span, bool signed)
    {
        bool negative = signed && span < TimeSpan.Zero;
        var abs = negative ? span.Negate() : span;
        // Le minuteur arrondit vers le haut : « 00:01 » reste affiché jusqu'à la dernière seconde entière.
        long seconds = signed && !negative ? (long)Math.Ceiling(abs.TotalSeconds) : (long)abs.TotalSeconds;
        string body = seconds >= 3600
            ? string.Format(CultureInfo.InvariantCulture, "{0}:{1:00}:{2:00}", seconds / 3600, seconds / 60 % 60, seconds % 60)
            : string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}", seconds / 60, seconds % 60);
        return negative ? "-" + body : body;
    }
}
