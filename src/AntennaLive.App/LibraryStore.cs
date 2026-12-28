using AntennaLive.Core;
using AntennaLive.Data;
using AntennaLive.Library;

namespace AntennaLive.App;

/// <summary>Range en médiathèque un son produit par le studio (enregistreur rapide, réécoute antenne).</summary>
internal static class LibraryStore
{
    /// <summary>Importe le fichier dans la catégorie racine de ce nom, créée au besoin. Nul si l'import l'a refusé.</summary>
    public static async Task<MediaItem?> AddAsync(string path, string categoryName, CategoryRepository categories,
        MediaImporter importer, MediaRepository media, CancellationToken token)
    {
        var category = (await categories.ListAsync(token)).FirstOrDefault(c => c.ParentId is null &&
            string.Equals(c.Name, categoryName, StringComparison.OrdinalIgnoreCase));
        long categoryId = category?.Id ?? await categories.AddAsync(categoryName, null, null, token);
        await importer.ImportAsync([path], categoryId, null, token);
        return (await media.FindPathsAsync([path], token)).FirstOrDefault();
    }
}
