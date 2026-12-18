using AntennaLive.Audio;
using AntennaLive.Core;
using AntennaLive.Data;
using AntennaLive.Integrations.X32;
using Dapper;
using Microsoft.Data.Sqlite;
using Xunit;

namespace AntennaLive.App.Tests;

/// <summary>Normalisation à la lecture (MED-10), cues proposés et boucle d'intro (MED-09).</summary>
public sealed class LoudnessTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();
    private string DatabasePath => Path.Combine(directory.FullName, "studio.db");

    [Theory]
    [InlineData(-10.0, null, -8.0)] // Trop fort : baisse sans limite.
    [InlineData(-30.0, null, 6.0)] // Trop bas : remontée plafonnée.
    [InlineData(-21.0, -6.0, 3.0)] // Remontée sous le plafond.
    [InlineData(-24.0, -4.0, 3.0)] // Remontée limitée par la crête, gardée sous -1 dBFS.
    [InlineData(-24.0, 0.0, 0.0)] // Crête déjà au-dessus de -1 dBFS : pas de remontée.
    [InlineData(-18.0, -0.1, 0.0)]
    public void GainMovesTowardsTheTargetWithinBoostAndPeakLimits(double lufs, double? peak, double expected)
    {
        Assert.Equal(expected, LoudnessSettings.Default.GainDb(new(lufs, peak)), 6);
    }

    [Fact]
    public void GainIsUnityWithoutMeasureOrWhenDisabled()
    {
        Assert.Equal(1f, LoudnessSettings.Default.Gain(default));
        Assert.Equal(1f, LoudnessSettings.Default.Gain(new(double.NaN, null)));
        Assert.Equal(1f, (LoudnessSettings.Default with { Enabled = false }).Gain(new(-6, -1)));
        Assert.Equal(0.5011872f, LoudnessSettings.Default.Gain(new(-12, -1)), 6);
    }

    [Theory]
    [InlineData(-18, 6, -50, true)]
    [InlineData(-9, 6, -50, false)]
    [InlineData(-31, 6, -50, false)]
    [InlineData(-18, -1, -50, false)]
    [InlineData(-18, 21, -50, false)]
    [InlineData(-18, 6, -19, false)]
    [InlineData(-18, 6, -81, false)]
    public void SettingsStayWithinTheirLimits(double target, double boost, double silence, bool valid)
    {
        Assert.Equal(valid, new LoudnessSettings(true, target, boost, silence).IsValid);
        Assert.False(new LoudnessSettings(true, double.NaN, boost, silence).IsValid);
    }

    [Fact]
    public void SilencesProposeCuesExceptForASilentFile()
    {
        var duration = TimeSpan.FromSeconds(10);
        Assert.Equal(new AutoCues(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(8)),
            AutoCues.FromSilences(duration, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2)));
        Assert.Equal(new AutoCues(null, null), AutoCues.FromSilences(duration, TimeSpan.Zero, TimeSpan.Zero));
        Assert.Equal(default, AutoCues.FromSilences(duration, duration, duration));
        Assert.Equal(default, AutoCues.FromSilences(TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero));
    }

    [Fact]
    public void ManualCuesWinAndProposedCuesNeverHideAnotherMarker()
    {
        var duration = TimeSpan.FromSeconds(10);
        var cues = new AutoCues(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(9));
        Assert.Equal(new PlaybackMarkers(TimeSpan.FromSeconds(1), CueOut: TimeSpan.FromSeconds(9)), cues.Apply(default, duration));

        var manual = new PlaybackMarkers(CueIn: TimeSpan.FromSeconds(2), CueOut: TimeSpan.FromSeconds(7));
        Assert.Equal(manual, cues.Apply(manual, duration));

        // La fin d'intro avant le cue in proposé, le fondu après le cue out proposé : chacun est ignoré, seul.
        var intro = new PlaybackMarkers(IntroEnd: TimeSpan.FromMilliseconds(500));
        Assert.Equal(intro with { CueOut = TimeSpan.FromSeconds(9) }, cues.Apply(intro, duration));
        var fade = new PlaybackMarkers(FadeOut: TimeSpan.FromSeconds(9.5));
        Assert.Equal(fade with { CueIn = TimeSpan.FromSeconds(1) }, cues.Apply(fade, duration));
    }

    [Theory]
    [InlineData("-18", "6", "-50", true)]
    [InlineData("-16,5", " 4.5 ", "-60", true)]
    [InlineData("abc", "6", "-50", false)]
    [InlineData("-5", "6", "-50", false)]
    [InlineData("-18", "", "-50", false)]
    public void DialogAcceptsCommaOrPointAndRejectsOutOfRange(string target, string boost, string silence, bool valid)
    {
        var value = LoudnessDialog.TryRead(true, target, boost, silence);
        Assert.Equal(valid, value is not null);
        if (target == "-16,5")
            Assert.Equal(new LoudnessSettings(true, -16.5, 4.5, -60), value);
    }

    [Fact]
    public async Task PreferencesReachEveryPlayerAndANewThresholdReanalyzesTheLibrary()
    {
        var database = new StudioDatabase(DatabasePath);
        await database.InitializeAsync(default);
        var media = new MediaRepository(database);
        await media.SaveBatchAsync([new MediaItem(0, "a.wav", "A", null, null, null, null, 1, null)], default);
        var pending = Assert.Single(await media.PendingAnalysisAsync(default));
        await media.SaveAnalysisAsync(pending, new AudioAnalysis(-20, 1, 0, 0, [1], -3), default);
        Assert.Empty(await media.PendingAnalysisAsync(default));

        await using var players = new StudioPlayers();
        var preferences = new LoudnessPreferences(new SettingRepository(database), players, media);
        Assert.True(await preferences.LoadAsync(default));
        Assert.Same(LoudnessSettings.Default, players[PlayerId.WallA].Loudness);

        var louder = LoudnessSettings.Default with { TargetLufs = -16 };
        await preferences.SaveAsync(louder, default);
        Assert.Empty(await media.PendingAnalysisAsync(default)); // Même seuil : rien à refaire.
        await preferences.SaveAsync(louder with { SilenceThresholdDb = -60 }, default);
        Assert.Single(await media.PendingAnalysisAsync(default));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            preferences.SaveAsync(louder with { TargetLufs = 0 }, default));

        await using var restarted = new StudioPlayers();
        var reloaded = new LoudnessPreferences(new SettingRepository(database), restarted, media);
        Assert.True(await reloaded.LoadAsync(default));
        foreach (var id in Enum.GetValues<PlayerId>())
            Assert.Equal(louder with { SilenceThresholdDb = -60 }, restarted[id].Loudness);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("""{"Enabled":true,"TargetLufs":3,"MaxBoostDb":6,"SilenceThresholdDb":-50}""")]
    [InlineData("""{"Enabled":true,"TargetLufs":-18,"MaxBoostDb":-1,"SilenceThresholdDb":-50}""")]
    public async Task UnreadablePreferencesKeepTheDefaults(string json)
    {
        var database = new StudioDatabase(DatabasePath);
        await database.InitializeAsync(default);
        await new SettingRepository(database).SetAsync(LoudnessPreferences.Key, json, default);
        await using var players = new StudioPlayers();
        var preferences = new LoudnessPreferences(new SettingRepository(database), players, new MediaRepository(database));
        Assert.False(await preferences.LoadAsync(default));
        Assert.Same(LoudnessSettings.Default, players[PlayerId.DeckA].Loudness);
    }

    [Fact]
    public async Task LibraryCarriesMeasuresProposedCuesAndTheIntroLoop()
    {
        var database = new StudioDatabase(DatabasePath);
        await database.InitializeAsync(default);
        var media = new MediaRepository(database);
        var seconds = TimeSpan.FromSeconds(10).Ticks;
        await media.SaveBatchAsync([new MediaItem(0, "a.wav", "A", null, null, null, null, seconds, null)], default);
        var item = Assert.Single(await media.ListAsync(default));
        Assert.Equal(default, item.Loudness);
        Assert.Equal(default, item.AutoCues);
        Assert.False(item.IntroLoop);

        var pending = Assert.Single(await media.PendingAnalysisAsync(default));
        await media.SaveAnalysisAsync(pending, new AudioAnalysis(-14.5, seconds, TimeSpan.FromSeconds(1).Ticks,
            TimeSpan.FromSeconds(2).Ticks, [1], -0.5), default);
        item = Assert.Single(await media.ListAsync(default));
        Assert.Equal(new MediaLoudness(-14.5, -0.5), item.Loudness);
        Assert.Equal(new PlaybackMarkers(TimeSpan.FromSeconds(1), CueOut: TimeSpan.FromSeconds(8)), item.PlayMarkers);

        // Sans fin d'intro, la boucle n'est pas retenue.
        Assert.True(await media.SaveMarkersAsync(item, default, true, default));
        Assert.False(Assert.Single(await media.ListAsync(default)).IntroLoop);
        var intro = new PlaybackMarkers(IntroEnd: TimeSpan.FromSeconds(4));
        Assert.True(await media.SaveMarkersAsync(item, intro, true, default));
        item = Assert.Single(await media.ListAsync(default));
        Assert.True(item.IntroLoop);
        Assert.Equal(intro, item.Markers);
        Assert.True(Assert.Single(await media.FindAsync([item.Id], default)).IntroLoop);

        // Une nouvelle analyse garde les mesures précédentes jusqu'à la sienne, et bloque celle déjà en cours.
        await media.ReanalyzeAllAsync(default);
        var inFlight = Assert.Single(await media.PendingAnalysisAsync(default));
        await media.ReanalyzeAllAsync(default);
        await media.SaveAnalysisAsync(inFlight, new AudioAnalysis(-30, seconds, 0, 0, [1], -10), default);
        Assert.Equal(new MediaLoudness(-14.5, -0.5), Assert.Single(await media.ListAsync(default)).Loudness);
        Assert.Single(await media.PendingAnalysisAsync(default));
    }

    [Fact]
    public async Task CartAndCartridgeSlotsCarryTheirMeasures()
    {
        var database = new StudioDatabase(DatabasePath);
        await database.InitializeAsync(default);
        var media = new MediaRepository(database);
        await media.SaveBatchAsync([new MediaItem(0, "jingle.wav", "Jingle", null, null, null, null, 1, null)], default);
        var pending = Assert.Single(await media.PendingAnalysisAsync(default));
        await media.SaveAnalysisAsync(pending, new AudioAnalysis(-9, 1, 0, 0, [1], -0.2), default);

        var carts = new CartWallRepository(database);
        var page = Assert.Single(await carts.ListPagesAsync(default));
        await carts.AssignAsync(page.Id, 0, 0, pending.Id, default);
        Assert.Equal(new MediaLoudness(-9, -0.2), Assert.Single(await carts.ListButtonsAsync(page.Id, default)).Loudness);

        var cartridges = new CartridgeRepository(database);
        await cartridges.AssignAsync(1, pending.Id, default);
        Assert.Equal(new MediaLoudness(-9, -0.2), Assert.Single(await cartridges.ListAsync(default)).Loudness);
    }

    [Fact]
    public async Task UpgradingFromVersionTwelveRequestsANewAnalysisForThePeak()
    {
        using (var connection = new SqliteConnection($"Data Source={DatabasePath};Pooling=False"))
        {
            var assembly = typeof(StudioDatabase).Assembly;
            foreach (var script in assembly.GetManifestResourceNames()
                .Where(name => name.StartsWith("AntennaLive.Data.Migrations.", StringComparison.Ordinal))
                .Order(StringComparer.Ordinal).Take(12))
            {
                using var reader = new StreamReader(assembly.GetManifestResourceStream(script)!);
                connection.Execute(reader.ReadToEnd());
            }
            connection.Execute("""
                PRAGMA user_version=12;
                INSERT INTO media(path, path_key, title, duration_ticks, analyzed_revision, loudness_lufs)
                VALUES ('a.wav', 'A.WAV', 'Analysé', 10, 1, -20);
                """);
        }
        var database = new StudioDatabase(DatabasePath);
        await database.InitializeAsync(default);
        var media = new MediaRepository(database);
        Assert.Single(await media.PendingAnalysisAsync(default));
        var item = Assert.Single(await media.ListAsync(default));
        Assert.Equal(new MediaLoudness(-20, null), item.Loudness); // Gain encore appliqué en attendant la crête.
        Assert.False(item.IntroLoop);
    }

    [Fact]
    public async Task OnlyAMicrophoneSeenOpenHoldsTheIntro()
    {
        var database = new StudioDatabase(DatabasePath);
        await database.InitializeAsync(default);
        var console = new FakeX32Console();
        var clock = new ManualTime();
        var x32 = new X32Preferences(new SettingRepository(database));
        var channels = new X32Channels(console, x32, clock);
        using var mic = new MicOnAir(console, channels, x32, clock);
        await using var players = new StudioPlayers();
        using (new MicIntroLoop(mic, players))
        {
            await x32.SaveChannelsAsync(X32ChannelMap.Default, 5, true, [1], default);
            Assert.False(players.MicOpen); // Console absente : état inconnu, pas de boucle.
            console.Connect();
            Assert.False(players.MicOpen);
            console.Send(X32Parameter.On, 1, 1);
            console.Fader(1, .7f);
            Assert.Equal(MicState.Open, mic.State);
            Assert.True(players[PlayerId.DeckA].IntroHold.MicOpen && players[PlayerId.DeckB].IntroHold.MicOpen);
            console.Send(X32Parameter.On, 1, 0);
            Assert.False(players.MicOpen);
            console.Send(X32Parameter.On, 1, 1);
            Assert.True(players.MicOpen);
            console.Set(new X32ConsoleState(X32Status.Offline)); // Console perdue micro ouvert : la boucle lâche.
            Assert.Equal(MicState.Unknown, mic.State);
            Assert.False(players.MicOpen);
        }
        Assert.False(players.MicOpen);
    }

    public void Dispose() => directory.Delete(true);
}
