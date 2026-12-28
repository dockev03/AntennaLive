using System.IO;
using AntennaLive.Audio;
using AntennaLive.Core;
using AntennaLive.Data;
using AntennaLive.Library;
using NAudio.Wave;
using Xunit;

namespace AntennaLive.App.Tests;

public sealed class RecorderViewModelTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();
    private readonly StudioPlayers players = new();
    private readonly FakeInput input = new();
    private StudioDatabase? database;
    private QuickRecorder? recorder;
    private CartridgeViewModel? cartridges;

    private async Task<RecorderViewModel> OpenAsync()
    {
        database ??= new StudioDatabase(Path.Combine(directory.FullName, "studio.db"));
        await database.InitializeAsync(default);
        var settings = new SettingRepository(database);
        var media = new MediaRepository(database);
        cartridges = new CartridgeViewModel(new CartridgeRepository(database), players, () => true, new CartridgePreferences(settings));
        await cartridges.LoadAsync();
        recorder?.Dispose();
        recorder = new QuickRecorder(new FakeInputs(input));
        var model = new RecorderViewModel(recorder, settings, new CategoryRepository(database), new MediaImporter(media), media,
            new FixedClock(), Path.Combine(directory.FullName, "recordings"))
        { LoadIntoCartridge = cartridges.LoadFirstFreeAsync };
        await model.LoadAsync();
        return model;
    }

    private static async Task RecordAsync(RecorderViewModel model, FakeInput input)
    {
        await model.ToggleAsync();
        input.Send(8000);
        await model.ToggleAsync();
    }

    [Fact]
    public async Task StoppingStoresTheRecordingAndLoadsTheFirstFreeCartridge()
    {
        var model = await OpenAsync();
        int changes = 0;
        model.LibraryChanged += () => changes++;

        await RecordAsync(model, input);

        var track = Assert.Single(await new MediaRepository(database!).ListAsync(default));
        Assert.Equal("Enregistrement 2026-12-28 17.45.02", track.Title);
        var category = Assert.Single(await new CategoryRepository(database!).ListAsync(default), c => c.Name == RecorderText.Category);
        Assert.Equal(category.Id, track.CategoryId);
        Assert.Equal(track.Id, cartridges!.Slots[0].Slot?.MediaId);
        Assert.False(cartridges.Slots[0].State.IsOnAir);
        Assert.Equal(string.Format(RecorderText.Loaded, track.Title, 1), model.Status);
        Assert.Equal((false, true, RecorderText.Start, 1), (model.IsRecording, model.CanToggle, model.ButtonText, changes));
    }

    [Fact]
    public async Task ASecondTakeInTheSameSecondGoesToTheNextCartridge()
    {
        var model = await OpenAsync();

        await RecordAsync(model, input);
        await RecordAsync(model, input);

        Assert.Equal(2, (await new MediaRepository(database!).ListAsync(default)).Count);
        Assert.NotEqual(cartridges!.Slots[0].Slot?.MediaId, cartridges.Slots[1].Slot?.MediaId);
        Assert.NotNull(cartridges.Slots[1].Slot);
    }

    [Fact]
    public async Task WithoutAFreeCartridgeTheRecordingStaysInTheLibrary()
    {
        var model = await OpenAsync();
        model.LoadIntoCartridge = _ => Task.FromResult<int?>(null);

        await RecordAsync(model, input);

        var track = Assert.Single(await new MediaRepository(database!).ListAsync(default));
        Assert.Equal(string.Format(RecorderText.NoFreeCartridge, track.Title), model.Status);
    }

    [Fact]
    public async Task ALostInputStillLoadsWhatWasRecordedAndSaysSo()
    {
        var model = await OpenAsync();
        await model.ToggleAsync();
        input.Send(8000);
        input.Lose();
        await model.Finished.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.NotNull(cartridges!.Slots[0].Slot);
        Assert.EndsWith(RecorderText.InputLost, model.Status);
        Assert.False(model.IsRecording);
    }

    [Fact]
    public async Task AnUnusableInputOnlyShowsAMessage()
    {
        var model = await OpenAsync();
        input.Fails = true;

        await model.ToggleAsync();

        Assert.Equal((false, true, RecorderText.StartError), (model.IsRecording, model.CanToggle, model.Status));
        Assert.Empty(await new MediaRepository(database!).ListAsync(default));
    }

    [Fact]
    public async Task TheChosenInputIsRemembered()
    {
        var model = await OpenAsync();
        Assert.Null(model.SelectedInput?.Id);

        model.SelectedInput = model.Inputs.Single(i => i.Id == "fake");
        await model.Saved;

        Assert.Equal("fake", (await OpenAsync()).SelectedInput?.Id);
    }

    public void Dispose()
    {
        cartridges?.Close();
        recorder?.Dispose();
        players.DisposeAsync().AsTask().GetAwaiter().GetResult();
        directory.Delete(true);
    }

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset Now => new(2026, 12, 28, 17, 45, 2, TimeSpan.FromHours(1));
    }

    private sealed class FakeInput : IRecordingInput
    {
        private RecordingData? data;
        private Action? lost;

        public bool Fails { get; set; }
        public WaveFormat Format => new(48000, 16, 1);

        public void Start(RecordingData data, Action lost)
        {
            if (Fails)
                throw new InvalidOperationException();
            (this.data, this.lost) = (data, lost);
        }

        public void Send(int samples) => data!(new byte[samples * 2]);
        public void Lose() => lost!();
        public void Dispose() { }
    }

    private sealed class FakeInputs(FakeInput input) : IRecordingInputs
    {
        public IReadOnlyList<RecordingDevice> List() => [new("fake", "Fake")];
        public IRecordingInput Open(string? id) => input;
    }
}
