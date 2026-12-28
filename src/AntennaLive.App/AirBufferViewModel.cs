using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using AntennaLive.Audio;
using AntennaLive.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using Serilog;

namespace AntennaLive.App;

/// <summary>Durée gardée proposée, avec la place qu'elle demande.</summary>
public sealed record AirBufferDuration(TimeSpan Value, string Label);

public enum AirBufferLight
{
    Off,
    Ok,
    Warning,
    Error
}

/// <summary>Réglage et voyant du tampon antenne (ANI-12).</summary>
public sealed class AirBufferViewModel : ObservableObject
{
    internal const string SettingKey = "airbuffer.v1";

    /// <summary>48 kHz, 16 bits, stéréo : ce que livre le retour d'une console.</summary>
    private const double BytesPerSecond = 48000 * 2 * 2;

    private sealed record Saved(string? Input, string? Name, int Minutes);

    private readonly AirBuffer buffer;
    private readonly SettingRepository settings;
    private string? savedInput;
    private bool reloading;
    private AirBufferState? shown;

    public AirBufferViewModel(AirBuffer buffer, SettingRepository settings)
    {
        this.buffer = buffer;
        this.settings = settings;
        TimeSpan[] offered =
        [
            AirBuffer.MinimumRetention, TimeSpan.FromHours(1), TimeSpan.FromHours(2), AirBuffer.DefaultRetention,
            TimeSpan.FromHours(6), TimeSpan.FromHours(8), TimeSpan.FromHours(12), AirBuffer.MaximumRetention
        ];
        Durations = [.. offered.Select(Duration)];
        buffer.StateChanged += state => Log.Information("Tampon antenne : {State}", state);
    }

    public ObservableCollection<RecorderInput> Inputs { get; } = [];
    public IReadOnlyList<AirBufferDuration> Durations { get; private set; }

    public RecorderInput? SelectedInput
    {
        get;
        set
        {
            if (value is null || !SetProperty(ref field, value) || reloading)
                return;
            savedInput = value.Id;
            Changes = ApplyAsync();
        }
    }

    public AirBufferDuration? SelectedDuration
    {
        get;
        set
        {
            if (value is null || !SetProperty(ref field, value) || reloading)
                return;
            Changes = ApplyAsync();
        }
    }

    public bool CanChange { get; private set => SetProperty(ref field, value); }
    public string Status { get; private set => SetProperty(ref field, value); } = "";
    public AirBufferLight Light { get; private set => SetProperty(ref field, value); }

    /// <summary>Enregistrement du dernier choix.</summary>
    internal Task Changes { get; private set; } = Task.CompletedTask;

    /// <summary>Au lancement, sans attendre le cartoucheur : le tampon tourne dès que le studio est ouvert.</summary>
    public async Task LoadAsync()
    {
        Saved? saved = null;
        bool unreadable = false;
        try
        {
            if (await settings.GetAsync(SettingKey, CancellationToken.None) is { } json)
                saved = JsonSerializer.Deserialize<Saved>(json);
        }
        catch (Exception ex)
        {
            unreadable = true;
            Log.Warning("Tampon antenne : réglage illisible ({ErrorType})", ex.GetType().Name);
        }

        var keep = TimeSpan.FromMinutes(saved?.Minutes ?? AirBuffer.DefaultRetention.TotalMinutes);
        keep = TimeSpan.FromTicks(Math.Clamp(keep.Ticks, AirBuffer.MinimumRetention.Ticks, AirBuffer.MaximumRetention.Ticks));
        savedInput = saved?.Input;
        await ShowInputsAsync(saved?.Name);

        reloading = true;
        // Durée réglée hors de la liste : elle y est ajoutée, pas remplacée.
        if (Durations.All(duration => duration.Value != keep))
        {
            Durations = [.. Durations.Append(Duration(keep)).OrderBy(duration => duration.Value)];
            OnPropertyChanged(nameof(Durations));
        }
        SelectedDuration = Durations.First(duration => duration.Value == keep);
        reloading = false;
        CanChange = true;

        // Réglage illisible : rien n'est configuré, pour ne pas purger selon une durée qui n'est pas celle du studio.
        if (unreadable)
            (Status, Light) = (AirBufferText.Unreadable, AirBufferLight.Error);
        else
        {
            buffer.Configure(savedInput, keep);
            Refresh();
        }
    }

    public Task ReloadInputsAsync() => ShowInputsAsync(SelectedInput?.Name);

    /// <summary>Appelé par la minuterie du cartoucheur : le voyant suit le thread du tampon.</summary>
    public void Refresh()
    {
        var state = buffer.State;
        if (!CanChange || state == shown)
            return;
        shown = state;
        (Status, Light) = state switch
        {
            AirBufferState.Starting => (AirBufferText.Starting, AirBufferLight.Warning),
            AirBufferState.Active => (AirBufferText.Active, AirBufferLight.Ok),
            AirBufferState.Reduced => (AirBufferText.Reduced, AirBufferLight.Warning),
            AirBufferState.InputLost => (AirBufferText.InputLost, AirBufferLight.Error),
            AirBufferState.DiskError => (AirBufferText.DiskError, AirBufferLight.Error),
            _ => (AirBufferText.Off, AirBufferLight.Off)
        };
    }

    private static AirBufferDuration Duration(TimeSpan value) => new(value, string.Format(CultureInfo.CurrentCulture,
        AirBufferText.Duration,
        value.TotalMinutes < 60
            ? string.Format(CultureInfo.CurrentCulture, AirBufferText.Minutes, value.TotalMinutes)
            : string.Format(CultureInfo.CurrentCulture, AirBufferText.Hours, value.TotalHours),
        value.TotalSeconds * BytesPerSecond / 1e9));

    private async Task ShowInputsAsync(string? savedName)
    {
        IReadOnlyList<RecordingDevice> devices = [];
        try
        {
            devices = await Task.Run(buffer.ListDevices);
        }
        catch (Exception ex)
        {
            Log.Warning("Tampon antenne : entrées audio illisibles ({ErrorType})", ex.GetType().Name);
        }

        List<RecorderInput> wanted =
            [new(null, AirBufferText.NoInput), .. devices.Select(device => new RecorderInput(device.Id, device.Name))];
        // Entrée retenue absente : elle reste choisie, le tampon la reprendra à son retour.
        if (savedInput is { } id && wanted.All(input => input.Id != id))
            wanted.Add(new(id, savedName ?? AirBufferText.MissingInput));

        reloading = true;
        if (!Inputs.SequenceEqual(wanted))
        {
            Inputs.Clear();
            foreach (var input in wanted)
                Inputs.Add(input);
        }
        SelectedInput = Inputs.First(input => input.Id == savedInput);
        reloading = false;
    }

    private async Task ApplyAsync()
    {
        if (SelectedDuration is not { } duration)
            return;
        buffer.Configure(savedInput, duration.Value);
        shown = null;
        Refresh();
        try
        {
            var saved = new Saved(savedInput, savedInput is null ? null : SelectedInput?.Name, (int)duration.Value.TotalMinutes);
            await settings.SetAsync(SettingKey, JsonSerializer.Serialize(saved), CancellationToken.None);
        }
        catch (Exception ex)
        {
            Log.Warning("Tampon antenne : réglage non enregistré ({ErrorType})", ex.GetType().Name);
        }
    }
}
