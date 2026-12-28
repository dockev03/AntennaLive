using System.IO;
using AntennaLive.Audio;
using AntennaLive.Core;
using AntennaLive.Data;
using NAudio.Wave;
using Xunit;

namespace AntennaLive.App.Tests;

public sealed class AirBufferViewModelTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();
    private readonly FakeInputs inputs = new();
    private StudioDatabase? database;
    private AirBuffer? buffer;

    private async Task<(AirBufferViewModel Model, SettingRepository Settings)> OpenAsync()
    {
        database ??= new StudioDatabase(Path.Combine(directory.FullName, "studio.db"));
        await database.InitializeAsync(default);
        var settings = new SettingRepository(database);
        buffer?.Dispose();
        buffer = new AirBuffer(inputs, Path.Combine(directory.FullName, "airbuffer"), new Clock(), () => long.MaxValue);
        var model = new AirBufferViewModel(buffer, settings);
        await model.LoadAsync();
        return (model, settings);
    }

    [Fact]
    public async Task WithoutAChosenInputNothingIsOpenedAndFourHoursAreProposed()
    {
        var (model, _) = await OpenAsync();

        Assert.Null(model.SelectedInput?.Id);
        Assert.Equal(TimeSpan.FromHours(4), model.SelectedDuration?.Value);
        Assert.Equal((AirBufferText.Off, AirBufferLight.Off), (model.Status, model.Light));
        Assert.Equal(0, inputs.Opens);
    }

    [Fact]
    public async Task TheInputAndDurationAreRememberedAndRestarted()
    {
        var (model, _) = await OpenAsync();
        model.SelectedInput = model.Inputs.Single(input => input.Id == "usb");
        await model.Changes;
        model.SelectedDuration = model.Durations.Single(duration => duration.Value == TimeSpan.FromHours(12));
        await model.Changes;
        int before = inputs.Opens;

        var (again, _) = await OpenAsync();

        Assert.Equal(("usb", TimeSpan.FromHours(12)), (again.SelectedInput?.Id, again.SelectedDuration?.Value));
        await Until(() => inputs.Opens > before);
    }

    [Fact]
    public async Task AnAbsentInputStaysChosenAndIsReportedLost()
    {
        var (model, settings) = await OpenAsync();
        model.SelectedInput = model.Inputs.Single(input => input.Id == "usb");
        await model.Changes;
        inputs.Missing = true;

        var (again, _) = await OpenAsync();
        await Until(() => buffer!.State == AirBufferState.InputLost);
        again.Refresh();

        Assert.Equal(("usb", "USB"), (again.SelectedInput?.Id, again.SelectedInput?.Name));
        Assert.Equal((AirBufferText.InputLost, AirBufferLight.Error), (again.Status, again.Light));
        Assert.Contains("usb", await settings.GetAsync(AirBufferViewModel.SettingKey, default));
    }

    [Fact]
    public async Task AnUnreadableSettingStartsNothing()
    {
        database = new StudioDatabase(Path.Combine(directory.FullName, "studio.db"));
        await database.InitializeAsync(default);
        await new SettingRepository(database).SetAsync(AirBufferViewModel.SettingKey, "\"oops\"", default);
        var folder = Directory.CreateDirectory(Path.Combine(directory.FullName, "airbuffer"));
        var old = Path.Combine(folder.FullName, "20261227-000000-000.wav");
        File.WriteAllBytes(old, [0]);

        var (model, _) = await OpenAsync();

        Assert.Equal((AirBufferText.Unreadable, AirBufferLight.Error), (model.Status, model.Light));
        Assert.True(File.Exists(old));
    }

    private static async Task Until(Func<bool> condition)
    {
        var limit = DateTime.UtcNow.AddSeconds(10);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < limit, "Condition never met.");
            await Task.Delay(10);
        }
    }

    public void Dispose()
    {
        buffer?.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        directory.Delete(true);
    }

    private sealed class Clock : IClock
    {
        public DateTimeOffset Now => new(2026, 12, 28, 18, 0, 0, TimeSpan.FromHours(1));
    }

    private sealed class Silent : IRecordingInput
    {
        public WaveFormat Format => new(48000, 16, 2);
        public void Start(RecordingData data, Action lost) { }
        public void Dispose() { }
    }

    private sealed class FakeInputs : IRecordingInputs
    {
        private int opens;

        public int Opens => Volatile.Read(ref opens);
        public bool Missing { get; set; }

        public IReadOnlyList<RecordingDevice> List() => Missing ? [] : [new("usb", "USB")];

        public IRecordingInput Open(string? id)
        {
            Interlocked.Increment(ref opens);
            return Missing ? throw new InvalidOperationException() : new Silent();
        }
    }
}
