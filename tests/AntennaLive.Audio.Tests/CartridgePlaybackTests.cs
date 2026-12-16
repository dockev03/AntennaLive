using System.Runtime.InteropServices;
using NAudio.Wave;
using Xunit;

namespace AntennaLive.Audio.Tests;

// Cartoucheur (CAR-01, CAR-03) : un lecteur dédié par cartouche, chargé à l'avance, sur sa propre paire USB.
// Le temps se compte en trames rendues, jamais en temps réel.
public sealed class CartridgePlaybackTests : IAsyncDisposable
{
    private const int Stride = RoutingMatrix.ChannelCount;
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();
    private readonly StudioPlayers studio = new();

    // Paires par défaut : cartouche 1 = canaux 13/14, cartouche 2 = 15/16 (index 12 et 14, base zéro).
    private static int Left(PlayerId id) => RoutingMatrix.Default[id] - 1;

    [Fact]
    public async Task ALoadedCartridgeIsSilentUntilPlayThenStartsAtFullGainOnItsOwnPair()
    {
        var player = studio[PlayerId.Cartridge1];
        await player.LoadAsync(Constant(.5f), default, FadeSettings.None);
        var idle = Render(256);
        Assert.Equal(PlayerState.Loaded, player.Snapshot.State);
        Assert.All(idle, sample => Assert.Equal(0, sample));

        Assert.True(player.TryPlay());
        var output = await RenderUntilPlayingAsync(PlayerId.Cartridge1);

        int left = Left(PlayerId.Cartridge1);
        int first = FirstSounding(output, left);
        Assert.Equal(.5f, output[first * Stride + left], 4);
        Assert.Equal(.5f, output[first * Stride + left + 1], 4);
        Assert.Equal(0, output[first * Stride]); // les paires du conducteur restent muettes
    }

    [Fact]
    public async Task PauseHoldsThePositionAndPlayResumesFromThere()
    {
        var player = studio[PlayerId.Cartridge1];
        await player.LoadAsync(Constant(.5f, 48000 * 4), default, FadeSettings.None);
        player.TryPlay();
        await RenderUntilPlayingAsync(PlayerId.Cartridge1);

        Assert.True(player.TryPause());
        Render(64);
        long held = player.Snapshot.Frames;
        Assert.Equal(PlayerState.Paused, player.Snapshot.State);
        var silent = Render(512);
        Assert.All(silent, sample => Assert.Equal(0, sample));
        Assert.Equal(held, player.Snapshot.Frames);

        Assert.True(player.TryPlay());
        Render(512);
        Assert.Equal(PlayerState.Playing, player.Snapshot.State);
        Assert.True(player.Snapshot.Frames > held);
    }

    [Fact]
    public async Task StopAfterTheEndRewindsTheCartridgeToReadyAndItReplaysFromTheStart()
    {
        var player = studio[PlayerId.Cartridge1];
        await player.LoadAsync(Ramp(2000), default, FadeSettings.None);
        player.TryPlay();
        for (int attempt = 0; attempt < 500 && player.Snapshot.State != PlayerState.Played; attempt++)
        {
            Render(512);
            await Task.Delay(2);
        }
        Assert.Equal(PlayerState.Played, player.Snapshot.State);

        Assert.True(player.TryStop());
        Render(64);
        Assert.Equal(PlayerState.Loaded, player.Snapshot.State);
        Assert.Equal(0, player.Snapshot.Frames);

        player.TryPlay();
        var output = await RenderUntilPlayingAsync(PlayerId.Cartridge1);
        int left = Left(PlayerId.Cartridge1);
        Assert.True(output[FirstSounding(output, left) * Stride + left] < .05f);
    }

    [Fact]
    public async Task TwoCartridgesSoundTogetherEachOnItsOwnPair()
    {
        await studio[PlayerId.Cartridge1].LoadAsync(Constant(.25f), default, FadeSettings.None);
        await studio[PlayerId.Cartridge2].LoadAsync(Constant(.5f), default, FadeSettings.None);
        studio[PlayerId.Cartridge1].TryPlay();
        studio[PlayerId.Cartridge2].TryPlay();
        var output = await RenderUntilPlayingAsync(PlayerId.Cartridge1, PlayerId.Cartridge2);

        int one = Left(PlayerId.Cartridge1), two = Left(PlayerId.Cartridge2);
        int frame = Math.Max(FirstSounding(output, one), FirstSounding(output, two));
        Assert.Equal(.25f, output[frame * Stride + one], 4);
        Assert.Equal(.5f, output[frame * Stride + two], 4);
        Assert.NotEqual(one, two);
    }

    [Fact]
    public async Task UnloadEmptiesTheCartridgeAndSilencesItsPair()
    {
        var player = studio[PlayerId.Cartridge3];
        await player.LoadAsync(Constant(.5f), default, FadeSettings.None);
        player.TryPlay();
        await RenderUntilPlayingAsync(PlayerId.Cartridge3);

        await player.UnloadAsync();
        var output = Render(256);
        Assert.Equal(PlayerState.Empty, player.Snapshot.State);
        Assert.All(output, sample => Assert.Equal(0, sample));
    }

    [Fact]
    public async Task TheCartridgeSnapshotCarriesTheDisplayGivenAtLoad()
    {
        var display = new PlaybackDisplay("Interview", "Invité", "#52E1BE");
        var player = studio[PlayerId.Cartridge1];
        await player.LoadAsync(Constant(.5f, 48000 * 2), default, FadeSettings.None, display);
        Render(64);
        Assert.Same(display, player.Snapshot.Display);
        Assert.Equal(TimeSpan.FromSeconds(2), player.Snapshot.Duration);
    }

    private float[] Render(int frames)
    {
        var output = new float[Stride * frames];
        studio.Read(MemoryMarshal.AsBytes(output.AsSpan()));
        return output;
    }

    // Le décodeur remplit son anneau en arrière-plan : on rend des blocs jusqu'à ce que tous les lecteurs avancent.
    private async Task<float[]> RenderUntilPlayingAsync(params PlayerId[] ids)
    {
        float[] block = Render(256);
        for (int attempt = 0; attempt < 500 && ids.Any(id => studio[id].Snapshot.Frames == 0); attempt++)
        {
            await Task.Delay(2);
            block = Render(256);
        }
        Assert.All(ids, id => Assert.True(studio[id].Snapshot.Frames > 0));
        // Dernier bloc rendu : tous les lecteurs y sonnent déjà.
        return block;
    }

    private static int FirstSounding(float[] output, int left)
    {
        for (int frame = 0; frame < output.Length / Stride; frame++)
        {
            if (output[frame * Stride + left] != 0)
                return frame;
        }
        throw new Xunit.Sdk.XunitException("Aucun son sur la paire.");
    }

    private string Constant(float value, int frames = 48000) => Write(_ => value, frames);

    private string Ramp(int frames) => Write(frame => .5f * (frame + 1) / frames, frames);

    private string Write(Func<int, float> sample, int frames)
    {
        var path = Path.Combine(directory.FullName, $"{Guid.NewGuid()}.wav");
        using var writer = new WaveFileWriter(path, WaveFormat.CreateIeeeFloatWaveFormat(Player.SampleRate, 2));
        for (int i = 0; i < frames; i++)
        {
            writer.WriteSample(sample(i));
            writer.WriteSample(sample(i));
        }
        return path;
    }

    public async ValueTask DisposeAsync()
    {
        await studio.DisposeAsync();
        directory.Delete(true);
    }
}
