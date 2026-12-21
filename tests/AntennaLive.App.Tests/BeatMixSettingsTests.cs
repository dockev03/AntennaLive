using System.Text.Json;
using AntennaLive.Core;
using Xunit;

namespace AntennaLive.App.Tests;

/// <summary>Réglage de l'enchaînement calé (AUD-18) : saisie en pourcentages et enregistrement.</summary>
public sealed class BeatMixSettingsTests
{
    [Theory]
    [InlineData("6", "0,5", 0.06, 0.005)]
    [InlineData(" 8 ", "2", 0.08, 0.02)]
    [InlineData("0", "0.1", 0, 0.001)]
    [InlineData("4,56", "1,04", 0.046, 0.01)]
    public void PercentagesAreReadWithACommaOrAPoint(string tolerance, string returnRate, double gap, double rate)
    {
        var parsed = BeatMixEntry.Parse(true, tolerance, returnRate);
        Assert.NotNull(parsed);
        Assert.Equal(gap, parsed.Tolerance, 9);
        Assert.Equal(rate, parsed.ReturnRate, 9);
        Assert.True(parsed.Enabled);
    }

    [Theory]
    [InlineData("9", "0,5")]
    [InlineData("-1", "0,5")]
    [InlineData("6", "0")]
    [InlineData("6", "3")]
    [InlineData("six", "0,5")]
    [InlineData("6", "")]
    public void OutOfRangeOrUnreadableValuesAreRefused(string tolerance, string returnRate) =>
        Assert.Null(BeatMixEntry.Parse(true, tolerance, returnRate));

    [Fact]
    public void ShownPercentagesAreReadBackWhateverTheCulture()
    {
        var shown = BeatMixSettings.Default;
        Assert.Equal(shown, BeatMixEntry.Parse(true, BeatMixEntry.Percent(shown.Tolerance), BeatMixEntry.Percent(shown.ReturnRate)));
    }

    [Fact]
    public void TheSettingSurvivesJsonAndRefusesAStoredValueOutOfRange()
    {
        var saved = new BeatMixSettings(false, 0.04, 0.01);
        var read = JsonSerializer.Deserialize<BeatMixSettings>(JsonSerializer.Serialize(saved));
        Assert.Equal(saved, read);
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            JsonSerializer.Deserialize<BeatMixSettings>("""{"Enabled":true,"Tolerance":0.5,"ReturnRate":0.005}"""));
    }
}
