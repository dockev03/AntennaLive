using System.Runtime.InteropServices;
using NAudio.Wave;
using Xunit;

namespace AntennaLive.Audio.Tests;

/// <summary>
/// AUD-19 : master tempo, correction de hauteur au décodage (WSOLA, question ouverte 7). Plusieurs secondes de rendu :
/// dans la collection non parallélisée du varispeed (ADR-71).
/// </summary>
[Collection(nameof(VarispeedTests))]
public sealed class MasterTempoTests : IAsyncDisposable
{
    private const int Rate = Player.SampleRate;
    private const int Block = 960;
    private const double Frequency = 1000;
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();
    private readonly Player player = new();
    private readonly float[] block = new float[2 * Block];

    [Theory]
    [InlineData(1.05)]
    [InlineData(0.92)]
    [InlineData(1.08)]
    public void TheCorrectorMovesThePitchByTheInverseSpeedAndKeepsEveryFrame(double speed)
    {
        var input = Sine(3 * Rate);
        var output = Correct(input, speed);

        Assert.Equal(input.Length, output.Length);
        // Hauteur multipliée par 1 / vitesse : le varispeed la ramènera à l'origine.
        Assert.InRange(Crossings(output, Rate / 2, 2 * Rate), Frequency * 1.5 / speed * 0.99, Frequency * 1.5 / speed * 1.01);
    }

    [Fact]
    public void AtTheOriginalSpeedTheCorrectorIsAnExactCopy()
    {
        var input = Sine(Rate);
        Assert.Equal(input, Correct(input, 1));
    }

    [Fact]
    public void ASpeedChangeIsCorrectedWithoutAJump()
    {
        var input = Sine(4 * Rate);
        var corrector = new PitchCorrector();
        var output = new List<float>();
        var chunk = new float[2400 + PitchCorrector.MaxExtraSamples];
        double[] speeds = [1, 1.06, 0.94, 1];
        for (int offset = 0; offset < input.Length; offset += 2400)
        {
            double speed = speeds[offset / (2 * Rate)];
            int count = corrector.Process(input.AsSpan(offset, Math.Min(2400, input.Length - offset)), chunk, speed);
            output.AddRange(chunk.AsSpan(0, count).ToArray());
        }
        corrector.Finish();
        while (!corrector.Drained)
            output.AddRange(chunk.AsSpan(0, corrector.Flush(chunk, 1)).ToArray());

        Assert.Equal(input.Length, output.Count);
        double jump = 0;
        for (int i = 2; i < output.Count; i += 2)
            jump = Math.Max(jump, Math.Abs(output[i] - output[i - 2]));
        // Pente maximale d'un 1 kHz d'amplitude 0,5 ramené à 1,087 kHz : environ 0,071 par trame.
        Assert.InRange(jump, 0, 0.09);
    }

    [Theory]
    [InlineData(1.05)]
    [InlineData(0.94)]
    public async Task WithMasterTempoTheSpeedChangesTheTempoButNotThePitch(double speed)
    {
        await LoadAsync(3);
        Assert.True(player.MasterTempo);
        player.Speed = speed;
        RenderBlocks(1); // Chargé, pas parti : le début se décode à nouveau, corrigé pour cette vitesse.
        Thread.Sleep(200);
        Assert.True(player.TryPlay());

        var heard = new List<float>();
        RenderBlocks(50, (rendered, _) =>
        {
            for (int i = 0; i < rendered.Length; i += 2)
                heard.Add(rendered[i]);
        });

        var snapshot = player.Snapshot;
        Assert.True(snapshot.MasterTempo);
        Assert.InRange(snapshot.Frames, (long)(50 * Block * speed) - 1, (long)(50 * Block * speed) + 1);
        Assert.Equal(0, snapshot.Underruns);
        // 1 s de sortie : 1000 périodes, quelle que soit la vitesse (sans master tempo : 1000 × vitesse).
        Assert.InRange(CrossingsMono(heard), Frequency * 0.99, Frequency * 1.01);
    }

    [Fact]
    public async Task WithoutMasterTempoThePitchFollowsTheSpeed()
    {
        await LoadAsync(3);
        player.MasterTempo = false;
        player.Speed = 1.05;
        Assert.True(player.TryPlay());
        var heard = new List<float>();
        RenderBlocks(50, (rendered, _) =>
        {
            for (int i = 0; i < rendered.Length; i += 2)
                heard.Add(rendered[i]);
        });
        Assert.False(player.Snapshot.MasterTempo);
        Assert.InRange(CrossingsMono(heard), Frequency * 1.05 * 0.99, Frequency * 1.05 * 1.01);
    }

