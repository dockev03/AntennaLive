using System.Collections.Concurrent;
using AntennaLive.Audio;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace AntennaLive.App.Tests;

/// <summary>
/// Retour H24 (AZC-12, ADR-48) : déclenchement au fader de la tranche d'écoute ou au PFL, états de connexion et alerte
/// de perte, à l'horloge manuelle. Une règle de timing par test.
/// </summary>
public sealed class H24ReturnServiceTests
{
    private const int ListenChannel = 25;
    private static readonly Uri Stream = new("http://radio.test/listen/radio/radio.mp3");

    [Fact]
    public async Task RaisingTheFaderConnectsOnTheDedicatedPairWithoutAlert()
    {
        await using var rig = await Rig.StartAsync();
        Assert.Equal(H24ReturnStatus.Off, rig.Service.Snapshot.Status);
        Assert.Null(rig.Studio.Players.H24Return.Route);

        rig.Raise();
        Assert.Equal(H24ReturnStatus.Connecting, rig.Service.Snapshot.Status);
        Assert.True(rig.Service.Snapshot.Fader);
        var route = rig.Studio.Players.H24Return.Route!;
        Assert.Equal(H24ReturnSettings.DefaultPair, route.Pair);
        Assert.False(route.Pfl);

        // Flux lent : « Connexion en cours » tient jusqu'au délai de connexion, sans alerte de perte.
        await rig.ConnectedAsync(1);
        rig.Advance(H24ReturnService.ConnectTimeout.TotalSeconds - .1);
        Assert.Equal(H24ReturnStatus.Connecting, rig.Service.Snapshot.Status);
    }

    [Fact]
    public async Task DecodedSoundLightsTheReceptionLight()
    {
        await using var rig = await Rig.StartAsync();
        rig.Raise();
        await rig.ReceiveAsync(1);
        Assert.Equal(H24ReturnStatus.Receiving, rig.Service.Snapshot.Status);
    }

    [Fact]
    public async Task AnInitialFailureIsShownAndRetriedEveryFiveSeconds()
    {
        await using var rig = await Rig.StartAsync();
        rig.Decoders.Refuse = true;
        rig.Raise();
        await FaderStudio.UntilAsync(() => rig.Studio.Players.H24Return.Route?.Stream.Ended == true, "refus");
        rig.Advance(0);
        Assert.Equal(H24ReturnStatus.Failed, rig.Service.Snapshot.Status);
        Assert.Null(rig.Studio.Players.H24Return.Route);
        Assert.Equal(1, rig.Decoders.Attempts);

        rig.Advance(H24ReturnService.RetryDelay.TotalSeconds - .1);
        Assert.Equal(1, rig.Decoders.Attempts);
        rig.Decoders.Refuse = false;
        rig.Advance(.1);
        await rig.ConnectedAsync(1); // Le premier essai, refusé, n'a ouvert aucun flux.
        Assert.Equal(2, rig.Decoders.Attempts);
        Assert.Equal(H24ReturnStatus.Failed, rig.Service.Snapshot.Status); // L'échec reste affiché jusqu'au son.
        await rig.ReceiveAsync(1);
        Assert.Equal(H24ReturnStatus.Receiving, rig.Service.Snapshot.Status);
    }

    [Fact]
    public async Task NoSoundWithinTheConnectionDelayIsAFailure()
    {
        await using var rig = await Rig.StartAsync();
        rig.Raise();
        await rig.ConnectedAsync(1);
        rig.Advance(H24ReturnService.ConnectTimeout.TotalSeconds);
        Assert.Equal(H24ReturnStatus.Failed, rig.Service.Snapshot.Status);
        await FaderStudio.UntilAsync(() => rig.Decoders.Last.Disposed, "connexion abandonnée");
    }

    [Fact]
    public async Task LossIsAlertedThreeSecondsAfterTheLastSoundThenReconnected()
    {
        await using var rig = await Rig.StartAsync();
        rig.Raise();
        await rig.ReceiveAsync(1);

        rig.Advance(H24ReturnService.LossDelay.TotalSeconds - .1);
        Assert.Equal(H24ReturnStatus.Receiving, rig.Service.Snapshot.Status);
        rig.Advance(.1);
        Assert.Equal(H24ReturnStatus.Lost, rig.Service.Snapshot.Status);
        Assert.Null(rig.Studio.Players.H24Return.Route);

        rig.Advance(H24ReturnService.RetryDelay.TotalSeconds - .1);
        Assert.Equal(1, rig.Decoders.Attempts);
        rig.Advance(.1);
        await rig.ConnectedAsync(2);
        Assert.Equal(H24ReturnStatus.Lost, rig.Service.Snapshot.Status); // L'alerte tient pendant la reconnexion.
        await rig.ReceiveAsync(2);
        Assert.Equal(H24ReturnStatus.Receiving, rig.Service.Snapshot.Status);
    }

