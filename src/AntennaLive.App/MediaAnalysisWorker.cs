using AntennaLive.Audio;
using AntennaLive.Core;
using AntennaLive.Data;
using AntennaLive.Library;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AntennaLive.App;

internal sealed class MediaAnalysisWorker(MediaRepository media, TimeProvider clock, ILogger<MediaAnalysisWorker> logger,
    LoudnessPreferences? preferences = null, MediaDecorations? decorations = null) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var pending = await media.PendingAnalysisAsync(stoppingToken).ConfigureAwait(false);
                foreach (var item in pending)
                {
                    AudioAnalysis? result;
                    try
                    {
                        result = await AudioAnalyzer.AnalyzeAsync(item.Path,
                            preferences?.Current.SilenceThresholdDb ?? LoudnessSettings.DefaultSilenceThreshold,
                            item.BpmHint, stoppingToken).ConfigureAwait(false);
                    }
                    catch (Exception error) when (error is not OperationCanceledException)
                    {
                        logger.LogWarning("Analyse impossible pour le média {MediaId} ({ErrorType}).",
                            item.Id, error.GetType().Name);
                        result = null;
                    }

                    var embedded = ReadEmbedded(item, stoppingToken);
                    await media.SaveAnalysisAsync(item, result, embedded, stoppingToken).ConfigureAwait(false);
                    decorations?.Invalidate(item.Id);
                    await Task.Delay(TimeSpan.FromMilliseconds(50), clock, stoppingToken).ConfigureAwait(false);
                }

                if (pending.Count > 0)
                    continue;
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                logger.LogWarning("Analyse de la médiathèque interrompue ({ErrorType}).", error.GetType().Name);
            }

            await Task.Delay(TimeSpan.FromSeconds(1), clock, stoppingToken).ConfigureAwait(false);
        }
    }

    // Isrc, label et pochette (MED-21, MED-22) : une panne de lecture des tags n'empêche jamais l'analyse audio.
    private EmbeddedMedia? ReadEmbedded(PendingAnalysis item, CancellationToken token)
    {
        try
        {
            var read = EmbeddedMetadata.Read(item.Path, token);
            return read with { Cover = read.Cover is null ? null : MediaDecorations.Thumbnail(read.Cover) };
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            logger.LogWarning("Tags de droits et pochette illisibles pour le média {MediaId} ({ErrorType}).",
                item.Id, error.GetType().Name);
            return null;
        }
    }
}
