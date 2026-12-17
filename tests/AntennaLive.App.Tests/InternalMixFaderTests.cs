using AntennaLive.Audio;
using Xunit;

namespace AntennaLive.App.Tests;

/// <summary>Fader start sans X-USB (AUD-10) : toutes les voies s'entendent, donc tous les faders affectés agissent.</summary>
public sealed class InternalMixFaderTests : IAsyncLifetime
{
    private readonly FaderStudio studio = new(xUsb: false);

    public Task InitializeAsync() => studio.StartAsync();
    public async Task DisposeAsync() => await studio.DisposeAsync();

    [Fact]
    public async Task CartridgeFaderStartsInTheInternalMix()
    {
        Assert.Equal(OutputMode.Mix, studio.Output.Mode);
        await studio.Players[PlayerId.Cartridge1].LoadAsync(studio.WriteWave(5), default, FadeSettings.None);
        await studio.WhenAsync(PlayerId.Cartridge1, PlayerState.Loaded);
        studio.Console.Fader(13, .8f);
        await studio.WhenAsync(PlayerId.Cartridge1, PlayerState.Playing);
        await FaderStudio.UntilAsync(() => studio.Players.ProgramLevels.Take().Left == .25f, "cartouche dans le programme");
        studio.Console.Fader(13, 0);
        await studio.WhenAsync(PlayerId.Cartridge1, PlayerState.Paused);
    }

    [Fact]
    public async Task NoFaderStartsAnythingOnceTheOutputIsCut()
    {
        await studio.Players[PlayerId.Cartridge1].LoadAsync(studio.WriteWave(5), default, FadeSettings.None);
        await studio.WhenAsync(PlayerId.Cartridge1, PlayerState.Loaded);
        await studio.Output.StopAsync(default);
        studio.Console.Fader(13, .8f);
        await Task.Delay(150);
        await studio.Output.StartAsync(true, default);
        await Task.Delay(150);
        Assert.False(studio.IsPlaying(PlayerId.Cartridge1));
    }
}
