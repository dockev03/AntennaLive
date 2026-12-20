using System.Text;
using AntennaLive.Core;
using AntennaLive.Data;

namespace AntennaLive.Library;

/// <summary>Export et import CSV de la médiathèque (MED-24). Les fichiers se lisent et s'écrivent hors du thread de l'interface.</summary>
public sealed class MediaCsvService(MediaRepository media, CategoryRepository categories)
{
    /// <summary>Écrit ces médias dans <paramref name="path"/> (tous si la liste est vide) et renvoie leur nombre.</summary>
    public async Task<int> ExportAsync(string path, IReadOnlyCollection<long> ids, CancellationToken token)
    {
        var all = await media.ListAsync(token).ConfigureAwait(false);
        var wanted = ids.Count == 0 ? all : [.. all.Where(item => ids.Contains(item.Id))];
        var list = await categories.ListAsync(token).ConfigureAwait(false);
        string text = MediaCsv.Write(wanted, id => MediaCsvPlanner.PathOf(id, list));

        string temporary = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, Path.GetRandomFileName());
        try
        {
            await File.WriteAllTextAsync(temporary, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true), token)
                .ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
        return wanted.Count;
    }

    /// <summary>Lit le CSV et dresse les changements sans rien modifier ; <see cref="FormatException"/> si le fichier est illisible.</summary>
    public async Task<MediaCsvPlan> PreviewAsync(string path, CancellationToken token)
    {
        string text = await File.ReadAllTextAsync(path, new UTF8Encoding(false, throwOnInvalidBytes: false), token).ConfigureAwait(false);
        var table = MediaCsv.Parse(text);
        return MediaCsvPlanner.Plan(table, await media.ListAsync(token).ConfigureAwait(false),
            await categories.ListAsync(token).ConfigureAwait(false));
    }

    /// <summary>Applique l'aperçu en une transaction et renvoie les identifiants modifiés.</summary>
    public Task<IReadOnlyList<long>> ApplyAsync(MediaCsvPlan plan, CancellationToken token) =>
        media.ApplyCsvAsync(plan.Updates, token);
}
