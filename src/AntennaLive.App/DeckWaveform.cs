using AntennaLive.Audio;
using AntennaLive.Core;
using AntennaLive.Data;

namespace AntennaLive.App;

/// <summary>
/// Forme d'onde d'un lecteur A/B (MED-08, demande du PO). Lit la forme d'onde enregistrée (MED-07) et les marqueurs du
/// titre chargé, une seule fois par titre et hors du thread de l'interface ; le rafraîchissement à 30 Hz ne fait ensuite
/// que déplacer la tête de lecture. Aucun accès au moteur audio : seul l'instantané publié est lu.
/// </summary>
internal sealed class DeckWaveform(WaveformControl view, MediaRepository? media, CancellationToken lifetime)
{
    private CancellationTokenSource? loading;
    private long? loadedId;
    private MediaItem? item;

    public void Update(PlayerSnapshot snapshot)
    {
        long? id = snapshot.State == PlayerState.Empty ? null : snapshot.Display?.MediaId;
        if (id != loadedId)
        {
            loadedId = id;
            Reset();
            if (id is { } mediaId && media is not null)
                _ = LoadAsync(mediaId);
        }

        view.Playhead = item is not null && snapshot.State is PlayerState.Playing or PlayerState.Ending or PlayerState.Paused
            ? FilePosition(item, snapshot)
            : null;
    }

    private void Reset()
    {
        loading?.Cancel();
        loading?.Dispose();
        loading = null;
        item = null;
        view.Markers = default;
        view.Message = "";
        view.SetTrack(null, TimeSpan.Zero);
    }

    private async Task LoadAsync(long id)
    {
        loading = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
        var token = loading.Token;
        try
        {
            var found = (await media!.FindAsync([id], token)).FirstOrDefault();
            byte[]? waveform = found is null ? null : await media.WaveformAsync(id, token);
            if (token.IsCancellationRequested || found is null)
                return;

            item = found;
            view.Markers = found.PlayMarkers;
            view.Message = waveform is null ? LibraryText.WaveformNone : "";
            view.SetTrack(waveform is null ? null : WaveformPeaks.FromStored(waveform), found.Duration);
        }
        catch (OperationCanceledException) { }
        catch (Exception)
        {
            // La bande est facultative : une base occupée ou illisible ne doit rien montrer d'autre qu'une bande vide.
            if (!token.IsCancellationRequested)
                view.Message = LibraryText.WaveformNone;
        }
    }

    /// <summary>
    /// Position dans le fichier : cue in + position lue. Pendant la boucle d'intro (MED-09), le compteur d'intro grandit
    /// des tours ajoutés ; la tête reste alors dans l'intro au lieu de filer vers la fin.
    /// </summary>
    internal static TimeSpan FilePosition(MediaItem item, PlayerSnapshot snapshot)
    {
        var markers = item.PlayMarkers;
        var start = markers.CueIn ?? TimeSpan.Zero;
        var position = snapshot.Position;
        if (markers.IntroEnd is { } introEnd && introEnd - start is { } intro && intro > TimeSpan.Zero &&
            snapshot.IntroLength is { } length && length > intro)
        {
            position = position < length ? TimeSpan.FromTicks(position.Ticks % intro.Ticks) : position - (length - intro);
        }

        var end = markers.CueOut ?? item.Duration;
        var at = start + position;
        return at > end ? end : at;
    }
}
