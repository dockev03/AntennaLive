using System.IO;
using AntennaLive.Library;

namespace AntennaLive.App;

/// <summary>Playlist résolue pour le conducteur : les lignes de la médiathèque, dans l'ordre, et les entrées écartées.</summary>
internal sealed record PlaylistRows(IReadOnlyList<MediaRow> Rows, IReadOnlyList<PlaylistIssue> Issues);

// Import / export CSV (MED-24) et playlists M3U / PLS (MED-28).
public sealed partial class LibraryViewModel
{
    /// <summary>Exporte ces titres, ou toute la médiathèque si la sélection est vide.</summary>
    internal Task ExportCsvAsync(string path, IReadOnlyCollection<long> ids) => RunAsync(async token =>
    {
        if (csv is null)
            return;
        try
        {
            Status = string.Format(TransferText.CsvExported, await csv.ExportAsync(path, ids, token));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status = TransferText.CsvExportFailed;
        }
    });

    /// <summary>Lit le CSV et dresse les changements sans rien écrire ; <c>null</c> si le fichier est illisible.</summary>
    internal async Task<MediaCsvPlan?> PreviewCsvAsync(string path)
    {
        MediaCsvPlan? plan = null;
        await RunAsync(async token =>
        {
            if (csv is null)
                return;
            try
            {
                plan = await csv.PreviewAsync(path, token);
            }
            catch (Exception ex) when (ex is FormatException or IOException or UnauthorizedAccessException)
            {
                Status = TransferText.CsvUnreadable;
            }
        });
        return plan;
    }

    internal Task ApplyCsvAsync(MediaCsvPlan plan) => RunAsync(async token =>
    {
        if (csv is null)
            return;
        var applied = await csv.ApplyAsync(plan, token);
        foreach (long id in applied)
            MediaDecorations.Shared?.Invalidate(id);
        await ReloadAsync(Target?.Value?.Id, token);
        if (RefreshStudioTags is { } refresh)
            await refresh(token);
        Status = string.Format(TransferText.CsvApplied, applied.Count);
    });

    /// <summary>Fichiers audio d'une playlist, pour l'importer en masse ; <c>null</c> si elle est illisible.</summary>
    internal async Task<PlaylistFiles?> ListPlaylistFilesAsync(string path)
    {
        if (playlists is null)
            return null;
        try
        {
            return await playlists.ListFilesAsync(path, lifetime.Token);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status = TransferText.PlaylistUnreadable;
            return null;
        }
    }

    /// <summary>Titres d'une playlist pour le conducteur ; les inconnus sont importés à la volée. <c>null</c> si illisible.</summary>
    internal async Task<PlaylistRows?> ResolvePlaylistAsync(string path)
    {
        PlaylistRows? result = null;
        await RunAsync(async token =>
        {
            if (playlists is null)
                return;
            try
            {
                var tracks = await playlists.ResolveAsync(path, token);
                if (tracks.Items.Any(item => allRows.All(row => row.Track.Id != item.Id)))
                {
                    await ReloadAsync(Target?.Value?.Id, token);
                    if (RefreshStudioTags is { } refresh)
                        await refresh(token);
                }
                var byId = allRows.ToDictionary(row => row.Track.Id);
                result = new PlaylistRows([.. tracks.Items.Where(item => byId.ContainsKey(item.Id)).Select(item => byId[item.Id])],
                    tracks.Issues);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Status = TransferText.PlaylistUnreadable;
            }
        });
        return result;
    }
}
