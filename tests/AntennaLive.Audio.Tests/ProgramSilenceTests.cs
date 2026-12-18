using Xunit;

namespace AntennaLive.Audio.Tests;

public sealed class ProgramSilenceTests
{
    [Fact]
    public void ANewReturnMustCarrySoundBeforeItCanTrigger()
    {
        var meter = new ProgramSilenceMeter(new(), new ManualTime());
        Assert.Equal(ProgramSilence.Unavailable, meter.Read());
        meter.Observe(new float[6 * Player.SampleRate * 2]);
        Assert.Equal(ProgramSilence.WaitingForSignal, meter.Read());
        meter.Observe([0, -.01f]);
        Assert.Equal(ProgramSilence.Monitoring, meter.Read());
    }

    [Fact]
    public void TimingCountsOnlyConsecutiveFramesBelowTheThresholdOnBothChannels()
    {
        var meter = new ProgramSilenceMeter(new(), new ManualTime());
        float below = (float)Math.Pow(10, -56 / 20.0);
        float above = (float)Math.Pow(10, -54 / 20.0);
        float[] block = new float[(5 * Player.SampleRate + 1) * 2];
        Array.Fill(block, below);
        block[1] = -above;

        meter.Observe(block.AsSpan(0, block.Length - 2));
        Assert.Equal(ProgramSilence.Monitoring, meter.Read());
        meter.Observe(block.AsSpan(block.Length - 2));
        Assert.Equal(ProgramSilence.Detected, meter.Read());
        meter.Observe([above, 0]);
        Assert.Equal(ProgramSilence.Monitoring, meter.Read());
    }

    [Fact]
    public void ASplitStereoReturnUsesTheConfiguredThresholdAndDuration()
    {
        var meter = new ProgramSilenceMeter(new(ThresholdDb: -40, Seconds: 2), new ManualTime());
        var left = new float[2 * Player.SampleRate];
        var right = new float[left.Length];
        Array.Fill(right, .005f);
        meter.Observe([0], [.02f]);
        meter.Observe(left, right);
        Assert.Equal(ProgramSilence.Detected, meter.Read());
        meter.Observe([0], [-.02f]);
        Assert.Equal(ProgramSilence.Monitoring, meter.Read());
    }

    [Fact]
    public void AStaleReturnRequiresNewSoundEvenWhenCaptureResumes()
    {
        var time = new ManualTime();
        var meter = new ProgramSilenceMeter(new(Seconds: 1), time);
        meter.Observe([.02f, 0]);
        meter.Observe(new float[Player.SampleRate * 2]);
        Assert.Equal(ProgramSilence.Detected, meter.Read());

        time.Now += ProgramSilenceMeter.SignalTimeout.Ticks;
        Assert.Equal(ProgramSilence.Unavailable, meter.Read());
        meter.Observe(new float[Player.SampleRate * 2]);
        Assert.Equal(ProgramSilence.WaitingForSignal, meter.Read());
    }

    private sealed class ManualTime : TimeProvider
    {
        public long Now { get; set; }
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Now;
    }
}
