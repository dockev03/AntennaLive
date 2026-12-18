using AntennaLive.Audio;
using AntennaLive.Core;
using AntennaLive.Data;

namespace AntennaLive.App;

/// <summary>Playlist de secours (ANI-03) : tous les titres de la catégorie « Secours » et de ses sous-catégories.</summary>
public sealed class BackupPlaylistSource(CategoryRepository categories, MediaRepository media, StudioPlayers? players = null) : IBackupSource
{
    public const string CategoryName = "Secours";

    public async Task<IReadOnlyList<BackupTrack>> LoadAsync(CancellationToken token)
    {
        var all = await categories.ListAsync(token);
        if (!all.Any(IsBackupRoot))
            return [];
        var items = await media.ListAsync(token);
        return Select(all, items.Where(item => players?.CanStartMedia(item.Id) != false).ToArray());
    }

    internal static IReadOnlyList<BackupTrack> Select(IReadOnlyList<Category> all, IReadOnlyList<MediaItem> items)
    {
        var ids = all.Where(IsBackupRoot).Select(c => c.Id).ToHashSet();
        for (bool grew = true; grew;)
        {
            grew = false;
            foreach (var category in all)
                if (category.ParentId is long parent && ids.Contains(parent) && ids.Add(category.Id))
                    grew = true;
        }
        var colors = all.ToDictionary(c => c.Id, c => c.Color);
        return items
            .Where(item => item.CategoryId is long id && ids.Contains(id))
            .Select(item => new BackupTrack(item.Path, item.Title, item.Artist, colors[item.CategoryId!.Value]) { MediaId = item.Id })
            .ToList();
    }

    private static bool IsBackupRoot(Category category) =>
        string.Equals(category.Name.Trim(), CategoryName, StringComparison.OrdinalIgnoreCase);
}
