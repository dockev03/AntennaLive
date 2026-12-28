using System.IO;
using System.Security.Cryptography;
using AntennaLive.Audio;
using AntennaLive.Integrations.Portal;

namespace AntennaLive.App;

/// <summary>Source momentanément illisible, avec le texte à montrer à l'animateur.</summary>
internal sealed class AirSourceException(string message) : Exception(message);

/// <summary>
/// Archive de l'antenne du portail (ANI-14), derrière la même interface que le tampon local. Le MP3 du passage demandé
/// est téléchargé, rangé en WAV d'une minute puis relu comme le tampon. Rien n'est lu sans demande de l'animateur, et
/// rien ici ne touche l'antenne.
/// </summary>
internal sealed class PortalAirSource : IAirSource
{
    private static readonly TimeSpan ShortestSpan = TimeSpan.FromMilliseconds(100);

    private readonly PortalPreferences preferences;
    private readonly PortalClient client;
    private readonly string folder;

    public PortalAirSource(PortalPreferences preferences, PortalClient client, string folder)
    {
        this.preferences = preferences;
        this.client = client;
        this.folder = folder;
        Delete(folder); // Restes d'un arrêt brutal.
    }

    public bool IsAvailable => preferences.Current.IsPaired;

    public async Task<AirRange?> GetRangeAsync(CancellationToken token)
    {
        var (address, secret) = Link();
        var answer = await client.ArchiveAsync(address, secret, null, null, token);
        return Read(answer) is { Oldest: { } oldest, Newest: { } newest } ? new(oldest.UtcDateTime, newest.UtcDateTime) : null;
    }

    public async Task<IAirPassage> OpenAsync(DateTime fromUtc, DateTime toUtc, CancellationToken token)
    {
        var (address, secret) = Link();
        DateTimeOffset from = Millisecond(fromUtc), to = Millisecond(toUtc);
        var archive = Read(await client.ArchiveAsync(address, secret, from, to, token));
        string cache = Path.Combine(folder, Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(cache);
            string download = Path.Combine(cache, "download.mp3");
            foreach (var span in archive.Spans)
            {
                if (span.End - span.Start < ShortestSpan)
                    continue;
                var status = await client.ArchiveAudioAsync(address, secret, span.Start, span.End, download, token);
                if (status == PortalCall.Conflict)
                    continue; // Purgé entre la liste et la lecture : un trou.
                Check(status);
                await Task.Run(() => AirBuffer.Import(download, span.Start.UtcDateTime, cache, token), token);
                File.Delete(download);
            }
            var inner = await new LocalAirSource(cache).OpenAsync(fromUtc, toUtc, token);
            return new Passage(inner, cache, Gaps(inner, archive.Fallbacks));
        }
        catch
        {
            Delete(cache);
            throw;
        }
    }

    // Le repli garde son son, mais ce n'est pas l'antenne : grisé comme un trou.
    private static IReadOnlyList<AirGap> Gaps(IAirPassage passage, IReadOnlyList<PortalPeriod> fallbacks)
    {
        List<AirGap> gaps = [.. passage.Gaps];
        foreach (var period in fallbacks)
        {
            var start = period.Start.UtcDateTime - passage.StartUtc;
            var end = period.End.UtcDateTime - passage.StartUtc;
            if (start < TimeSpan.Zero)
                start = TimeSpan.Zero;
            if (end > passage.Duration)
                end = passage.Duration;
            if (end > start)
                gaps.Add(new(start, end));
        }
        return [.. gaps.OrderBy(gap => gap.Start)];
    }

    private (Uri Address, string Secret) Link()
    {
        var settings = preferences.Current;
        if (!settings.IsPaired)
            throw new AirSourceException(AirReplayText.PortalNotPaired);
        try
        {
            return (settings.Address!, preferences.ReadToken(settings));
        }
        catch (CryptographicException)
        {
            throw new AirSourceException(AirReplayText.PortalRevoked);
        }
    }

    private static PortalArchive Read(PortalArchiveResult answer)
    {
        Check(answer.Status);
        return answer.Archive!;
    }

    private static void Check(PortalCall status)
    {
        if (status != PortalCall.Ok)
        {
            throw new AirSourceException(status switch
            {
                PortalCall.Unauthorized => AirReplayText.PortalRevoked,
                PortalCall.NotFound => AirReplayText.PortalOutdated,
                PortalCall.Unreachable => AirReplayText.PortalUnreachable,
                _ => AirReplayText.PortalError
            });
        }
    }

    // Le contrat est à la milliseconde.
    private static DateTimeOffset Millisecond(DateTime utc) =>
        new(utc.Ticks - utc.Ticks % TimeSpan.TicksPerMillisecond, TimeSpan.Zero);

    private static void Delete(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Encore ouvert : effacé au prochain démarrage.
        }
    }

    /// <summary>Ses fichiers partent quand il est abandonné, mais jamais sous un export en cours.</summary>
    private sealed class Passage(IAirPassage inner, string cache, IReadOnlyList<AirGap> gaps) : IAirPassage, IDisposable
    {
        private readonly object sync = new();
        private int exports;
        private bool disposed;

        public DateTime StartUtc => inner.StartUtc;
        public TimeSpan Duration => inner.Duration;
        public Core.WaveformPeaks? Peaks => inner.Peaks;
        public IReadOnlyList<AirGap> Gaps => gaps;

        public async Task ExportAsync(TimeSpan from, TimeSpan to, string path, CancellationToken token)
        {
            lock (sync)
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                exports++;
            }
            try
            {
                await inner.ExportAsync(from, to, path, token);
            }
            finally
            {
                lock (sync)
                {
                    if (--exports == 0 && disposed)
                        Delete(cache);
                }
            }
        }

        public void Dispose()
        {
            lock (sync)
            {
                disposed = true;
                if (exports == 0)
                    Delete(cache);
            }
        }
    }
}
