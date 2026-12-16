using AntennaLive.Audio;
using Xunit;

namespace AntennaLive.App.Tests;

public sealed class OnAirTests
{
    [Fact]
    public void BannerFollowsTheLatestDeckWithRenderedAudio()
    {
        var a = new PlayerSnapshot(PlayerState.Playing, 1, TimeSpan.FromSeconds(3), 0, false)
        {
            Display = new("A"),
            StartOrder = 1
        };
        var b = a with { Display = new("B"), Frames = 0, StartOrder = 0 };
        Assert.Equal(a, MainWindow.SelectOnAir(a, b));
        b = b with { Frames = 1, StartOrder = 2 };
        Assert.Equal(b, MainWindow.SelectOnAir(a, b));
        Assert.Equal(a, MainWindow.SelectOnAir(a, b with { State = PlayerState.Played }));
    }

    [Fact]
    public void BannerKeepsPausedTimingWhenTheOtherDeckIsIdle()
    {
        var paused = new PlayerSnapshot(PlayerState.Paused, 1, TimeSpan.FromSeconds(3), 0, false)
        {
            Display = new("A"),
            StartOrder = 1
        };
        Assert.Equal(paused, MainWindow.SelectOnAir(paused, default));
    }
}
