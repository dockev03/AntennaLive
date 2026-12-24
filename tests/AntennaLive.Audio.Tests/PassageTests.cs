using System.Runtime.InteropServices;
using NAudio.Wave;
using Xunit;

namespace AntennaLive.Audio.Tests;

/// <summary>Durée réellement entendue de chaque passage (POR-05), mesurée dans le rendu.</summary>
[Collection(nameof(RenderProbe))]
public sealed class PassageTests : IAsyncDisposable
{
    private const int Block = 480;
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();
    private readonly StudioPlayers studio = new();
    private readonly float[] block = new float[Block * RoutingMatrix.ChannelCount];

    [Fact]
    public async Task PauseKeepsThePassageAndIsNotCounted()
    {
        await PlayAsync(.2);
        Render(5);
        var start = ReadStart();
        Assert.Equal((start.Passage, 5L * Block), (Deck.Snapshot.Passage, Deck.Snapshot.Heard));
        Assert.True(Deck.TryPause());
        Render(10);
        Assert.False(studio.Starts.TryReadEnd(out _));
        Assert.True(Deck.TryPlay());
        Render(20);

        Assert.Equal(new PlaybackEnd(start.Passage, 20 * Block), ReadEnd());
        Assert.False(studio.Starts.TryRead(out _));
        Assert.Equal(0, Deck.Snapshot.Passage);
    }

    [Fact]
    public async Task StopEndsThePassageAndTheReplayIsAnother()
    {
        await PlayAsync(1);
        Render(3);
        var first = ReadStart();
        await ReplayAsync();
        Assert.Equal(new PlaybackEnd(first.Passage, 3 * Block), ReadEnd());
        var second = ReadStart();
        Assert.NotEqual(first.Passage, second.Passage);

        long heard = Deck.Snapshot.Heard;
        // Remplacé par un autre son : le deuxième passage finit là.
        await PlayAsync(1);
        Render(1);
        Assert.Equal(new PlaybackEnd(second.Passage, heard), ReadEnd());
    }

    [Fact]
    public async Task SpeedChangesTheHeardLength()
    {
        await PlayAsync(1, start: false);
        Render(1); // Le titre est chargé : la vitesse vaut pour lui.
        Deck.Speed = 1.08;
        Assert.True(Deck.TryPlay());
        for (int i = 0; i < 120; i++)
        {
            Render(1);
            await Task.Delay(1);
        }
        Assert.InRange(ReadEnd().Heard, Player.SampleRate / 1.08 - 2 * Block, Player.SampleRate / 1.08 + 2 * Block);
    }

    [Fact]
    public async Task OnAirIsMarkedWhenTheSoundStarts()
    {
        await PlayAsync(1);
        Render(1);
        studio.Starts.OnAir = true;
        Assert.False(ReadStart().OnAir);
        await ReplayAsync();
        Assert.True(ReadStart().OnAir);
    }

    [Fact]
    public async Task AFullPassageDoesNotAllocateInTheCallback()
    {
        await PlayAsync(.05);
        long allocated = await RenderProbe.MeasureAsync(() => studio.Read([]), () => Render(10));
        Assert.Equal(0, allocated);
        Assert.Equal(5 * Block, ReadEnd().Heard);
    }

    private Player Deck => studio[PlayerId.DeckA];

    private async Task PlayAsync(double seconds, bool start = true)
    {
        string path = Path.Combine(directory.FullName, Guid.NewGuid() + ".wav");
        using (var writer = new WaveFileWriter(path, WaveFormat.CreateIeeeFloatWaveFormat(Player.SampleRate, 2)))
        {
            var samples = new float[(int)(seconds * Player.SampleRate) * 2];
            Array.Fill(samples, .25f);
            writer.WriteSamples(samples, 0, samples.Length);
        }
        await Deck.LoadAsync(path, default, FadeSettings.None, new("Titre"));
        if (start)
            Assert.True(Deck.TryPlay());
    }

    // Après un stop, le décodeur reprend le titre au début hors du rendu : le nouveau départ attend ses trames.
    private async Task ReplayAsync()
    {
        Assert.True(Deck.TryStop());
        Assert.True(Deck.TryPlay());
        for (int i = 0; i < 1000; i++)
        {
            Render(1);
            if (Deck.Snapshot is { Passage: not 0, State: PlayerState.Playing })
                return;
            await Task.Delay(5);
        }
        Assert.Fail("Le titre n'est pas reparti.");
    }

    private void Render(int blocks)
    {
        for (int i = 0; i < blocks; i++)
            studio.Read(MemoryMarshal.AsBytes(block.AsSpan()));
    }

    private PlaybackStart ReadStart()
    {
        Assert.True(studio.Starts.TryRead(out var start));
        return start;
    }

    private PlaybackEnd ReadEnd()
    {
        Assert.True(studio.Starts.TryReadEnd(out var end));
        return end;
    }

    public async ValueTask DisposeAsync()
    {
        await studio.DisposeAsync();
        directory.Delete(recursive: true);
    }
}
