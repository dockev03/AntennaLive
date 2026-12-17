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
}
