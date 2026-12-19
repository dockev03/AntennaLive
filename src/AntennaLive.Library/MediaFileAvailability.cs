using AntennaLive.Core;

namespace AntennaLive.Library;

public enum MediaFileState
{
    Available,
    Missing,
    Inaccessible
}

public static class MediaFileAvailability
{
    public static Task<Dictionary<long, MediaFileState>> CheckAsync(
        IReadOnlyList<MediaItem> items, CancellationToken token) => Task.Run(() =>
    {
        Dictionary<long, MediaFileState> issues = [];
        foreach (var item in items)
        {
            token.ThrowIfCancellationRequested();
            var state = Check(item.Path);
            if (state != MediaFileState.Available)
                issues[item.Id] = state;
        }
        return issues;
    }, token);

    internal static MediaFileState Check(string path)
    {
        try
        {
            var attributes = File.GetAttributes(path);
            if (attributes.HasFlag(FileAttributes.ReparsePoint) &&
                File.ResolveLinkTarget(path, returnFinalTarget: true) is { } target)
                attributes = File.GetAttributes(path = target.FullName);
            return attributes.HasFlag(FileAttributes.Directory) ? MediaFileState.Missing : MediaFileState.Available;
        }
        catch (FileNotFoundException) { return MediaFileState.Missing; }
        catch (DirectoryNotFoundException)
        {
            // An unmounted drive or unavailable share is not evidence that the file was removed.
            return Directory.Exists(Path.GetPathRoot(path)) ? MediaFileState.Missing : MediaFileState.Inaccessible;
        }
        catch (IOException) { return MediaFileState.Inaccessible; }
        catch (UnauthorizedAccessException) { return MediaFileState.Inaccessible; }
    }
}
