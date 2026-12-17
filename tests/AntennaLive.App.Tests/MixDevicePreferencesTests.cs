using System.Text.Json;
using AntennaLive.Audio;
using Xunit;

namespace AntennaLive.App.Tests;

/// <summary>Réglage des cartes du mixage interne (AUD-10).</summary>
public sealed class MixDevicePreferencesTests
{
    [Fact]
    public async Task ChoiceSurvivesARestart()
    {
        await using var studio = new FaderStudio(xUsb: false);
        await studio.Database.InitializeAsync(default);
        Assert.True(await new MixDevicePreferences(studio.Settings, studio.Output).LoadAsync(default));
        Assert.Equal(new MixDevices(), studio.Output.Devices);

        var chosen = new MixDevices(null, Device("phones"), Device("backup"));
        await new MixDevicePreferences(studio.Settings, studio.Output).SaveAsync(chosen, default);
        Assert.Equal(chosen, studio.Output.Devices);

        await studio.Output.SelectDevicesAsync(new MixDevices(), default);
        Assert.True(await new MixDevicePreferences(studio.Settings, studio.Output).LoadAsync(default));
        Assert.Equal(chosen, studio.Output.Devices);
    }

    [Theory]
    [InlineData("\"oups\"")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("""{"Headphones":{"Id":"","Name":"x","Adapter":""}}""")]
    [InlineData("""{"Headphones":{"Id":"a"}}""")]
    [InlineData("""{"Backup":{"Id":"a","Name":"a","Adapter":""}}""")]
    [InlineData("""{"Program":{"Id":"a","Name":"a","Adapter":""},"Headphones":{"Id":"A","Name":"a","Adapter":""}}""")]
    public async Task UnusableSettingOpensNoHeadphones(string json)
    {
        await using var studio = new FaderStudio(xUsb: false);
        await studio.Database.InitializeAsync(default);
        await studio.Settings.SetAsync(MixDevicePreferences.Key, json, default);
        Assert.False(await new MixDevicePreferences(studio.Settings, studio.Output).LoadAsync(default));
        Assert.Equal(new MixDevices(), studio.Output.Devices);
        await studio.Output.StartAsync(true, default);
        Assert.Equal(HeadphoneState.Off, studio.Output.Headphones);
    }

    [Fact]
    public async Task DuplicateIsNeverSaved()
    {
        await using var studio = new FaderStudio(xUsb: false);
        await studio.Database.InitializeAsync(default);
        var preferences = new MixDevicePreferences(studio.Settings, studio.Output);
        await Assert.ThrowsAsync<ArgumentException>(() =>
            preferences.SaveAsync(new MixDevices(Device("phones"), Device("phones")), default));
        Assert.Null(await studio.Settings.GetAsync(MixDevicePreferences.Key, default));
    }

    [Fact]
    public void StoredFormOnlyHoldsTheChoice() => Assert.Equal(
        """{"Program":null,"Headphones":{"Id":"phones","Name":"Carte phones","Adapter":"phones"},"Backup":null}""",
        JsonSerializer.Serialize(new MixDevices(null, Device("phones"))));

    private static AudioDevice Device(string id) => FakeAudioDevices.Describe(id);
}