    [Fact]
    public async Task ASpeedChangeDuringPlaybackIsCorrectedAfterTheDecoderLead()
    {
        await LoadAsync(4);
        Assert.True(player.TryPlay());
        RenderBlocks(10);
        player.Speed = 1.04;
        RenderBlocks(40); // 0,8 s : plus que l'avance du décodeur.
        var heard = new List<float>();
        RenderBlocks(25, (rendered, _) =>
        {
            for (int i = 0; i < rendered.Length; i += 2)
                heard.Add(rendered[i]);
        });
        Assert.InRange(CrossingsMono(heard), Frequency / 2 * 0.99, Frequency / 2 * 1.01);
        Assert.Equal(0, player.Snapshot.Underruns);
    }

    [Fact]
    public async Task BackToZeroTheOutputIsTheExactFileAgainOnceTheDecoderLeadIsPlayed()
    {
        await LoadAsync(4);
        Assert.True(player.TryPlay());
        player.Speed = 1.037;
        RenderBlocks(30);
        player.Speed = 1;
        RenderBlocks(40); // L'avance du décodeur (0,5 s) et le retour de phase du varispeed (10 ms).

        long position = player.Snapshot.Frames;
        int mismatches = 0;
        RenderBlocks(5, (rendered, index) =>
        {
            for (int i = 0; i < Block; i++)
            {
                long frame = position + index * Block + i;
                if (rendered[2 * i] != Tone(frame) || rendered[2 * i + 1] != -Tone(frame))
                    mismatches++;
            }
        });
        Assert.Equal(0, mismatches);
    }

    [Fact]
    public async Task EachNewTrackStartsWithMasterTempo()
    {
        await LoadAsync(1);
        player.MasterTempo = false;
        RenderBlocks(1);
        Assert.False(player.Snapshot.MasterTempo);
        await LoadAsync(1);
        Assert.True(player.MasterTempo);
        Assert.True(player.Snapshot.MasterTempo);
    }

    [Fact]
    public async Task RenderingWithMasterTempoDoesNotAllocate()
    {
        await LoadAsync(3);
        Assert.True(player.TryPlay());
        var bytes = new byte[Block * 8];
        long allocated = await RenderProbe.MeasureAsync(
            () =>
            {
                player.Speed = 1.04;
                for (int i = 0; i < 10; i++)
                    player.Read(bytes);
            },
            () =>
            {
                for (int i = 0; i < 50; i++)
                {
                    player.Speed = i % 2 == 0 ? 0.95 : 1.05;
                    player.Read(bytes);
                }
            });
        Assert.Equal(0, allocated);
    }

    private static float[] Correct(float[] input, double speed)
    {
        var corrector = new PitchCorrector();
        var output = new List<float>(input.Length);
        var chunk = new float[2400 + PitchCorrector.MaxExtraSamples];
        for (int offset = 0; offset < input.Length; offset += 2400)
        {
            int count = corrector.Process(input.AsSpan(offset, Math.Min(2400, input.Length - offset)), chunk, speed);
            output.AddRange(chunk.AsSpan(0, count).ToArray());
        }
        corrector.Finish();
        while (!corrector.Drained)
            output.AddRange(chunk.AsSpan(0, corrector.Flush(chunk, speed)).ToArray());
        return [.. output];
    }

    private static float[] Sine(int frames)
    {
        var samples = new float[2 * frames];
        for (int i = 0; i < frames; i++)
        {
            samples[2 * i] = Tone(i);
            samples[2 * i + 1] = -Tone(i);
        }
        return samples;
    }

    // Passages par zéro vers le haut de la voie gauche entre deux trames.
    private static int Crossings(float[] stereo, int from, int to)
    {
        int count = 0;
        for (int i = from + 1; i < to; i++)
        {
            if (stereo[2 * (i - 1)] <= 0 && stereo[2 * i] > 0)
                count++;
        }
        return count;
    }

    private static int CrossingsMono(List<float> samples)
    {
        int count = 0;
        for (int i = 1; i < samples.Count; i++)
        {
            if (samples[i - 1] <= 0 && samples[i] > 0)
                count++;
        }
        return count;
    }

    private static float Tone(long frame) => (float)(0.5 * Math.Sin(2 * Math.PI * Frequency * frame / Rate));

    private async Task LoadAsync(double seconds)
    {
        string path = Path.Combine(directory.FullName, Guid.NewGuid() + ".wav");
        using (var writer = new WaveFileWriter(path, WaveFormat.CreateIeeeFloatWaveFormat(Rate, 2)))
        {
            int frames = (int)(seconds * Rate);
            for (int frame = 0; frame < frames; frame++)
            {
                writer.WriteSample(Tone(frame));
                writer.WriteSample(-Tone(frame));
            }
        }
        await player.LoadAsync(path, CancellationToken.None);
        RenderBlocks(1);
    }

    private delegate void BlockHandler(ReadOnlySpan<float> rendered, int index);

    private void RenderBlocks(int count, BlockHandler? handler = null)
    {
        for (int i = 0; i < count; i++)
        {
            player.Read(MemoryMarshal.AsBytes(block.AsSpan()));
            handler?.Invoke(block, i);
            Thread.Sleep(2);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await player.DisposeAsync();
        directory.Delete(true);
    }
}
