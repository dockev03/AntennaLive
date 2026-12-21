using AntennaLive.Core;
using NAudio.Vorbis;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace AntennaLive.Audio;

internal sealed class DecodedTrack : IAsyncDisposable
{
    // Half a second of stereo PCM, independent of file length.
    private const int Capacity = Player.SampleRate;
    private const int BlockSamples = 2 * 1200;
    private const int ExcerptSeconds = 10;

    /// <summary>La boucle d'intro se décide quand il reste au plus ce nombre de trames à lire avant la fin d'intro.</summary>
    internal const int LoopDecisionFrames = Player.SampleRate / 10;

    /// <summary>Plus courte intro bouclée : en dessous, le décodeur ne suivrait pas sans trou.</summary>
    internal static readonly TimeSpan MinimumIntroLoop = TimeSpan.FromSeconds(1);

    private readonly TaskCompletionSource ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private volatile bool retired;
    private readonly Task worker;
    private volatile PcmBuffer? buffer;
    private volatile bool failed;

    private readonly bool loop;
    private readonly float gain;
    private readonly IntroHold? hold;
    private readonly bool micLoop;
    private readonly TrackProcessor? processor;
    // Master tempo (AUD-19) : correction de hauteur au décodage, pour les titres des lecteurs A/B seulement.
    private readonly PitchCorrector? corrector;
    private readonly float[]? corrected;
    private double correction = 1;
    private double primed = 1;
    // Worker thread only: input frames read in this pass, and the corrector still giving back its last frames.
    private long inputFrames;
    private bool draining;
    // Worker thread only: samples read since the last seek, to stop on an empty file.
    private long readSinceSeek;
    // Worker thread only: intro loop state (MED-09).
    private long loopEnd;
    private long sourceFrames;
    private bool introPassed;
    private bool atLoopPoint;
    // Frames added by intro loops, read by the render and UI threads.
    private long loopFrames;

