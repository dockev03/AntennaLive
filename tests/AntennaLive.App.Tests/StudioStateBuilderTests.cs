using AntennaLive.Core;
using Xunit;

namespace AntennaLive.App.Tests;

public sealed class StudioStateBuilderTests
{
    [Theory]
    [InlineData(MicState.Open, true)]
    [InlineData(MicState.Closed, false)]
    [InlineData(MicState.Unknown, null)]
    [InlineData(MicState.Unused, null)]
    public void MicrophoneStateIsMappedAndUnknownIsNeverClosed(MicState mic, bool? expected) =>
        Assert.Equal(expected, StudioStateBuilder.Build(null, null, TimeSpan.Zero, mic).MicrophoneOpen);

    [Fact]
    public void NothingPlayingGivesAnEmptyTrackPair()
    {
        var state = StudioStateBuilder.Build(null, null, TimeSpan.FromSeconds(3), MicState.Closed);

        Assert.Null(state.Current);
        Assert.Null(state.Next);
    }

    [Fact]
    public void AStopOrSpeechBeforeTheNextTrackSendsTheFullDuration()
    {
        RundownRow current = Row(10, segue: 6), next = Row(20);
        Assert.Equal(6, StudioStateBuilder.Build(current, next, TimeSpan.Zero, MicState.Closed).Current!.Duration.TotalSeconds);
        Assert.Equal(10, StudioStateBuilder.Build(current, next, TimeSpan.Zero, MicState.Closed, held: true).Current!.Duration.TotalSeconds);

        // Une heure dure raccourcit le titre en cours, jamais l'inverse.
        current.StartedAt = new(2026, 12, 17, 17, 59, 56, TimeSpan.Zero);
        Assert.Equal(4, Cut(4));
        Assert.Equal(6, Cut(60));

        double Cut(int seconds) => StudioStateBuilder.Build(current, next, TimeSpan.Zero, MicState.Closed,
            cutAt: current.StartedAt!.Value.AddSeconds(seconds)).Current!.Duration.TotalSeconds;

        static RundownRow Row(int seconds, int? segue = null) => new(new MediaRow(
            new MediaItem(1, "x", "T", null, null, null, null, TimeSpan.FromSeconds(seconds).Ticks, null)
            { Markers = new PlaybackMarkers(Segue: segue is { } at ? TimeSpan.FromSeconds(at) : null) }, new CategoryChoice(null, "", "")));
    }

    [Fact]
    public void AVarispeedTrackIsSentInRealTime()
    {
        // 216 s de titre enchaînés au point de mix 108 s, lus à +8 % : OnAir-Desk reçoit 100 s, intro comprise.
        var current = new RundownRow(new MediaRow(
            new MediaItem(1, "x", "T", null, null, null, null, TimeSpan.FromSeconds(216).Ticks, null)
            { Markers = new PlaybackMarkers(IntroEnd: TimeSpan.FromSeconds(27), Segue: TimeSpan.FromSeconds(108)) },
            new CategoryChoice(null, "", "")));
        var next = new RundownRow(new MediaRow(
            new MediaItem(2, "y", "U", null, null, null, null, TimeSpan.FromSeconds(60).Ticks, null), new CategoryChoice(null, "", "")));

        var track = StudioStateBuilder.Build(current, next, TimeSpan.Zero, MicState.Closed, speed: 1.08).Current!;
        Assert.Equal(100, track.Duration.TotalSeconds, 6);
        Assert.Equal(25, track.Intro!.Value.TotalSeconds, 6);
        Assert.Equal(108, StudioStateBuilder.Build(current, next, TimeSpan.Zero, MicState.Closed).Current!.Duration.TotalSeconds);
    }
}
