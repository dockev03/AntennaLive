using System.IO;
using System.Text.Json;
using AntennaLive.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using Serilog;

namespace AntennaLive.App;

/// <summary>Ce que la liste des conducteurs demande à la fenêtre qui joue le conducteur ouvert.</summary>
internal interface IRundownHost
{
    long? OpenId { get; }
    Task<bool> OpenRundownAsync(long id);
    /// <summary>Enregistre ce qui ne l'est pas encore. Faux en cas d'échec.</summary>
    Task<bool> FlushAsync();
    void Renamed(RundownInfo info);
    bool Confirm(string question);
}

internal sealed record RundownChoice(RundownInfo Info, bool IsOpen)
{
    public string Name => Info.Name;
    public string Date => Info.AirDate is { } date ? RundownStore.Format(date) : RundownText.NoDate;
    public int Items => Info.Items;
    public string Mark => IsOpen ? RundownText.Current : "";
}

/// <summary>Gestion des conducteurs enregistrés (CON-16) : créer, ouvrir, renommer, dater, dupliquer, supprimer.</summary>
internal sealed class RundownListViewModel(RundownStore store, IRundownHost host) : ObservableObject
{
    public IReadOnlyList<RundownChoice> Rundowns { get; private set => SetProperty(ref field, value); } = [];

    public RundownChoice? Selected
    {
        get;
        set
        {
            if (!SetProperty(ref field, value))
                return;
            Name = value?.Name ?? "";
            Date = value?.Info.AirDate?.ToDateTime(default);
            OnPropertyChanged(nameof(HasSelection));
        }
    }

    public bool HasSelection => Selected is not null;

    /// <summary>Modèles d'émission (CON-21) ; nul si l'application n'a pas de dépôt de modèles.</summary>
    internal ClockTemplatesViewModel? CreateClockModel() => store.Clocks is { } clocks
        ? new(clocks, store.Rundowns, store.Categories, store.Settings, store.Today, host.Confirm, store.Playlist) : null;

    public string Name { get; set => SetProperty(ref field, value); } = "";
    public DateTime? Date { get; set => SetProperty(ref field, value); }
    public string Status { get; private set => SetProperty(ref field, value); } = "";
    public bool IsReady { get; private set => SetProperty(ref field, value); } = true;

    public Task LoadAsync() => RunAsync(async () =>
    {
        await host.FlushAsync(); // Le nombre de lignes affiché compte les dernières modifications.
        await ReloadAsync(host.OpenId);
        return "";
    });

    public Task CreateAsync() => RunAsync(async () =>
    {
        await ReloadAsync((await store.CreateAsync(default)).Id);
        return RundownText.Created;
    });

    public Task SaveAsync() => RunAsync(async () => await SaveSelectedAsync() ?? RundownText.Saved);

    public Task ExportAsync(string path, CancellationToken token) => RunAsync(async () =>
    {
        if (Selected is not { } choice)
            return "";
        if (choice.IsOpen && !await host.FlushAsync())
            return RundownText.Failed;
        return await store.ExportAsync(choice.Info.Id, path, token) ? RundownText.Exported : RundownText.Gone;
    });

    public Task ImportAsync(string path, Func<RundownFileRow, string?> chooseMedia, CancellationToken token) => RunAsync(async () =>
    {
        try
        {
            var (info, missing) = await store.ImportAsync(path, chooseMedia, token);
            await ReloadAsync(info.Id);
            return missing == 0 ? RundownText.Imported : string.Format(RundownText.ImportedWithMissing, missing);
        }
        catch (Exception error) when (error is JsonException or InvalidDataException)
        {
            return RundownText.InvalidFile;
        }
    });

    public Task DuplicateAsync() => RunAsync(async () =>
    {
        if (Selected is not { } choice)
            return "";
        if (choice.IsOpen && !await host.FlushAsync())
            return RundownText.Failed;
        string suffixOnly = string.Format(RundownText.Copy, "");
        string name = choice.Name[..Math.Min(choice.Name.Length, RundownRepository.MaxNameLength - suffixOnly.Length)];
        var copy = await store.Rundowns.DuplicateAsync(choice.Info.Id, string.Format(RundownText.Copy, name), store.Today, default);
        await ReloadAsync(copy?.Id);
        return copy is null ? RundownText.Gone : RundownText.Duplicated;
    });

    public Task DeleteAsync() => RunAsync(async () =>
    {
        if (Selected is not { } choice)
            return "";
        if (choice.Info.Id == host.OpenId)
            return RundownText.CurrentNotDeletable;
        if (!host.Confirm(string.Format(RundownText.ConfirmDelete, choice.Name)))
            return "";
        await store.Rundowns.DeleteAsync(choice.Info.Id, default);
        await ReloadAsync(host.OpenId);
        return RundownText.Deleted;
    });

    /// <summary>Vrai si le conducteur est ouvert : la fenêtre peut se fermer. Un nom modifié est d'abord enregistré.</summary>
    public async Task<bool> OpenAsync()
    {
        bool opened = false;
        await RunAsync(async () =>
        {
            if (Selected is not { } choice)
                return "";
            if ((Name.Trim() != choice.Name || DateOf(Date) != choice.Info.AirDate) && await SaveSelectedAsync() is { } problem)
                return problem;
            opened = await host.OpenRundownAsync(choice.Info.Id);
            return "";
        });
        return opened;
    }

    /// <summary>Nul si tout va bien, sinon le message à afficher.</summary>
    private async Task<string?> SaveSelectedAsync()
    {
        if (Selected is not { } choice)
            return "";
        if (string.IsNullOrWhiteSpace(Name) || Name.Trim().Length > RundownRepository.MaxNameLength)
            return RundownText.NameInvalid;
        bool found = await store.Rundowns.UpdateAsync(choice.Info.Id, Name, DateOf(Date), default);
        await ReloadAsync(choice.Info.Id);
        if (!found)
            return RundownText.Gone;
        host.Renamed(Selected!.Info);
        return null;
    }

    private async Task ReloadAsync(long? selectedId)
    {
        Rundowns = [.. (await store.Rundowns.ListAsync(default)).Select(info => new RundownChoice(info, info.Id == host.OpenId))];
        Selected = Rundowns.FirstOrDefault(choice => choice.Info.Id == selectedId);
    }

    private static DateOnly? DateOf(DateTime? date) => date is { } value ? DateOnly.FromDateTime(value) : null;

    private async Task RunAsync(Func<Task<string>> action)
    {
        if (!IsReady)
            return;
        IsReady = false;
        Status = "";
        try { Status = await action(); }
        catch (OperationCanceledException) { }
        catch (Exception error)
        {
            Log.Warning("Conducteurs enregistrés : {ErrorType}", error.GetType().Name);
            Status = RundownText.Failed;
        }
        finally { IsReady = true; }
    }
}
