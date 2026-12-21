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

    /// <summary>Ce propriétaire est-il celui qui est entendu ? Faux dès qu'un autre écran lance sa propre pré-écoute.</summary>
    public bool IsPlayingFor(object owner) => playingOwner == owner;

    public Task<string> PlayAsync(object owner, MediaItem track, PreviewPoint point, CancellationToken token) =>
        PlayAsync(owner, track, track.PlayMarkers, point, token);

    /// <summary>
    /// Pré-écoute depuis une position libre de l'éditeur (MED-08) jusqu'à la fin du fichier : les marqueurs en cours de
    /// saisie ne coupent pas l'écoute, pour entendre ce qu'il y a de part et d'autre d'un cue. Le gain de loudness reste
    /// appliqué : on entend le niveau d'antenne.
    /// </summary>
    public Task<string> PlayFromAsync(object owner, MediaItem track, TimeSpan from, CancellationToken token)
    {
        var last = track.Duration - TimeSpan.FromMilliseconds(10);
        var start = TimeSpan.FromTicks(Math.Clamp(from.Ticks, 0, Math.Max(0, last.Ticks)));
        return PlayAsync(owner, track, new PlaybackMarkers(CueIn: start), PreviewPoint.Full, token);
    }

    private async Task<string> PlayAsync(object owner, MediaItem track, PlaybackMarkers markers, PreviewPoint point,
        CancellationToken token)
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
                await output.PreviewAsync(track.Path, markers, point, request.Token, track.Loudness, track.Id);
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
