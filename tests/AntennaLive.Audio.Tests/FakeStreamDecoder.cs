using System.Collections.Concurrent;

namespace AntennaLive.Audio.Tests;

/// <summary>
/// Flux réseau sans réseau (AZC-12) : le test pousse des durées de son à un niveau constant. Sans son en attente, la
/// lecture bloque comme un flux muet ; elle s'arrête à l'arrêt de la connexion, ou rend la fin du flux après <see cref="End"/>.
/// </summary>
internal sealed class FakeStreamDecoder(CancellationToken token, float level = FakeStreamDecoder.Level) : IStreamDecoder
{
    public const float Level = .25f;
    private readonly BlockingCollection<int> pending = new();
    private int left;

    public bool Disposed { get; private set; }

    public void Push(double seconds) => pending.Add((int)(seconds * Player.SampleRate));

    public void End() => pending.CompleteAdding();

    public int Read(Span<float> stereo)
    {
        if (left == 0)
        {
            if (!pending.TryTake(out left, Timeout.Infinite, token))
                return 0;
        }
        int frames = Math.Min(left, stereo.Length / 2);
        stereo[..(2 * frames)].Fill(level);
        left -= frames;
        return 2 * frames;
    }

    public void Dispose() => Disposed = true;

    /// <summary>Fabrique qui garde chaque décodeur ouvert, dans l'ordre des connexions.</summary>
    public sealed class Factory
    {
        private readonly ConcurrentQueue<FakeStreamDecoder> opened = new();

        public int Opened => opened.Count;
        public bool Refuse { get; set; }
        public FakeStreamDecoder Last => opened.Last();

        public IStreamDecoder Open(Uri source, CancellationToken token)
        {
            if (Refuse)
                throw new HttpRequestException("refused");
            var decoder = new FakeStreamDecoder(token);
            opened.Enqueue(decoder);
            return decoder;
        }
    }

    public static async Task UntilAsync(Func<bool> condition, string what)
    {
        for (int i = 0; i < 500; i++)
        {
            if (condition())
                return;
            await Task.Delay(10);
        }
        Xunit.Assert.Fail($"Non atteint en 5 s : {what}.");
    }

    /// <summary>Connexion dont <paramref name="seconds"/> de son sont déjà décodées.</summary>
    public static async Task<H24Stream> PrimedAsync(double seconds = 2)
    {
        var factory = new Factory();
        var stream = new H24Stream(new Uri("http://radio.test/listen/radio/radio.mp3"), factory.Open, TimeProvider.System);
        stream.Start();
        await UntilAsync(() => factory.Opened == 1, "connexion");
        factory.Last.Push(seconds);
        await UntilAsync(() => stream.BufferedFrames >= (long)(seconds * Player.SampleRate), "son décodé");
        return stream;
    }
}
