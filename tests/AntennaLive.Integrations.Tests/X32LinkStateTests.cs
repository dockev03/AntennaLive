using AntennaLive.Integrations.X32;
using Xunit;

namespace AntennaLive.Integrations.Tests;

public sealed class X32LinkStateTests
{
    private static TimeSpan At(double seconds) => TimeSpan.FromSeconds(100 + seconds);

    [Fact]
    public void ConsoleIsPolledAtOnceThenEveryTwoSeconds()
    {
        var link = new X32LinkState(At(0));
        Assert.Equal(X32LinkActions.Poll, link.Advance(At(0)));
        Assert.Equal(X32LinkActions.None, link.Advance(At(1.9)));
        Assert.Equal(X32LinkActions.Poll, link.Advance(At(2)));
        Assert.Equal(X32LinkActions.None, link.Advance(At(3.9)));
        Assert.Equal(X32LinkActions.Poll, link.Advance(At(4)));
    }

    [Fact]
    public void SubscriptionStartsOnConnectionAndRenewsEveryFourSeconds()
    {
        var link = new X32LinkState(At(0));
        link.Advance(At(0));
        link.Heard(At(0.1));
        Assert.Equal(X32LinkActions.Renew, link.Advance(At(0.1)));
        link.Heard(At(4));
        Assert.False(link.Advance(At(4)).HasFlag(X32LinkActions.Renew));
        Assert.True(link.Advance(At(4.1)).HasFlag(X32LinkActions.Renew));
    }

    [Fact]
    public void OneLostRenewalIsCaughtUpBeforeTheConsoleDropsTheSubscription() =>
        Assert.True(2 * X32LinkState.RenewInterval < TimeSpan.FromSeconds(10));

    [Fact]
    public void SilenceOfSixSecondsGoesOfflineAndPollingContinues()
    {
        var link = new X32LinkState(At(0));
        link.Heard(At(1));
        link.Advance(At(6.9));
        Assert.Equal(X32Status.Connected, link.Status);
        link.Advance(At(7));
        Assert.Equal(X32Status.Offline, link.Status);
        Assert.Equal(X32LinkActions.Poll, link.Advance(At(60)));
        Assert.Equal(X32Status.Offline, link.Status);
    }

    [Fact]
    public void ConsoleNeverFoundIsOfflineAfterSixSeconds()
    {
        var link = new X32LinkState(At(0));
        link.Advance(At(5.9));
        Assert.Equal(X32Status.Searching, link.Status);
        link.Advance(At(6));
        Assert.Equal(X32Status.Offline, link.Status);
    }

    [Fact]
    public void ReturnAfterAnOutageRenewsTheSubscriptionAtOnce()
    {
        var link = new X32LinkState(At(0));
        link.Heard(At(0));
        link.Advance(At(0));
        link.Advance(At(6));
        link.Heard(At(6.5));
        Assert.Equal(X32Status.Connected, link.Status);
        Assert.True(link.Advance(At(6.5)).HasFlag(X32LinkActions.Renew));
    }
}
