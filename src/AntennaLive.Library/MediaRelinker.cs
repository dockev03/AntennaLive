using AntennaLive.Core;
using AntennaLive.Data;

namespace AntennaLive.Library;

public sealed record MediaRelinkReport(MediaRelinkResult Result, IReadOnlyList<ImportIssue> Issues);

public sealed class MediaRelinker(MediaRepository media)
{
    public Task<MediaRelinkReport> RelinkAsync(MediaItem item, string replacement, CancellationToken token) =>
        Task.Run<MediaRelinkReport>(async () =>
        {
            if (MediaFileAvailability.Check(item.Path) != MediaFileState.Missing)
                return new(MediaRelinkResult.Changed, []);

            string path = Path.GetFullPath(replacement);
            if (!MediaImporter.SupportsFile(path))
                return new(MediaRelinkResult.InvalidFile, [new(path, ImportFinding.UnsupportedPlayback)]);

            CheckedMedia check;
            try
            {
                check = ImportCheck.Read(path, item.CategoryId, token);
            }
            catch (Exception error) when (error is not OperationCanceledException and not OutOfMemoryException)
            {
                return new(MediaRelinkResult.InvalidFile, [new(path, ImportCheck.Reason(error))]);
            }

            if (MediaFileAvailability.Check(item.Path) != MediaFileState.Missing)
                return new(MediaRelinkResult.Changed, []);

            var result = await media.RelinkAsync(item.Id, item.Path, path,
                check.DecodedDuration, token).ConfigureAwait(false);
            return new(result, check.Warnings);
        }, token);
}
