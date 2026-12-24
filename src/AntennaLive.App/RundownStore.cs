using System.IO;
using System.Text.Json;
using AntennaLive.Core;
using AntennaLive.Data;
using AntennaLive.Library;
using AntennaLive.Integrations.OnAirDesk;
using AntennaLive.Integrations.Portal;

namespace AntennaLive.App;

internal sealed record RundownDocument(RundownInfo Info, IReadOnlyList<RundownRow> Rows);

/// <summary>
/// Conducteurs enregistrés vus de l'application (CON-16) : relit les lignes avec leurs médias et retient le dernier ouvert.
/// Les lignes portent des pinceaux WPF : appeler depuis le thread de l'interface.
/// </summary>
public sealed class RundownStore(RundownRepository rundowns, MediaRepository media, CategoryRepository categories,
    SettingRepository settings, IClock clock, MediaImporter importer, ClockRepository? clocks = null, AsRunRepository? asRun = null)
{
    internal const string LastKey = "rundown.last.v1";

    internal RundownRepository Rundowns => rundowns;
    internal CategoryRepository Categories => categories;
    /// <summary>Modèles d'émission (CON-21) ; absent dans les tests qui n'en ont pas besoin.</summary>
    internal ClockRepository? Clocks => clocks;
    internal SettingRepository Settings => settings;
    /// <summary>Génération automatique des emplacements musicaux (CON-22) : médiathèque et journal de diffusion.</summary>
    internal PlaylistFiller Playlist => new(media, asRun, settings, clock);
    internal DateOnly Today => DateOnly.FromDateTime(clock.Now.Date);

    internal Task<RundownInfo> CreateAsync(CancellationToken token) =>
        rundowns.AddAsync(string.Format(RundownText.Default, Format(Today)), Today, token);

    internal static string Format(DateOnly date) => date.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Le dernier conducteur ouvert, ou un nouveau, daté du jour, s'il n'y en a pas.</summary>
    internal async Task<RundownDocument> OpenLastAsync(CancellationToken token)
    {
        if (await settings.GetAsync(LastKey, token) is { } json && ReadId(json) is { } id &&
            await LoadAsync(id, token) is { } last)
            return last;
        var created = await CreateAsync(token);
        await RememberAsync(created.Id, token);
        return new(created, []);
    }

    internal Task RememberAsync(long id, CancellationToken token) =>
        settings.SetAsync(LastKey, JsonSerializer.Serialize(id), token);

    internal async Task<bool> ExportAsync(long id, string path, CancellationToken token)
    {
        if (await rundowns.GetAsync(id, token) is not { } info)
            return false;
        // Les écrans publicitaires viennent toujours du plan (POR-04).
        var items = (await rundowns.ListItemsAsync(id, token)).Where(item => item.AdBreak is null).ToList();
        var paths = (await media.FindAsync([.. items.Select(item => item.MediaId).OfType<long>().Distinct()], token))
            .ToDictionary(track => track.Id, track => track.Path);
        RundownFile file = new(RundownFile.CurrentVersion, info.Name, info.AirDate,
            [.. items.Select(item => new RundownFileRow(item.Id, item.Kind, item.Title, item.Artist,
                item.Duration, item.Transition, item.Fixed,
                item.MediaId is { } mediaId && paths.TryGetValue(mediaId, out var currentPath) ? currentPath : item.SourcePath,
                item.Priority))], info.TargetEndAt);
        await file.WriteAsync(path, token);
        return true;
    }

    internal async Task<(RundownInfo Info, int Missing)> ImportAsync(string path,
        Func<RundownFileRow, string?> chooseMedia, CancellationToken token)
    {
        var file = await RundownFile.ReadAsync(path, token);
        string[] paths = [.. file.Rows.Select(row => row.MediaPath).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase)];
        var matches = await media.FindPathsAsync(paths, token);
        var resolved = await Task.Run(() => matches.Where(track => File.Exists(track.Path))
            .ToDictionary(track => track.Path, track => (long?)track.Id, StringComparer.OrdinalIgnoreCase), token);
        List<RundownItem> items = [];
        int missing = 0;
        foreach (var row in file.Rows)
        {
            token.ThrowIfCancellationRequested();
            long? mediaId = null;
            if (row.Kind == RundownItemKind.Track)
            {
                if (row.MediaPath is not { } reference || !resolved.TryGetValue(reference, out mediaId))
                {
                    if (chooseMedia(row) is { } selected)
                        mediaId = await ResolveSelectedMediaAsync(selected, token);
                    if (row.MediaPath is { } original)
                        resolved[original] = mediaId;
                }
                if (mediaId is null)
                    missing++;
            }
            items.Add(row.ToItem(mediaId));
        }
        return (await rundowns.ImportAsync(file.Name, file.AirDate, items, token, file.TargetEndAt), missing);
    }

    /// <summary>Réglages d'une ligne chargée du portail : ce qui suit le média ou le plan n'en fait pas partie.</summary>
    internal static string PortalState(RundownItem item) => item.Kind == RundownItemKind.Track
        ? string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"{item.MediaId}|{item.Transition}|{item.Fixed?.Time:HH\\:mm\\:ss}|{item.Fixed?.Mode}|{item.Priority}")
        : string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"{item.Kind}|{item.Title}|{item.Duration.Ticks}|{item.Priority}");

    /// <summary>
    /// Traduit un conducteur du portail en lignes du studio (POR-11). Une chronique garde son origine par son média, un
    /// écran n'est qu'une place réservée : ses sons viennent toujours du plan.
    /// </summary>
    internal async Task<List<RundownItem>> PortalItemsAsync(PortalRundown rundown, DateOnly date, PortalPlan? plan,
        PortalLibraryRepository library, TimeZoneInfo zone, CancellationToken token)
    {
        var chronicles = await library.ListItemMediaAsync(token);
        var free = await library.ListFreeMediaAsync(token);
        long[] ids = [.. chronicles.Values.SelectMany(list => list).Concat(free.Values).Distinct()];
        var tracks = (await media.FindAsync(ids, token)).ToDictionary(track => track.Id);
        var items = new List<RundownItem>();
        foreach (var line in rundown.Lines)
        {
            var screen = line.PlanItemId is { } id ? plan?.Items.FirstOrDefault(item => item.Id == id) : null;
            var priority = line.ToCut ? RundownPriority.CutCandidate : RundownPriority.Normal;
            if (line.PlanItemId is { } wanted && (screen?.IsAdBreak == true || line.Type == PortalRundownLine.AdBreakType))
            {
                string text = screen is null ? PortalText.ScreenMissing : PortalText.ScreenPending;
                Add(RundownItemKind.Note, null, string.Format(text, line.Label), TimeSpan.Zero, screenId: wanted);
            }
            else if (line.Type == PortalRundownLine.SoundType)
            {
                long[] sounds = line.PlanItemId is { } chronicle && chronicles.TryGetValue(chronicle, out var found) ? found
                    : line.Sound is { } sound && free.TryGetValue(sound.Id, out long single) ? [single] : [];
                sounds = [.. sounds.Where(tracks.ContainsKey)];
                if (sounds.Length == 0)
                    Add(RundownItemKind.Note, null, string.Format(PortalText.SoundUnavailable, line.Label), TimeSpan.Zero);
                for (int i = 0; i < sounds.Length; i++)
                {
                    var track = tracks[sounds[i]];
                    FixedTime? at = i == 0 && line.FixedAt is { } due ? AdBreaks.FixedAt(due, false, date, clock.UtcNow, zone) : null;
                    Add(RundownItemKind.Track, track.Id, track.Title, track.Duration, at, track.Artist,
                        i == sounds.Length - 1 ? RundownTransition.Auto : RundownTransition.Cut);
                }
            }
            else if (line.Type == PortalRundownLine.MicType && line.Duration > TimeSpan.Zero)
                Add(RundownItemKind.Microphone, null, line.Label, line.Duration);
            else if (line.Type == PortalRundownLine.TitleType)
            {
                string text = string.IsNullOrWhiteSpace(line.Artist) ? line.Label : line.Label + " · " + line.Artist;
                Add(RundownItemKind.Note, null,
                    string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{text} ({line.Duration:m\\:ss})"),
                    TimeSpan.Zero);
            }
            else
                Add(RundownItemKind.Note, null, line.Label, TimeSpan.Zero);

            void Add(RundownItemKind kind, long? mediaId, string title, TimeSpan duration, FixedTime? at = null,
                string? artist = null, RundownTransition transition = RundownTransition.Auto, Guid? screenId = null)
            {
                string text = string.IsNullOrWhiteSpace(title) ? line.Type : title.Trim();
                var item = new RundownItem(Guid.NewGuid(), kind, mediaId, Limit(text, RundownRepository.MaxTextLength),
                    artist is null ? null : Limit(artist, RundownRepository.MaxTextLength), duration, transition, null, at,
                    Priority: priority);
                items.Add(item with { PortalLine = new(line.Id, PortalState(item), screenId) });
            }
        }
        return items;
    }

    internal static PortalRundownLink LinkOf(PortalRundown rundown, DateOnly date) =>
        new(rundown.BlockKey, date, rundown.Fingerprint, [.. rundown.Lines.Select(line => line.Id)]);

    internal Task<RundownInfo> ImportPortalAsync(PortalRundown rundown, DateOnly date, IReadOnlyList<RundownItem> items,
        TimeZoneInfo zone, CancellationToken token)
    {
        string name = string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"{rundown.Show} {TimeZoneInfo.ConvertTime(rundown.Start, zone):HH:mm}").Trim();
        return rundowns.ImportPortalAsync(Limit(name, RundownRepository.MaxNameLength), date, items, LinkOf(rundown, date), token);
    }

    /// <summary>Lignes du studio prêtes à afficher, avec leurs médias.</summary>
    internal async Task<IReadOnlyList<RundownRow>> RowsAsync(IReadOnlyList<RundownItem> items, CancellationToken token)
    {
        var tracks = (await media.FindAsync([.. items.Select(item => item.MediaId).OfType<long>().Distinct()], token))
            .ToDictionary(track => track.Id);
        var byId = (await categories.ListAsync(token)).ToDictionary(category => category.Id);
        return [.. items.Select(item => RundownRow.Restore(item,
            item.MediaId is { } id && tracks.TryGetValue(id, out var track)
                ? new MediaRow(track, new(track.CategoryId is { } category ? byId.GetValueOrDefault(category) : null, "", ""))
                : null))];
    }

    internal async Task<(RundownInfo Info, int Missing)> ImportOnAirDeskAsync(OnAirDeskRundown source, string endpoint,
        CancellationToken token)
    {
        var library = source.Items.Any(item => item.Kind == "audio") ? await media.ListAsync(token) : [];
        var matches = await Task.Run(() =>
            library.ToLookup(track => MediaKey(track.Title, track.Artist)), token);

        List<RundownItem> items = [];
        int missing = 0;
        foreach (var row in source.Items)
        {
            token.ThrowIfCancellationRequested();
            var kind = row.Kind switch
            {
                "audio" => RundownItemKind.Track,
                "stop" => RundownItemKind.Stop,
                "microphone" => RundownItemKind.Microphone,
                "note" => RundownItemKind.Note,
                "comment" => RundownItemKind.Comment,
                _ => throw new InvalidDataException()
            };
            long? mediaId = null;
            if (kind == RundownItemKind.Track)
            {
                var candidates = matches[MediaKey(row.Title, row.Artist)].Take(2).ToArray();
                if (candidates is [var candidate] && await Task.Run(() => File.Exists(candidate.Path), token))
                    mediaId = candidate.Id;
                if (mediaId is null)
                    missing++;
            }
            items.Add(new(Guid.NewGuid(), kind, mediaId, Limit(row.Title, RundownRepository.MaxTextLength),
                row.Artist is { } artist ? Limit(artist, RundownRepository.MaxTextLength) : null,
                TimeSpan.FromMilliseconds(row.DurationMs), RundownTransition.Auto, null,
                Priority: row.Cut ? RundownPriority.CutCandidate : RundownPriority.Normal,
                OnAirDesk: new(endpoint, source.Id, row.Id)));
        }

        string name = string.IsNullOrWhiteSpace(source.Name) ? RundownText.OnAirDeskName : source.Name.Trim();
        return (await rundowns.ImportAsync(Limit(name, RundownRepository.MaxNameLength), source.AirDate, items, token,
            source.TargetEndAt), missing);

        static (string Title, string Artist) MediaKey(string title, string? artist) =>
            (title.Trim().ToUpperInvariant(), artist?.Trim().ToUpperInvariant() ?? "");
    }

    private static string Limit(string text, int length) =>
        text.Length <= length ? text : text[..(char.IsHighSurrogate(text[length - 1]) ? length - 1 : length)];

    private async Task<long?> ResolveSelectedMediaAsync(string path, CancellationToken token)
    {
        if (!await Task.Run(() => File.Exists(path), token))
            return null;
        var tracks = await media.FindPathsAsync([path], token);
        if (tracks.Count > 0)
            return tracks[0].Id;
        var result = await importer.ImportAsync([path], null, null, token);
        return result.Saved == 1 ? (await media.FindPathsAsync([path], token)).SingleOrDefault()?.Id : null;
    }

    internal async Task<MediaRow?> ResolveMediaRowAsync(string path, CancellationToken token)
    {
        if (await ResolveSelectedMediaAsync(path, token) is not { } id ||
            (await media.FindAsync([id], token)).SingleOrDefault() is not { } track)
            return null;
        var byId = (await categories.ListAsync(token)).ToDictionary(category => category.Id);
        return new(track, Choice(track, byId));
    }

    /// <summary>Nul si le conducteur n'existe plus.</summary>
    internal async Task<RundownDocument?> LoadAsync(long id, CancellationToken token)
    {
        if (await rundowns.GetAsync(id, token) is not { } info)
            return null;
        var items = await rundowns.ListItemsAsync(id, token);
        var tracks = (await media.FindAsync([.. items.Select(item => item.MediaId).OfType<long>().Distinct()], token))
            .ToDictionary(track => track.Id);
        var byId = (await categories.ListAsync(token)).ToDictionary(category => category.Id);
        return new(info, [.. items.Select(item => RundownRow.Restore(item,
            item.MediaId is { } mediaId && tracks.TryGetValue(mediaId, out var track) ? new(track, Choice(track, byId)) : null))]);
    }

    private static CategoryChoice Choice(MediaItem track, IReadOnlyDictionary<long, Category> byId) =>
        track.CategoryId is { } categoryId && byId.TryGetValue(categoryId, out var category)
            ? new(category, category.Name, category.Name)
            : new(null, LibraryText.Unclassified, LibraryText.Unclassified);

    private static long? ReadId(string json)
    {
        try { return JsonSerializer.Deserialize<long>(json); }
        catch (JsonException) { return null; }
    }
}
