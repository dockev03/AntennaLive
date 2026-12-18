using AntennaLive.Audio;
using Xunit;

namespace AntennaLive.App.Tests;

/// <summary>Horloge studio (ANI-01) et appui long du bouton panique (ANI-03).</summary>
public sealed class StudioBannerTests
{
    [Fact]
    public void OnAirDeskFailureHasItsOwnLightAndDoesNotMaskAudioFallback()
    {
        var time = new ManualTime();
        using var panic = new PanicService(null!, null, () => TimeSpan.Zero, time);
        var banner = new StudioBannerModel(new StudioClock(time), null, panic, new PanicHold(time));
        banner.SetAudio(OutputMode.XUsb);
        banner.SetIntegrations(AzuraCastSnapshot.Off, OnAirDeskStatus.Offline);
        Assert.Equal(IntegrationText.Standalone, banner.AzuraCast.StateText);
        Assert.Equal(IntegrationText.Offline, banner.OnAirDesk.StateText);
        Assert.False(banner.IsDegraded);

        banner.SetAudio(OutputMode.Mix, fallback: true);
        banner.SetIntegrations(AzuraCastSnapshot.Off, OnAirDeskStatus.Connected);
        Assert.Equal(LightState.Ok, banner.OnAirDesk.State);
        Assert.True(banner.IsDegraded);
    }

    [Fact]
    public void ClockShowsSecondsAndRollsOverTheHour()
    {
        var time = new ManualTime();
        var clock = new StudioClock(time);
        Assert.Equal("09:59:58", clock.Text);
        time.Advance(1);
        clock.Refresh();
        Assert.Equal("09:59:59", clock.Text);
        time.Advance(1);
        clock.Refresh();
        Assert.Equal("10:00:00", clock.Text);
    }

    [Fact]
    public void ClockNotifiesOnlyWhenTheSecondChanges()
    {
        var time = new ManualTime();
        var clock = new StudioClock(time);
        int changes = 0;
        clock.PropertyChanged += (_, _) => changes++;
        time.Advance(0.4);
        clock.Refresh();
        Assert.Equal(0, changes);
        time.Advance(0.7);
        clock.Refresh();
        Assert.Equal(1, changes);
    }

    [Fact]
    public void HoldFiresOnceAfterTheDuration()
    {
        var time = new ManualTime();
        var hold = new PanicHold(time);
        hold.Press();
        time.Advance(1.4);
        Assert.False(hold.Poll());
        Assert.InRange(hold.Progress, 0.9, 0.95);
        time.Advance(0.1);
        Assert.True(hold.Poll());
        Assert.False(hold.Poll());
        time.Advance(5);
        Assert.False(hold.Poll()); // Tenu plus longtemps : pas de second déclenchement.
    }

    [Fact]
    public void ReleasingEarlyCancels()
    {
        var time = new ManualTime();
        var hold = new PanicHold(time);
        hold.Press();
        time.Advance(1.2);
        hold.Release();
        time.Advance(2);
        Assert.False(hold.Poll());
        Assert.Equal(0, hold.Progress);
    }

    [Fact]
    public void ANewPressRearmsAfterRelease()
    {
        var time = new ManualTime();
        var hold = new PanicHold(time);
        hold.Press();
        time.Advance(1.5);
        Assert.True(hold.Poll());
        hold.Release();
        hold.Press();
        time.Advance(1.5);
        Assert.True(hold.Poll());
    }

    [Fact]
    public void RepeatedPressEventsDoNotRestartTheHold()
    {
        var time = new ManualTime();
        var hold = new PanicHold(time);
        hold.Press();
        time.Advance(1);
        hold.Press(); // Répétition de touche.
        time.Advance(0.5);
        Assert.True(hold.Poll());
    }
}
