using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Text.Json;
using AntennaLive.Audio;
using AntennaLive.Core;
using AntennaLive.Data;
using AntennaLive.Library;
using CommunityToolkit.Mvvm.ComponentModel;
using Serilog;

namespace AntennaLive.App;

/// <summary>Entrée proposée ; identifiant nul : entrée par défaut de Windows.</summary>
public sealed record RecorderInput(string? Id, string Name);

/// <summary>
/// Enregistreur rapide (CAR-10) : un appui enregistre, un second arrête ; le fichier est rangé en médiathèque puis chargé
/// dans la première cartouche libre, sans être lancé.
/// </summary>
public sealed class RecorderViewModel(QuickRecorder recorder, SettingRepository settings, CategoryRepository categories,
    MediaImporter importer, MediaRepository media, IClock clock, string folder, TimeSpan? limit = null) : ObservableObject
{
    internal const string DeviceKey = "recorder.input.v1";

    private readonly TimeSpan maximum = limit ?? TimeSpan.FromMinutes(10);
    private RecordingSession? session;
    private bool reloading;

    public ObservableCollection<RecorderInput> Inputs { get; } = [];

    public RecorderInput? SelectedInput
    {
        get;
        set
        {
            if (value is null || !SetProperty(ref field, value) || reloading)
                return;
            Saved = SaveInputAsync(value.Id);
        }
    }

    public bool IsRecording { get; private set => SetProperty(ref field, value); }
    public bool CanToggle { get; private set => SetProperty(ref field, value); } = true;
    public bool CanChangeInput { get; private set => SetProperty(ref field, value); } = true;
    public string ButtonText { get; private set => SetProperty(ref field, value); } = RecorderText.Start;
    public string Elapsed { get; private set => SetProperty(ref field, value); } = "";
    public double Level { get; private set => SetProperty(ref field, value); }
    public string Status { get; private set => SetProperty(ref field, value); } = "";

    /// <summary>Renvoie le numéro de la cartouche chargée, nul si aucune n'est libre.</summary>
    internal Func<long, Task<int?>>? LoadIntoCartridge { get; set; }

    internal event Action? LibraryChanged;

    /// <summary>Rangement du dernier enregistrement, et enregistrement du choix d'entrée.</summary>
    internal Task Finished { get; private set; } = Task.CompletedTask;
    internal Task Saved { get; private set; } = Task.CompletedTask;

    public async Task LoadAsync()
    {
        string? saved = null;
        try
        {
            if (await settings.GetAsync(DeviceKey, CancellationToken.None) is { } json)
                saved = JsonSerializer.Deserialize<string>(json);
        }
        catch (Exception ex)
        {
            Log.Warning("Enregistreur : entrée enregistrée illisible ({ErrorType})", ex.GetType().Name);
        }
        await ShowInputsAsync(saved);
    }

    public Task ReloadInputsAsync() => ShowInputsAsync(SelectedInput?.Id);

    private async Task ShowInputsAsync(string? wanted)
    {
        IReadOnlyList<RecordingDevice> devices = [];
        try
        {
            devices = await Task.Run(recorder.ListDevices);
        }
        catch (Exception ex)
        {
            Log.Warning("Enregistreur : entrées audio illisibles ({ErrorType})", ex.GetType().Name);
        }

        reloading = true;
        try
        {
            RecorderInput[] wantedList =
                [new(null, RecorderText.DefaultInput), .. devices.Select(device => new RecorderInput(device.Id, device.Name))];
            if (!Inputs.SequenceEqual(wantedList))
            {
                Inputs.Clear();
                foreach (var input in wantedList)
                    Inputs.Add(input);
            }
            // Entrée retenue absente : retour à l'entrée par défaut, sans oublier le choix enregistré.
            SelectedInput = Inputs.FirstOrDefault(input => input.Id == wanted) ?? Inputs[0];
        }
        finally
        {
            reloading = false;
        }
    }

    private async Task SaveInputAsync(string? id)
    {
        try
        {
            await settings.SetAsync(DeviceKey, JsonSerializer.Serialize(id), CancellationToken.None);
        }
        catch (Exception ex)
        {
            Log.Warning("Enregistreur : choix d'entrée non enregistré ({ErrorType})", ex.GetType().Name);
        }
    }

    public async Task ToggleAsync()
    {
        if (!CanToggle)
            return;
        CanToggle = false;
        if (session is { } running)
        {
            running.Stop();
            await Finished;
            return;
        }

        string? device = SelectedInput?.Id;
        try
        {
            var started = await Task.Run(() => recorder.Start(device, NewPath(), maximum));
            session = started;
            IsRecording = true;
            CanChangeInput = false;
            ButtonText = RecorderText.Stop;
            Status = "";
            Refresh();
            // Rétabli avant le rangement : un enregistrement déjà fini ne doit pas rouvrir le bouton pendant qu'il se range.
            CanToggle = true;
            Finished = FinishAsync(started);
        }
        catch (Exception ex)
        {
            Log.Warning("Enregistreur : démarrage impossible ({ErrorType})", ex.GetType().Name);
            Status = RecorderText.StartError;
            CanToggle = true;
        }
    }

    /// <summary>Appelé à 30 Hz par la fenêtre principale.</summary>
    public void Refresh()
    {
        if (session is not { } running || !IsRecording)
            return;
        Elapsed = string.Format(CultureInfo.InvariantCulture, "{0:m\\:ss} / {1:m\\:ss}", running.Duration, maximum);
        Level = running.Peak;
    }

    private string NewPath()
    {
        Directory.CreateDirectory(folder);
        string name = string.Format(RecorderText.FileName,
            clock.Now.ToString("yyyy-MM-dd HH.mm.ss", CultureInfo.InvariantCulture));
        string path = Path.Combine(folder, name + ".wav");
        for (int i = 2; File.Exists(path); i++)
            path = Path.Combine(folder, $"{name} ({i}).wav");
        return path;
    }

    // Arrêt demandé, durée maximale, entrée perdue ou disque en défaut : tout passe par ici.
    private async Task FinishAsync(RecordingSession finished)
    {
        var result = await finished.Completion;
        CanToggle = false;
        IsRecording = false;
        ButtonText = RecorderText.Start;
        Level = 0;
        Elapsed = "";
        try
        {
            if (result.Path is not { } path)
            {
                Status = result.End == RecordingEnd.WriteFailed ? RecorderText.WriteFailed : RecorderText.Nothing;
                return;
            }
            Status = RecorderText.Saving;
            Status = string.Join(' ', new[] { await StoreAsync(path), Reason(result.End), result.HasGaps ? RecorderText.Gaps : "" }
                .Where(text => text.Length > 0));
        }
        finally
        {
            session = null;
            CanChangeInput = true;
            CanToggle = true;
        }
    }

    private static string Reason(RecordingEnd end) => end switch
    {
        RecordingEnd.InputLost => RecorderText.InputLost,
        RecordingEnd.WriteFailed => RecorderText.WriteFailed,
        RecordingEnd.LimitReached => RecorderText.LimitReached,
        _ => ""
    };

    private async Task<string> StoreAsync(string path)
    {
        try
        {
            var token = CancellationToken.None;
            var category = (await categories.ListAsync(token)).FirstOrDefault(c => c.ParentId is null &&
                string.Equals(c.Name, RecorderText.Category, StringComparison.OrdinalIgnoreCase));
            long categoryId = category?.Id ?? await categories.AddAsync(RecorderText.Category, null, null, token);
            await importer.ImportAsync([path], categoryId, null, token);
            if ((await media.FindPathsAsync([path], token)).FirstOrDefault() is not { } track)
                return string.Format(RecorderText.SaveError, path);
            LibraryChanged?.Invoke();

            int? cartridge = LoadIntoCartridge is null ? null : await LoadIntoCartridge(track.Id);
            return cartridge is { } number
                ? string.Format(RecorderText.Loaded, track.Title, number)
                : string.Format(RecorderText.NoFreeCartridge, track.Title);
        }
        catch (Exception ex)
        {
            Log.Error("Enregistreur : rangement impossible ({ErrorType})", ex.GetType().Name);
            return string.Format(RecorderText.SaveError, path);
        }
    }
}
