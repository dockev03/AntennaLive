using System.Globalization;
using System.IO;
using AntennaLive.Audio;
using AntennaLive.Core;
using AntennaLive.Data;
using AntennaLive.Library;
using CommunityToolkit.Mvvm.ComponentModel;
using Serilog;

namespace AntennaLive.App;

/// <summary>Largeur de la fenêtre de réécoute.</summary>
public sealed record AirReplaySpan(TimeSpan Value, string Label);

/// <summary>Où réécouter : le tampon local ou l'archive du portail (ANI-14).</summary>
public sealed record AirReplaySource(IAirSource Source, string Label, bool IsArchive);

/// <summary>
/// Réécoute antenne (ANI-13) : un passage de la source affiché sur la forme d'onde, un début et une fin choisis, une
/// pré-écoute, puis l'envoi dans la première cartouche libre, sans la lancer. La sélection est gardée en heure réelle :
/// elle survit à l'actualisation et au déplacement.
/// </summary>
public sealed class AirReplayViewModel : ObservableObject
{
    internal static readonly TimeSpan MaximumExtract = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan MinimumExtract = TimeSpan.FromMilliseconds(100);

    private static readonly CultureInfo French = CultureInfo.GetCultureInfo("fr-FR");

    private readonly IClock clock;
    private IAirSource source;
    private readonly CategoryRepository categories;
    private readonly MediaImporter importer;
    private readonly MediaRepository media;
    private readonly string folder;
    private readonly string previewFolder;
    private CancellationTokenSource? loading;
    private DateTime? end; // nul : la fenêtre suit le son le plus récent
    private DateTime? selectionStart;
    private DateTime? selectionEnd;
    private TimeSpan? listeningFrom;

    public AirReplayViewModel(IAirSource source, CategoryRepository categories, MediaImporter importer,
        MediaRepository media, string folder, string previewFolder, IClock clock, IAirSource? archive = null)
    {
        this.clock = clock;
        List<AirReplaySource> sources = [new(source, AirReplayText.SourceLocal, false)];
        if (archive is not null)
            sources.Add(new(archive, AirReplayText.SourcePortal, true));
        Sources = sources;
        SelectedSource = sources[0];
        this.source = source;
        this.categories = categories;
        this.importer = importer;
        this.media = media;
        this.folder = folder;
        this.previewFolder = previewFolder;
        Spans = [.. new[] { 5, 15, 60 }.Select(minutes => new AirReplaySpan(TimeSpan.FromMinutes(minutes),
            string.Format(CultureInfo.CurrentCulture, AirReplayText.Span, minutes)))];
        SelectedSpan = Spans[1];
    }

    public IReadOnlyList<AirReplaySource> Sources { get; }
    public bool HasArchive => Sources.Count > 1;

    /// <summary>
    /// Changer de source revient au son le plus récent et oublie la sélection : les heures du portail retardent de
    /// quelques secondes sur le tampon local.
    /// </summary>
    public AirReplaySource SelectedSource
    {
        get;
        set
        {
            if (value is null)
                return;
            bool first = field is null;
            if (!SetProperty(ref field, value) || first)
                return;
            source = value.Source;
            end = null;
            selectionStart = selectionEnd = null;
            Status = "";
            Note = value.IsArchive ? AirReplayText.ArchiveNote : "";
            Show(null);
            SelectionChanged?.Invoke();
            Loaded = LoadAsync();
        }
    }

    public string Note { get; private set => SetProperty(ref field, value); } = "";

    /// <summary>Heure demandée à « Aller à ».</summary>
    public string GoToText { get; set => SetProperty(ref field, value); } = "";

    public IReadOnlyList<AirReplaySpan> Spans { get; }

    public AirReplaySpan SelectedSpan
    {
        get;
        set
        {
            if (value is null || !SetProperty(ref field, value) || Passage is null)
                return;
            Loaded = LoadAsync();
        }
    }

