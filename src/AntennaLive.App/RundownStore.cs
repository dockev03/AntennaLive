using System.IO;
using System.Text.Json;
using AntennaLive.Core;
using AntennaLive.Data;
using AntennaLive.Library;

namespace AntennaLive.App;

internal sealed record RundownDocument(RundownInfo Info, IReadOnlyList<RundownRow> Rows);

/// <summary>
/// Conducteurs enregistrés vus de l'application (CON-16) : relit les lignes avec leurs médias et retient le dernier ouvert.
/// Les lignes portent des pinceaux WPF : appeler depuis le thread de l'interface.
/// </summary>
public sealed class RundownStore(RundownRepository rundowns, MediaRepository media, CategoryRepository categories,
    SettingRepository settings, IClock clock, MediaImporter importer)
{
    internal const string LastKey = "rundown.last.v1";

    internal RundownRepository Rundowns => rundowns;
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
        var items = await rundowns.ListItemsAsync(id, token);
        var paths = (await media.FindAsync([.. items.Select(item => item.MediaId).OfType<long>().Distinct()], token))
            .ToDictionary(track => track.Id, track => track.Path);
        RundownFile file = new(RundownFile.CurrentVersion, info.Name, info.AirDate,
            [.. items.Select(item => new RundownFileRow(item.Id, item.Kind, item.Title, item.Artist,
                item.Duration, item.Transition, item.Fixed,
                item.MediaId is { } mediaId && paths.TryGetValue(mediaId, out var currentPath) ? currentPath : item.SourcePath,
                item.Priority))]);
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
        return (await rundowns.ImportAsync(file.Name, file.AirDate, items, token), missing);
    }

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
            item.MediaId is { } mediaId && tracks.TryGetValue(mediaId, out var track) ? new(track, Choice(track)) : null))]);

        CategoryChoice Choice(MediaItem track) =>
            track.CategoryId is { } categoryId && byId.TryGetValue(categoryId, out var category)
                ? new(category, category.Name, category.Name)
                : new(null, LibraryText.Unclassified, LibraryText.Unclassified);
    }

    private static long? ReadId(string json)
    {
        try { return JsonSerializer.Deserialize<long>(json); }
        catch (JsonException) { return null; }
    }
}
