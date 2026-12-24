using System.Runtime.InteropServices;
using NAudio.Wave;
using Xunit;

namespace AntennaLive.Audio.Tests;

/// <summary>
/// Ces tests lisent plusieurs secondes de son au rythme du décodeur : seuls, pour moins chevaucher la fenêtre mesurée des
/// tests d'allocation (un GC qui y tombe fait sauter le compteur du thread d'environ 8 Ko, ADR-71).
/// </summary>
[CollectionDefinition(nameof(VarispeedTests), DisableParallelization = true)]
public sealed class VarispeedCollection;

/// <summary>AUD-16 : varispeed des lecteurs A/B, tempo et hauteur ensemble.</summary>
[Collection(nameof(VarispeedTests))]
public sealed class VarispeedTests : IAsyncDisposable
{
    private const int Block = 960;
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();
    private readonly Player player = new();
    private readonly float[] block = new float[2 * Block];

    [Theory]
    [InlineData(1.08)]
    [InlineData(0.92)]
    public async Task ASpeedChosenBeforeTheStartConsumesTheTrackAtThatRate(double speed)
    {
        await LoadAsync(2);
        player.Speed = speed;
        Assert.True(player.TryPlay());
        RenderBlocks(50);

        var snapshot = player.Snapshot;
        Assert.Equal(speed, snapshot.Speed);
        Assert.InRange(snapshot.Frames, (long)(50 * Block * speed) - 1, (long)(50 * Block * speed) + 1);
        Assert.Equal(0, snapshot.Underruns);
        Assert.Equal((snapshot.Duration - snapshot.Position) / speed, snapshot.Remaining);
    }

    /// <summary>Son d'un écran publicitaire (POR-04) : curseur et master tempo bougés, sa durée jouée reste la sienne.</summary>
    [Fact]
    public async Task AFixedSpeedTrackIgnoresEverySpeedGesture()
    {
        player.Speed = 1.08; // Réglage laissé par ce qui précède.
        await LoadAsync(1, new("Spot") { FixedSpeed = true });
        player.Speed = 1.04;
        Assert.True(player.TryPlay());
        for (int i = 0; i < 50; i++)
        {
            player.Speed = i % 2 == 0 ? 1.04 : .92;
            player.MasterTempo = i % 3 == 0;
            Assert.NotEqual(PlayerState.Played, player.Snapshot.State);
            RenderBlocks(1);
            Assert.Equal(((i + 1) * Block, 1d), (player.Snapshot.Frames, player.Snapshot.Speed));
        }
        RenderBlocks(1);
        Assert.Equal(PlayerState.Played, player.Snapshot.State);

        await LoadAsync(1);
        RenderBlocks(1); // Le rendu prend le nouveau titre : le réglage sert de nouveau.
        player.Speed = 1.04;
        Assert.Equal(1.04, player.Speed);
    }

    [Theory]
    [InlineData(1.08, 475)]
    [InlineData(0.92, 405)]
    public async Task PitchMovesWithTheSpeed(double speed, int expected)
    {
        player.MasterTempoByDefault = false; // Varispeed seul ; le master tempo (AUD-19) a ses propres tests.
        await LoadAsync(2);
        player.Speed = speed;
        Assert.True(player.TryPlay());
        int crossings = 0;
        float previous = 0;
        RenderBlocks(50, (block, _) =>
        {
            for (int i = 0; i < block.Length; i += 2)
            {
                if (previous <= 0 && block[i] > 0)
                    crossings++;
                previous = block[i];
            }
        });
        Assert.InRange(crossings, expected - 2, expected + 2);
    }

    [Fact]
    public async Task ChangingTheSpeedDuringPlaybackLeavesNoJump()
    {
        await LoadAsync(3);
        Assert.True(player.TryPlay());
        float previous = Tone(0);
        double jump = 0;
        foreach (double speed in new[] { 1, 1.08, 1.08, 0.92, 0.92, 1.005, 1, 1 })
        {
            player.Speed = speed;
            RenderBlocks(10, (block, _) =>
            {
                for (int i = 0; i < block.Length; i += 2)
                {
                    jump = Math.Max(jump, Math.Abs(block[i] - previous));
                    previous = block[i];
                }
            });
        }

        // Pente maximale d'un 440 Hz d'amplitude 0,5 à +8 % : environ 0,031 par trame.
        Assert.InRange(jump, 0, 0.04);
        Assert.Equal(0, player.Snapshot.Underruns);
    }

    [Fact]
    public async Task BackToZeroTheOutputIsTheExactFileAgain()
    {
        player.MasterTempoByDefault = false;
        await LoadAsync(3);
        Assert.True(player.TryPlay());
        player.Speed = 1.037;
        RenderBlocks(20);
        player.Speed = 1;
        RenderBlocks(2); // Au plus 10 ms pour que la phase retombe sur une trame.

        long position = player.Snapshot.Frames;
        int mismatches = 0;
        RenderBlocks(5, (block, index) =>
        {
            for (int i = 0; i < Block; i++)
            {
                long frame = position + index * Block + i;
                if (block[2 * i] != Tone(frame) || block[2 * i + 1] != -Tone(frame))
                    mismatches++;
            }
        });
        Assert.Equal(1, player.Snapshot.Speed);
        Assert.Equal(0, mismatches);
    }