    public IAirPassage? Passage { get; private set; }
    public string Header { get; private set => SetProperty(ref field, value); } = "";
    public string SelectionText { get; private set => SetProperty(ref field, value); } = "";
    public string Message { get; private set => SetProperty(ref field, value); } = "";
    public string Status { get; private set => SetProperty(ref field, value); } = "";
    public bool CanListen { get; private set => SetProperty(ref field, value); }
    public bool CanSend { get; private set => SetProperty(ref field, value); }
    public bool IsBusy { get; private set { if (SetProperty(ref field, value)) Describe(); } }

    /// <summary>Position du curseur de la forme d'onde, posée par la fenêtre.</summary>
    public TimeSpan? Cursor { get; set => SetAndDescribe(ref field, value); }

    /// <summary>Début et fin dans le passage affiché ; nuls hors de la fenêtre.</summary>
    public TimeSpan? Start => Inside(selectionStart);
    public TimeSpan? End => Inside(selectionEnd);

    // Fournis par la fenêtre principale : voie Preview et cartoucheur.
    internal Func<string, Task<string>>? Play { get; set; }
    internal Func<Task>? Stop { get; set; }
    internal Func<TimeSpan?>? PlayedPosition { get; set; }
    internal Func<long, Task<int?>>? LoadIntoCartridge { get; set; }

    internal event Action? PassageChanged;
    internal event Action? SelectionChanged;
    internal event Action? LibraryChanged;

    /// <summary>Dernier chargement demandé.</summary>
    internal Task Loaded { get; private set; } = Task.CompletedTask;

    /// <summary>Tête de lecture dans le passage, pendant la pré-écoute.</summary>
    public TimeSpan? Playhead => listeningFrom is { } from && PlayedPosition?.Invoke() is { } position ? from + position : null;

    public Task RefreshAsync()
    {
        end = null;
        return Loaded = LoadAsync();
    }

    public Task EarlierAsync() => MoveAsync(-1);

    public Task LaterAsync() => MoveAsync(1);

    /// <summary>
    /// Centre la fenêtre sur une heure écrite par l'animateur : « 17:05 », « 28/12 17:05 » ou « 28/12/2026 17:05:30 ».
    /// Sans date ni année, c'est la dernière fois que cette heure est passée.
    /// </summary>
    public Task GoToAsync()
    {
        if (Parse(GoToText) is not { } local)
        {
            Status = AirReplayText.GoToInvalid;
            return Task.CompletedTask;
        }
        Status = "";
        end = local.ToUniversalTime() + SelectedSpan.Value / 2;
        return Loaded = LoadAsync();
    }

    private DateTime? Parse(string text)
    {
        var now = clock.UtcNow.UtcDateTime.ToLocalTime();
        text = text.Trim();
        if (DateTime.TryParseExact(text, ["H:mm", "H:mm:ss"], French, DateTimeStyles.NoCurrentDateDefault, out var time))
        {
            var today = now.Date + time.TimeOfDay;
            return today > now ? today.AddDays(-1) : today;
        }
        if (DateTime.TryParseExact(text, ["d/M/yyyy H:mm", "d/M/yyyy H:mm:ss"], French, DateTimeStyles.AssumeLocal, out var full))
            return full;
        // L'année est ajoutée avant la lecture : le 29/02 n'existe pas dans toutes.
        foreach (int year in new[] { now.Year, now.Year - 1 })
        {
            var parts = text.Split(' ', 2);
            if (parts.Length == 2 && DateTime.TryParseExact($"{parts[0]}/{year} {parts[1].Trim()}",
                    ["d/M/yyyy H:mm", "d/M/yyyy H:mm:ss"], French, DateTimeStyles.AssumeLocal, out var day) && day <= now)
                return day;
        }
        return null;
    }

    // Une demi-fenêtre à la fois : le passage cherché ne tombe jamais entre deux écrans.
    private Task MoveAsync(int direction)
    {
        if (Passage is { } passage)
            end = passage.StartUtc + passage.Duration + SelectedSpan.Value / 2 * direction;
        return Loaded = LoadAsync();
    }