    [Fact]
    public async Task AStreamThatEndsDuringListeningIsALoss()
    {
        await using var rig = await Rig.StartAsync();
        rig.Raise();
        await rig.ReceiveAsync(1);
        rig.Decoders.Last.End();
        await FaderStudio.UntilAsync(() => rig.Studio.Players.H24Return.Route?.Stream.Ended == true, "fin du flux");
        rig.Advance(0);
        Assert.Equal(H24ReturnStatus.Lost, rig.Service.Snapshot.Status);
    }

    [Fact]
    public async Task LoweringTheFaderStopsTheReturnUnlessPflIsOn()
    {
        await using var rig = await Rig.StartAsync();
        rig.Raise();
        await rig.ReceiveAsync(1);
        Assert.True(rig.Service.SetPfl(true));
        var route = rig.Studio.Players.H24Return.Route!;
        Assert.True(route.Pfl);
        Assert.Equal(H24ReturnSettings.DefaultPair, route.Pair);

        await rig.LowerAsync();
        route = rig.Studio.Players.H24Return.Route!;
        Assert.Equal(0, route.Pair); // Plus rien vers la tranche d'écoute studio, le casque continue.
        Assert.True(route.Pfl);
        Assert.Equal(H24ReturnStatus.Receiving, rig.Service.Snapshot.Status);

        Assert.True(rig.Service.SetPfl(false));
        Assert.Equal(H24ReturnStatus.Off, rig.Service.Snapshot.Status);
        Assert.Null(rig.Studio.Players.H24Return.Route);
        await FaderStudio.UntilAsync(() => rig.Decoders.Last.Disposed, "flux fermé");
    }

    [Fact]
    public async Task PflAloneListensWithoutAConsoleChannel()
    {
        await using var rig = await Rig.StartAsync(channel: null);
        Assert.True(rig.Service.SetPfl(true));
        Assert.Equal(H24ReturnStatus.Connecting, rig.Service.Snapshot.Status);
        Assert.Null(rig.Service.Snapshot.Fader);
        var route = rig.Studio.Players.H24Return.Route!;
        Assert.Equal(0, route.Pair);
        Assert.True(route.Pfl);
    }

    [Fact]
    public async Task ATitlePreviewSwitchesThePflReturnOff()
    {
        await using var rig = await Rig.StartAsync(channel: null);
        Assert.True(rig.Service.SetPfl(true));
        await rig.Studio.Output.PreviewAsync(rig.Studio.WriteWave(2), default, PreviewPoint.Full, default);
        await FaderStudio.UntilAsync(() => rig.Studio.IsPlaying(PlayerId.Preview), "PFL du titre");
        rig.Advance(0);
        Assert.False(rig.Service.Snapshot.Pfl);
        Assert.Equal(H24ReturnStatus.Off, rig.Service.Snapshot.Status);
        Assert.Null(rig.Studio.Players.H24Return.Route);
    }

    [Fact]
    public async Task WithoutAListeningOutputThePflIsRefused()
    {
        await using var rig = await Rig.StartAsync(online: false);
        Assert.False(rig.Service.Snapshot.CanPfl);
        Assert.False(rig.Service.SetPfl(true));
        rig.Raise();
        Assert.Equal(H24ReturnStatus.Off, rig.Service.Snapshot.Status); // Pas de sortie : le retour reste coupé.
    }

    [Fact]
    public async Task TheInternalMixHasNoConsolePairForTheReturn()
    {
        await using var rig = await Rig.StartAsync(xUsb: false);
        rig.Raise();
        Assert.Equal(H24ReturnStatus.Off, rig.Service.Snapshot.Status);
        Assert.False(rig.Service.SetPfl(true)); // Aucun casque choisi.
    }

    [Fact]
    public async Task AChannelThatDrivesAPlayerNeverStartsTheReturn()
    {
        await using var rig = await Rig.StartAsync(channel: 9);
        rig.Studio.Console.Fader(9, .75f);
        rig.Advance(0);
        Assert.Null(rig.Service.Snapshot.Fader);
        Assert.Equal(H24ReturnStatus.Off, rig.Service.Snapshot.Status);
    }

    [Fact]
    public async Task ChangingTheStreamReconnectsFromScratch()
    {
        await using var rig = await Rig.StartAsync();
        rig.Raise();
        await rig.ReceiveAsync(1);
        await rig.Preferences.SaveAsync(new H24ReturnSettings(new Uri("https://autre.test/radio.aac"), ListenChannel), default);
        rig.Advance(0);
        Assert.Equal(H24ReturnStatus.Connecting, rig.Service.Snapshot.Status);
        await rig.ConnectedAsync(2);
        Assert.Equal("autre.test", rig.Decoders.LastSource!.Host);
        await FaderStudio.UntilAsync(() => rig.Decoders.First.Disposed, "ancien flux fermé");
    }