    private DecodedTrack(string path, FadeSettings fades, PlaybackMarkers markers, PreviewPoint? preview,
        PlaybackDisplay? display, bool loop, float gain, IntroHold? hold, bool micLoop, ProcessingParameters? processing,
        bool ducks, BeatGrid? grid, bool gridReliable, bool tempo)
    {
        Fades = fades;
        Grid = grid;
        GridReliable = grid is not null && gridReliable;
        Display = display;
        this.loop = loop;
        this.gain = float.IsFinite(gain) && gain >= 0 ? gain : 1;
        this.hold = loop || preview.HasValue ? null : hold;
        this.micLoop = micLoop;
        Ducks = ducks;
        if (processing is not null)
            processor = new TrackProcessor(processing);
        if (tempo && !loop && !preview.HasValue)
        {
            corrector = new PitchCorrector();
            corrected = new float[BlockSamples + PitchCorrector.MaxExtraSamples];
        }
        worker = Task.Factory.StartNew(() => Decode(path, markers, preview), CancellationToken.None,
            TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    public PcmBuffer? Buffer => buffer;
    public FadeSettings Fades { get; }
    public bool Closed => worker.IsCompleted;
    // A looping track has no end: the render thread never computes a release against its length.
    public long Length => loop ? long.MaxValue : buffer is { Complete: true } pcm ? pcm.WrittenFrames : expectedFrames + LoopFrames;
    public bool IsLoop => loop;
    public long? FadeOutFrame => fadeOutFrame is long frame ? frame + LoopFrames : null;
    public bool Failed => failed;
    public TimeSpan Duration => duration + LoopTime;
    public TimeSpan? IntroLength => introLength is { } intro ? intro + LoopTime : null;
    public TimeSpan? SegueOffset => segueOffset is { } segue ? segue + LoopTime : null;
    public PlaybackDisplay? Display { get; }
    internal long? RundownId { get; set; }

    /// <summary>Vrai si ce titre peut boucler son intro (fin d'intro assez loin du cue in, lecteur A/B).</summary>
    public bool CanLoopIntro => Volatile.Read(ref loopEnd) > 0;
    public bool MicLoop => micLoop;
    public float Gain => gain;

    /// <summary>Case du cart wall qui baisse les lecteurs A/B et les cartouches tant qu'elle joue (CW-13).</summary>
    public bool Ducks { get; }

    /// <summary>Un traitement par catégorie (AUD-14) est appliqué au décodage.</summary>
    public bool IsProcessed => processor is not null;

    /// <summary>Grille de temps du titre (AUD-17), en temps du fichier ; sert à l'enchaînement calé (AUD-18).</summary>
    public BeatGrid? Grid { get; }
    public bool GridReliable { get; }

    /// <summary>Le titre vu par le calage (AUD-18) : sa trame 0 est le cue in, décalé du temps des boucles d'intro jouées.</summary>
    internal BeatMixTrack BeatTrack => new(Grid, GridReliable, cueIn - LoopTime, Duration, micLoop && CanLoopIntro);

    private TimeSpan cueIn;

    /// <summary>Le titre peut corriger sa hauteur (master tempo, AUD-19).</summary>
    public bool CanCorrectPitch => corrector is not null;

    /// <summary>
    /// Thread du rendu, à chaque bloc : vitesse à laquelle les trames à décoder seront jouées, 1 sans master tempo. Le
    /// décodeur a jusqu'à 0,5 s d'avance : un changement s'entend corrigé après ce délai.
    /// </summary>
    internal void SetCorrection(double speed)
    {
        if (corrector is not null)
            Volatile.Write(ref correction, speed);
    }

    /// <summary>
    /// Thread du rendu, titre pas encore parti : sa vitesse de départ prévue (enchaînement calé, AUD-18). Si le début déjà
    /// décodé a été corrigé pour une autre vitesse, le décodeur le refait.
    /// </summary>
    internal void Prime(double speed)
    {
        if (corrector is null)
            return;
        Volatile.Write(ref correction, speed);
        if (Math.Abs(Volatile.Read(ref primed) - speed) > PrimeTolerance && buffer is not null)
            buffer = null;
    }

    /// <summary>Écart de vitesse sous lequel le début décodé reste bon (environ 3 cents).</summary>
    internal const double PrimeTolerance = 0.002;

    private long LoopFrames => Interlocked.Read(ref loopFrames);
    private TimeSpan LoopTime => TimeSpan.FromSeconds((double)LoopFrames / Player.SampleRate);

    private long expectedFrames;
    private long? fadeOutFrame;
    private TimeSpan duration;
    private TimeSpan? introLength;
    private TimeSpan? segueOffset;

    public static async Task<DecodedTrack> OpenAsync(string path, FadeSettings fades, CancellationToken cancellationToken,
        PlaybackMarkers markers, PreviewPoint? preview, PlaybackDisplay? display, bool loop = false, float gain = 1,
        IntroHold? hold = null, bool micLoop = false, ProcessingParameters? processing = null, bool ducks = false,
        BeatGrid? grid = null, bool gridReliable = false, bool tempo = false)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var track = new DecodedTrack(path, fades, markers, preview, display, loop, gain, hold, micLoop, processing, ducks,
            grid, gridReliable, tempo);
        try
        {
            await track.ready.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            return track;
        }
        catch
        {
            await track.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    // Only the render thread detaches a buffer. The decoder publishes its
    // replacement after seeking and filling it, so old samples cannot leak.
    public void Rewind() => buffer = null;

    // The callback only sets a flag. The worker closes the file itself.
    public void Retire() => retired = true;

    private void Decode(string path, PlaybackMarkers markers, PreviewPoint? preview)
    {
        try
        {
            using var reader = OpenReader(path);
            var (start, end) = PlaybackRange(reader.TotalTime, markers, preview);
            long firstFrame = FadeSettings.Frames(start);
            cueIn = TimeSpan.FromSeconds((double)firstFrame / Player.SampleRate);
            duration = end - start;
            if (RundownTiming.SegueOffset(markers, start, end) is { } segue)
                segueOffset = TimeSpan.FromSeconds((double)(FadeSettings.Frames(start + segue) - firstFrame) / Player.SampleRate);
            if (preview is null && markers.IntroEnd is { } intro && intro > start && intro <= end)
            {
                introLength = intro - start;
                if (hold is not null && intro < end && intro - start >= MinimumIntroLoop)
                    Volatile.Write(ref loopEnd, FadeSettings.Frames(intro) - firstFrame);
            }
            expectedFrames = FadeSettings.Frames(end) - firstFrame;
            long baseLimit = !loop && (preview.HasValue || markers.CueOut == end) ? expectedFrames : long.MaxValue;
            if (preview is null && markers.FadeOut is { } fade && fade >= start && fade < end)
                fadeOutFrame = Math.Min(FadeSettings.Frames(fade) - firstFrame, expectedFrames - 1);

            long startByte = (long)Math.Round(start.TotalSeconds * reader.WaveFormat.SampleRate) * reader.BlockAlign;
            if (startByte > 0)
                reader.Position = startByte;

            var block = new float[BlockSamples];
            while (!retired)
            {
                var source = ConvertToStereo(reader);
                readSinceSeek = sourceFrames = 0;
                introPassed = atLoopPoint = false;
                Interlocked.Exchange(ref loopFrames, 0);
                processor?.Reset();
                corrector?.Reset();
                inputFrames = 0;
                draining = false;
                Volatile.Write(ref primed, Volatile.Read(ref correction));
                long frameLimit = baseLimit;
                var pcm = new PcmBuffer(Capacity + (corrected?.Length ?? 0)); // La même avance qu'un titre sans correction.
                Fill(pcm, ref source, reader, startByte, block, ref frameLimit);
                if (pcm.Drained)
                    throw new InvalidDataException("Empty audio stream.");

                buffer = pcm;
                ready.TrySetResult();
                while (buffer != null && !retired)
                {
                    Thread.Sleep(10);
                    if (atLoopPoint && pcm.UnreadFrames <= LoopDecisionFrames)
                        DecideLoop(ref source, reader, startByte, ref frameLimit);
                    if (!pcm.Complete && !atLoopPoint)
                        Fill(pcm, ref source, reader, startByte, block, ref frameLimit);
                }

                if (!retired)
                    reader.Position = startByte;
            }
        }
        catch (Exception error)
        {
            failed = true;
            ready.TrySetException(error);
        }
    }

    // Decided as late as possible, so a microphone closed during the loop is heard within about 100 ms.
    private void DecideLoop(ref ISampleProvider source, WaveStream reader, long startByte, ref long frameLimit)
    {
        atLoopPoint = false;
        if (hold?.Holds(micLoop) != true)
        {
            introPassed = true;
            return;
        }
        reader.Position = startByte;
        source = ConvertToStereo(reader);
        sourceFrames = 0;
        if (frameLimit != long.MaxValue)
            frameLimit += loopEnd;
        Interlocked.Add(ref loopFrames, loopEnd);
    }

    private static (TimeSpan Start, TimeSpan End) PlaybackRange(TimeSpan duration, PlaybackMarkers markers,
        PreviewPoint? preview)
    {
        var (start, end) = RundownTiming.PlaybackRange(duration, markers);
        if (preview is null or PreviewPoint.Full)
            return (start, end);

        var excerptLength = TimeSpan.FromSeconds(ExcerptSeconds);
        start = preview switch
        {
            PreviewPoint.Start => start,
            PreviewPoint.End => end - start > excerptLength ? end - excerptLength : start,
            PreviewPoint.IntroEnd when markers.IntroEnd is { } introEnd && introEnd >= start && introEnd < end => introEnd,
            _ => throw new ArgumentOutOfRangeException(nameof(preview), "Preview position is unavailable.")
        };
        return (start, end - start > excerptLength ? start + excerptLength : end);
    }

    private void Fill(PcmBuffer pcm, ref ISampleProvider source, WaveStream reader, long startByte, float[] block,
        ref long frameLimit)
    {
        if (draining)
        {
            Drain(pcm);
            return;
        }
        long remaining = frameLimit - inputFrames;
        int room = corrected?.Length ?? block.Length;
        while (remaining > 0 && pcm.Free >= room && !retired)
        {
            long untilLoop = loopEnd > 0 && !introPassed ? loopEnd - sourceFrames : long.MaxValue;
            if (untilLoop <= 0)
            {
                atLoopPoint = true;
                return;
            }
            int count = 2 * (int)Math.Min(Math.Min(remaining, untilLoop), block.Length / 2);
            int read = source.Read(block.AsSpan(0, count));
            if (read == 0)
            {
                // Loop: seek back and keep writing into the same ring, so the render thread never sees an end.
                if (loop && readSinceSeek > 0)
                {
                    reader.Position = startByte;
                    source = ConvertToStereo(reader);
                    readSinceSeek = 0;
                    continue;
                }
                EndInput(pcm);
                return;
            }
            readSinceSeek += read;
            if ((read & 1) != 0)
                throw new InvalidDataException("Incomplete stereo frame.");
            var written = block.AsSpan(0, read);
            if (gain != 1)
            {
                foreach (ref float sample in written)
                    sample *= gain;
            }
            processor?.Process(written);
            if (corrector is null)
                pcm.Write(written);
            else
                pcm.Write(corrected.AsSpan(0, corrector.Process(written, corrected, Volatile.Read(ref correction))));
            sourceFrames += read / 2;
            inputFrames += read / 2;
            remaining -= read / 2;
        }
        if (remaining == 0)
            EndInput(pcm);
    }

    private void EndInput(PcmBuffer pcm)
    {
        if (corrector is null)
        {
            pcm.Finish();
            return;
        }
        corrector.Finish();
        draining = true;
        Drain(pcm);
    }

    // Les dernières trames retenues par le correcteur (son avance de lecture), puis la fin.
    private void Drain(PcmBuffer pcm)
    {
        while (!retired && pcm.Free >= corrected!.Length)
        {
            pcm.Write(corrected.AsSpan(0, corrector!.Flush(corrected, Volatile.Read(ref correction))));
            if (corrector.Drained)
            {
                draining = false;
                pcm.Finish();
                return;
            }
        }
    }

    internal static WaveStream OpenReader(string path)
    {
        return Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".wav" => new WaveFileReader(path),
            ".ogg" => new VorbisWaveReader(path),
            _ when OperatingSystem.IsWindows() => new MediaFoundationReader(path),
            _ => throw new PlatformNotSupportedException()
        };
    }

    internal static ISampleProvider ConvertToStereo(WaveStream reader)
    {
        ISampleProvider source = reader.ToSampleProvider();
        if (source.WaveFormat.Channels is not (1 or 2))
            throw new NotSupportedException("Expected mono or stereo.");
        if (source.WaveFormat.SampleRate != Player.SampleRate)
            source = new WdlResamplingSampleProvider(source, Player.SampleRate);
        return source.WaveFormat.Channels == 1 ? source.ToStereo(1, 1) : source;
    }

    public ValueTask DisposeAsync()
    {
        Retire();
        return new ValueTask(worker);
    }
}
