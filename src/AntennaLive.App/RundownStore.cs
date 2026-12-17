using System.Text.Json;
using AntennaLive.Core;
using AntennaLive.Data;

namespace AntennaLive.App;

internal sealed record RundownDocument(RundownInfo Info, IReadOnlyList<RundownRow> Rows);

/// <summary>
/// Conducteurs enregistrés vus de l'application (CON-16) : relit les lignes avec leurs médias et retient le dernier ouvert.
/// Les lignes portent des pinceaux WPF : appeler depuis le thread de l'interface.
/// </summary>
public sealed class RundownStore(RundownRepository rundowns, MediaRepository media, CategoryRepository categories,
    SettingRepository settings, IClock clock)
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
