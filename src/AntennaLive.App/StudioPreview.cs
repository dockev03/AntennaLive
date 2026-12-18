using AntennaLive.Audio;
using AntennaLive.Core;

namespace AntennaLive.App;

internal sealed class StudioPreview(StudioOutput output)
{
    private readonly SemaphoreSlim operations = new(1);
    private CancellationTokenSource? pending;
    private object? pendingOwner;
    private object? playingOwner;

    /// <summary>Pourquoi la pré-écoute ne peut pas être entendue.</summary>
    public static string Unavailable(StudioOutput output) => output.Headphones switch
    {
        HeadphoneState.Missing => DeviceText.PreviewMissing,
        HeadphoneState.Refused => DeviceText.PreviewRefused,
        _ => LibraryText.PreviewUnavailable
    };

    public async Task<string> PlayAsync(object owner, MediaItem track, PreviewPoint point, CancellationToken token)
    {
        if (!output.IsAudible(PlayerId.Preview))
            return Unavailable(output);

        pending?.Cancel();
        using var request = CancellationTokenSource.CreateLinkedTokenSource(token);
        pending = request;
        pendingOwner = owner;
        try
        {
            await operations.WaitAsync(request.Token);
            try
            {
                await output.PreviewAsync(track.Path, track.PlayMarkers, point, request.Token, track.Loudness);
                playingOwner = owner;
                return "";
            }
            finally { operations.Release(); }
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { return ""; }
        catch (Exception) { return request.IsCancellationRequested ? "" : LibraryText.PreviewError; }
        finally
        {
            if (pending == request)
            {
                pending = null;
                pendingOwner = null;
            }
        }
    }

    public async Task<string> StopAsync(object owner)
    {
        if (pendingOwner == owner)
            pending?.Cancel();
        await operations.WaitAsync();
        try
        {
            if (playingOwner == owner)
            {
                await output.StopPreviewAsync();
                playingOwner = null;
            }
            return "";
        }
        catch (InvalidOperationException) { return LibraryText.PreviewError; }
        finally { operations.Release(); }
    }
}