    [Theory]
    [InlineData(0.92)]
    [InlineData(1.08)]
    public async Task TheTrackEndsAfterItsLastFrameAtAnySpeed(double speed)
    {
        await LoadAsync(0.25);
        player.Speed = speed;
        Assert.True(player.TryPlay());
        int last = -1;
        RenderBlocks(20, (block, index) =>
        {
            for (int i = 0; i < Block; i++)
            {
                if (block[2 * i] != 0)
                    last = index * Block + i;
            }
        });

        var snapshot = player.Snapshot;
        Assert.Equal(PlayerState.Played, snapshot.State);
        Assert.Equal(12_000, snapshot.Frames);
        Assert.Equal(TimeSpan.Zero, snapshot.Remaining);
        Assert.InRange(last, (int)(12_000 / speed) - 2, (int)(12_000 / speed) + 1);
    }

    [Fact]
    public void TheSpeedIsBoundedToEightPercentInTenthsOfAPercent()
    {
        player.Speed = 1.2;
        Assert.Equal(1.08, player.Speed);
        player.Speed = 0.5;
        Assert.Equal(0.92, player.Speed);
        player.Speed = 1.02345;
        Assert.Equal(1.023, player.Speed);
        player.Speed = double.NaN;
        Assert.Equal(1, player.Speed);
    }

    [Fact]
    public async Task EachNewTrackStartsAtItsOriginalSpeed()
    {
        await LoadAsync(1);
        player.Speed = 1.05;
        Assert.True(player.TryPlay());
        RenderBlocks(2);
        Assert.Equal(1.05, player.Snapshot.Speed);

        await LoadAsync(1);
        RenderBlocks(1);
        Assert.Equal(1, player.Speed);
        Assert.Equal(1, player.Snapshot.Speed);
    }

    [Fact]
    public async Task StopAndReplayKeepTheSpeedOfThePassage()
    {
        await LoadAsync(1);
        player.Speed = 0.95;
        Assert.True(player.TryPlay());
        RenderBlocks(3);
        Assert.True(player.TryStop());
        RenderBlocks(1);
        Thread.Sleep(200); // Le décodeur revient au début et republie son tampon.
        Assert.True(player.TryPlay());
        float first = float.NaN;
        RenderBlocks(1, (block, _) => first = block[0]);

        Assert.Equal(0.95, player.Snapshot.Speed);
        Assert.Equal(Tone(0), first);
        Assert.InRange(player.Snapshot.Frames, (long)(Block * 0.95) - 1, (long)(Block * 0.95) + 1);
    }

    [Fact]
    public async Task RenderingAtAnotherSpeedDoesNotAllocate()
    {
        await LoadAsync(3);
        Assert.True(player.TryPlay());
        var block = new byte[Block * 8];
        long bytes = await RenderProbe.MeasureAsync(
            () =>
            {
                player.Speed = 1.04;
                for (int i = 0; i < 10; i++)
                    player.Read(block);
            },
            () =>
            {
                for (int i = 0; i < 50; i++)
                {
                    player.Speed = i % 2 == 0 ? 0.93 : 1.07;
                    player.Read(block);
                }
            });
        Assert.Equal(0, bytes);
    }

    private static float Tone(long frame) => (float)(0.5 * Math.Sin(2 * Math.PI * 440 * frame / Player.SampleRate));

    private async Task LoadAsync(double seconds, PlaybackDisplay? display = null)
    {
        string path = Path.Combine(directory.FullName, Guid.NewGuid() + ".wav");
        using (var writer = new WaveFileWriter(path, WaveFormat.CreateIeeeFloatWaveFormat(Player.SampleRate, 2)))
        {
            int frames = (int)(seconds * Player.SampleRate);
            for (int frame = 0; frame < frames; frame++)
            {
                writer.WriteSample(Tone(frame));
                writer.WriteSample(-Tone(frame));
            }
        }
        await player.LoadAsync(path, CancellationToken.None, display: display);
        RenderBlocks(1); // La commande de chargement passe au rendu : le titre est prêt, à sa vitesse d'origine.
    }

    private delegate void BlockHandler(ReadOnlySpan<float> block, int index);

    // Un seul petit tampon réutilisé : pas de gros tableau, donc pas de GC qui fausserait les tests d'allocation voisins.
    private void RenderBlocks(int count, BlockHandler? handler = null)
    {
        for (int i = 0; i < count; i++)
        {
            player.Read(MemoryMarshal.AsBytes(block.AsSpan()));
            handler?.Invoke(block, i);
            Thread.Sleep(2); // Le tampon du décodeur tient 0,5 s : lui laisser le temps de suivre.
        }
    }

    public async ValueTask DisposeAsync()
    {
        await player.DisposeAsync();
        directory.Delete(true);
    }
}