    private async Task LoadAsync()
    {
        loading?.Cancel();
        var request = loading = new CancellationTokenSource();
        var token = request.Token;
        Message = AirReplayText.Loading;
        try
        {
            var span = SelectedSpan.Value;
            var range = await source.GetRangeAsync(token);
            IAirPassage? passage = null;
            if (range is not null)
            {
                var to = end ?? range.NewestUtc;
                if (to < range.OldestUtc + span)
                    to = range.OldestUtc + span;
                if (to >= range.NewestUtc)
                {
                    to = range.NewestUtc;
                    end = null;
                }
                else
                    end = to;
                var from = to - span < range.OldestUtc ? range.OldestUtc : to - span;
                passage = await source.OpenAsync(from, to, token);
            }
            if (token.IsCancellationRequested)
            {
                Release(passage);
                return;
            }
            await StopAsync();
            Release(Passage);
            Passage = passage;
            Cursor = null;
            Message = passage?.Peaks is null ? AirReplayText.NoSound : "";
            Header = passage is null ? "" : string.Format(CultureInfo.CurrentCulture, AirReplayText.Header,
                Day(passage.StartUtc) + Clock(passage.StartUtc), Clock(passage.StartUtc + passage.Duration), passage.Gaps.Count);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return;
        }
        catch (AirSourceException ex)
        {
            await StopAsync();
            Show(null);
            Message = ex.Message;
        }
        catch (Exception ex)
        {
            Log.Warning("Réécoute : passage illisible ({ErrorType})", ex.GetType().Name);
            await StopAsync();
            Show(null);
            Message = AirReplayText.ReadError;
        }
        PassageChanged?.Invoke();
        Describe();
    }

    private void Show(IAirPassage? passage)
    {
        Release(Passage);
        Passage = passage;
        Header = "";
        Message = "";
        PassageChanged?.Invoke();
        Describe();
    }

    // Le passage de l'archive efface ses fichiers quand on le quitte.
    private static void Release(IAirPassage? passage) => (passage as IDisposable)?.Dispose();

    // La date n'est dite que pour un autre jour.
    private string Day(DateTime utc) => utc.ToLocalTime().Date == clock.UtcNow.UtcDateTime.ToLocalTime().Date
        ? "" : utc.ToLocalTime().ToString("dd/MM ", CultureInfo.InvariantCulture);

    /// <summary>Boutons « Début ici » et « Fin ici » : l'autre borne est oubliée si elle ne suit plus.</summary>
    public void SetStart(TimeSpan at)
    {
        if (Passage is not { } passage)
            return;
        selectionStart = passage.StartUtc + at;
        if (selectionEnd - selectionStart < MinimumExtract)
            selectionEnd = null;
        SelectionMoved();
    }

    public void SetEnd(TimeSpan at)
    {
        if (Passage is not { } passage)
            return;
        selectionEnd = passage.StartUtc + at;
        if (selectionEnd - selectionStart < MinimumExtract)
            selectionStart = null;
        SelectionMoved();
    }

    /// <summary>Repère glissé sur la forme d'onde : il bute contre l'autre.</summary>
    public void Drag(bool isStart, TimeSpan at)
    {
        if (Passage is not { } passage)
            return;
        var time = passage.StartUtc + at;
        if (isStart)
            selectionStart = selectionEnd is { } last && time > last - MinimumExtract ? last - MinimumExtract : time;
        else
            selectionEnd = selectionStart is { } first && time < first + MinimumExtract ? first + MinimumExtract : time;
        SelectionMoved();
    }