    [Fact]
    public async Task ClearingTheStreamStopsEverything()
    {
        await using var rig = await Rig.StartAsync();
        rig.Raise();
        await rig.ReceiveAsync(1);
        await rig.Preferences.SaveAsync(new H24ReturnSettings(null, ListenChannel), default);
        rig.Advance(0);
        Assert.Equal(H24ReturnStatus.Off, rig.Service.Snapshot.Status);
        Assert.False(rig.Service.Snapshot.IsConfigured);
        Assert.Null(rig.Studio.Players.H24Return.Route);
    }

    private sealed class Rig : IAsyncDisposable
    {
        private Rig(FaderStudio studio, H24ReturnPreferences preferences)
        {
            Studio = studio;
            Preferences = preferences;
            Service = new H24ReturnService(preferences, studio.Channels, studio.Preferences, studio.Console, studio.Players,
                studio.Output, Decoders.Open, Time, NullLogger<H24ReturnService>.Instance);
        }

        public FaderStudio Studio { get; }
        public H24ReturnPreferences Preferences { get; }
        public ManualTime Time { get; } = new();
        public Decoders Decoders { get; } = new();
        public H24ReturnService Service { get; }

        public static async Task<Rig> StartAsync(bool xUsb = true, bool online = true, int? channel = ListenChannel)
        {
            var studio = new FaderStudio(xUsb: xUsb);
            await studio.StartAsync(online);
            var preferences = new H24ReturnPreferences(studio.Settings);
            await preferences.SaveAsync(new H24ReturnSettings(Stream, channel), default);
            var rig = new Rig(studio, preferences);
            rig.Service.Evaluate();
            return rig;
        }

        public void Advance(double seconds)
        {
            Time.Advance(seconds);
            Service.Evaluate();
        }

        public void Raise()
        {
            Studio.Console.Fader(ListenChannel, .75f);
            Service.Evaluate();
        }

        public async Task LowerAsync()
        {
            Studio.Console.Fader(ListenChannel, 0);
            await FaderStudio.UntilAsync(() => Studio.Channels.IsRaised(ListenChannel) == false, "fader baissé");
            Service.Evaluate();
        }

        public Task ConnectedAsync(int attempts) =>
            FaderStudio.UntilAsync(() => Decoders.Opened >= attempts, $"connexion {attempts}");

        /// <summary>Son décodé sur la connexion <paramref name="attempt"/>, puis relecture par le service.</summary>
        public async Task ReceiveAsync(int attempt)
        {
            await ConnectedAsync(attempt);
            Decoders.Last.Push();
            await FaderStudio.UntilAsync(() => Studio.Players.H24Return.Route?.Stream.LastAudio is not null, "son décodé");
            Service.Evaluate();
        }

        public async ValueTask DisposeAsync()
        {
            await Service.StopAsync(default);
            Service.Dispose();
            await Studio.DisposeAsync();
        }
    }

    /// <summary>Connexions sans réseau : chaque flux attend le son poussé par le test.</summary>
    private sealed class Decoders
    {
        private readonly ConcurrentQueue<Decoder> opened = new();
        private int attempts;

        public bool Refuse { get; set; }
        public int Attempts => Volatile.Read(ref attempts);
        public int Opened => opened.Count;
        public Decoder First => opened.First();
        public Decoder Last => opened.Last();
        public Uri? LastSource { get; private set; }

        public IStreamDecoder Open(Uri source, CancellationToken token)
        {
            Interlocked.Increment(ref attempts);
            LastSource = source;
            if (Refuse)
                throw new HttpRequestException("refused");
            var decoder = new Decoder(token);
            opened.Enqueue(decoder);
            return decoder;
        }
    }

    private sealed class Decoder(CancellationToken token) : IStreamDecoder
    {
        private readonly BlockingCollection<int> pending = new();
        private int left;

        public bool Disposed { get; private set; }

        public void Push() => pending.Add(Player.SampleRate / 10);

        public void End() => pending.CompleteAdding();

        public int Read(Span<float> stereo)
        {
            if (left == 0 && !pending.TryTake(out left, Timeout.Infinite, token))
                return 0;
            int frames = Math.Min(left, stereo.Length / 2);
            stereo[..(2 * frames)].Fill(.25f);
            left -= frames;
            return 2 * frames;
        }

        public void Dispose() => Disposed = true;
    }
}
