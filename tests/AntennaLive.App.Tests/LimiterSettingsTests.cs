using AntennaLive.Audio;
using Xunit;

namespace AntennaLive.App.Tests;

/// <summary>Saisie du limiteur (AUD-13) et affichage de la latence (AUD-15), en français comme dans les autres tests.</summary>
public sealed class LimiterSettingsTests
{
    [Theory]
    [InlineData("-1", "100", -1, 100)]
    [InlineData("-0,5", "250", -0.5, 250)]
    [InlineData("0", "10", 0, 10)]
    [InlineData("-6", "1000", -6, 1000)]
    [InlineData("-2,34", "100", -2.3, 100)]
    [InlineData(" -1.5 ", " 50 ", -1.5, 50)]
    public void ValidEntriesBecomeSettings(string ceiling, string release, double db, int ms) =>
        Assert.Equal(new LimiterSettings(true, db, ms), LimiterEntry.Parse(true, ceiling, release));

    [Theory]
    [InlineData("-7", "100")]
    [InlineData("1", "100")]
    [InlineData("-1", "5")]
    [InlineData("-1", "2000")]
    [InlineData("abc", "100")]
    [InlineData("-1", "1,5")]
    [InlineData("-1", "+-5")]
    [InlineData("", "")]
    public void EntriesOutOfRangeAreRefused(string ceiling, string release) =>
        Assert.Null(LimiterEntry.Parse(true, ceiling, release));

    [Fact]
    public void DisabledIsKeptAsSuch() =>
        Assert.Equal(new LimiterSettings(false), LimiterEntry.Parse(false, "-1", "100"));

    [Fact]
    public void LatencyShowsTheTotalAndItsPartsOrSaysItIsUnknown()
    {
        Assert.Equal("12 ms (carte 11 ms, limiteur 1 ms)",
            LimiterEntry.Describe(new OutputLatency(TimeSpan.FromMilliseconds(11), TimeSpan.FromMilliseconds(1))));
        Assert.Equal("non communiquée par le pilote (limiteur 1 ms)",
            LimiterEntry.Describe(new OutputLatency(null, TimeSpan.FromMilliseconds(1))));
        Assert.Equal("30 ms (carte 30 ms, limiteur 0 ms)",
            LimiterEntry.Describe(new OutputLatency(TimeSpan.FromMilliseconds(30), TimeSpan.Zero)));

        // Dixième de milliseconde, avec le séparateur décimal de la machine.
        string point = System.Globalization.CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator;
        Assert.StartsWith($"10{point}7 ms",
            LimiterEntry.Describe(new OutputLatency(OutputLatency.FromFrames(466), TimeSpan.FromMilliseconds(1))));
    }
}
