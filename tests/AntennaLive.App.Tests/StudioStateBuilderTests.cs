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

        static RundownRow Row(int seconds, int? segue = null) => new(new MediaRow(
            new MediaItem(1, "x", "T", null, null, null, null, TimeSpan.FromSeconds(seconds).Ticks, null)
            { Markers = new PlaybackMarkers(Segue: segue is { } at ? TimeSpan.FromSeconds(at) : null) }, new CategoryChoice(null, "", "")));
    }
}