    /// <summary>Écoute la sélection ; sans sélection complète, depuis le curseur.</summary>
    public async Task ListenAsync()
    {
        if (!CanListen || Passage is not { } passage || Play is null || ListenBounds() is not var (from, to))
            return;
        IsBusy = true;
        try
        {
            await StopAsync();
            Directory.CreateDirectory(previewFolder);
            string path = Path.Combine(previewFolder, $"{Guid.NewGuid():N}.wav");
            await passage.ExportAsync(from, to, path, CancellationToken.None);
            Status = await Play(path);
            if (Status.Length == 0)
                listeningFrom = from;
        }
        catch (Exception ex)
        {
            Log.Warning("Réécoute : pré-écoute impossible ({ErrorType})", ex.GetType().Name);
            Status = AirReplayText.ReadError;
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task StopAsync()
    {
        listeningFrom = null;
        if (Stop is not null)
            await Stop();
    }

    public async Task SendAsync()
    {
        if (!CanSend || Passage is not { } passage || Start is not { } from || End is not { } to)
            return;
        IsBusy = true;
        Status = AirReplayText.Saving;
        string? path = null;
        try
        {
            path = NewPath(passage.StartUtc + from);
            await passage.ExportAsync(from, to, path, CancellationToken.None);
            if (await LibraryStore.AddAsync(path, AirReplayText.Category, categories, importer, media,
                CancellationToken.None) is not { } track)
            {
                Status = string.Format(CultureInfo.CurrentCulture, AirReplayText.SaveError, path);
                return;
            }
            LibraryChanged?.Invoke();
            int? cartridge = LoadIntoCartridge is null ? null : await LoadIntoCartridge(track.Id);
            Status = cartridge is { } number
                ? string.Format(CultureInfo.CurrentCulture, AirReplayText.Sent, track.Title, number)
                : string.Format(CultureInfo.CurrentCulture, AirReplayText.NoFreeCartridge, track.Title);
        }
        catch (Exception ex)
        {
            Log.Error("Réécoute : envoi impossible ({ErrorType})", ex.GetType().Name);
            Status = string.Format(CultureInfo.CurrentCulture, AirReplayText.SaveError, path ?? folder);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Fermeture de la fenêtre : arrêt de l'écoute et ménage des extraits temporaires.</summary>
    public async Task CloseAsync()
    {
        loading?.Cancel();
        await StopAsync();
        Release(Passage);
        try
        {
            if (Directory.Exists(previewFolder))
            {
                foreach (var path in Directory.EnumerateFiles(previewFolder, "*.wav"))
                    File.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Encore ouvert par la pré-écoute : la prochaine fermeture l'effacera.
        }
    }

    private (TimeSpan From, TimeSpan To)? ListenBounds()
    {
        if (Passage is not { Peaks: not null } passage)
            return null;
        if (Start is { } from && End is { } to)
            return (from, to);
        var at = Cursor ?? Start ?? TimeSpan.Zero;
        var until = at + MaximumExtract < passage.Duration ? at + MaximumExtract : passage.Duration;
        return until > at ? (at, until) : null;
    }

    private string NewPath(DateTime startUtc)
    {
        Directory.CreateDirectory(folder);
        string name = string.Format(CultureInfo.CurrentCulture, AirReplayText.FileName,
            startUtc.ToLocalTime().ToString("yyyy-MM-dd HH.mm.ss", CultureInfo.InvariantCulture));
        string path = Path.Combine(folder, name + ".wav");
        for (int i = 2; File.Exists(path); i++)
            path = Path.Combine(folder, $"{name} ({i}).wav");
        return path;
    }

    private TimeSpan? Inside(DateTime? time) =>
        Passage is { } passage && time - passage.StartUtc is { } at && at >= TimeSpan.Zero && at <= passage.Duration
            ? at : null;

    private void SelectionMoved()
    {
        Status = "";
        Describe();
        SelectionChanged?.Invoke();
    }

    private void SetAndDescribe(ref TimeSpan? field, TimeSpan? value)
    {
        field = value;
        Describe();
    }

    private void Describe()
    {
        TimeSpan? length = selectionEnd - selectionStart;
        SelectionText = string.Format(CultureInfo.CurrentCulture, AirReplayText.Selection,
            selectionStart is { } first ? Clock(first) : "-", selectionEnd is { } last ? Clock(last) : "-",
            length is { } value ? value.ToString(@"m\:ss\.f", CultureInfo.InvariantCulture) : "-");
        if (length > MaximumExtract)
            SelectionText += " " + string.Format(CultureInfo.CurrentCulture, AirReplayText.TooLong, MaximumExtract.TotalMinutes);

        bool allowed = !IsBusy && !(length > MaximumExtract) && Passage?.Peaks is not null;
        CanListen = allowed && ListenBounds() is not null;
        CanSend = allowed && Start is not null && End is not null;
    }

    private static string Clock(DateTime utc) => utc.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture);
}
