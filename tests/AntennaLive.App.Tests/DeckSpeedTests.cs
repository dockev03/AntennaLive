using System.Globalization;
using Xunit;

namespace AntennaLive.App.Tests;

/// <summary>AUD-16 : curseur de vitesse des lecteurs A/B en pour cent.</summary>
public sealed class DeckSpeedTests
{
    [Theory]
    [InlineData(1.024, 2.4)]
    [InlineData(0.92, -8)]
    [InlineData(1.0, 0)]
    public void TheSliderShowsTheSpeedInPercent(double speed, double percent)
    {
        Assert.Equal(percent, DeckSpeed.Percent(speed));
        Assert.Equal(speed, DeckSpeed.Speed(percent), 9);
    }

    [Fact]
    public void TheValueIsSignedInTheInterfaceLanguage()
    {
        var culture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            Assert.Equal("+2,4 %", DeckSpeed.Format(1.024));
            Assert.Equal("-8,0 %", DeckSpeed.Format(0.92));
            Assert.Equal("0,0 %", DeckSpeed.Format(1));
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }
}
