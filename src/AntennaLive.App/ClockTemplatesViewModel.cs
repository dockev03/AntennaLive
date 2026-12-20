using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using AntennaLive.Core;
using AntennaLive.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using Serilog;

namespace AntennaLive.App;

/// <summary>Un emplacement affiché dans l'éditeur de modèle.</summary>
internal sealed record ClockSlotRow(ClockSlot Slot, string CategoryName)
{
    public string Kind => ClockTemplatesViewModel.KindName(Slot.Kind);
    public string Label => Slot.Label;
    public string Duration => Slot.Duration > TimeSpan.Zero ? RundownRow.FormatDuration(Slot.Duration) : "";
    public string Category => CategoryName;
}

/// <summary>Modèles d'émission (CON-21) : édition d'une horloge et génération d'un conducteur vierge, hors antenne.</summary>
internal sealed class ClockTemplatesViewModel(ClockRepository clocks, RundownRepository rundowns, CategoryRepository categories,
    SettingRepository settings, DateOnly today, Func<string, bool> confirm, PlaylistFiller? playlist = null) : ObservableObject
{
    internal const string SeededKey = "clock.seeded.v1";
    private static readonly TimeSpan MusicHour = TimeSpan.FromHours(1);

    private readonly Dictionary<long, string> categoryNames = [];

    public IReadOnlyList<ClockTemplate> Templates { get; private set => SetProperty(ref field, value); } = [];
    public IReadOnlyList<Category> Categories { get; private set => SetProperty(ref field, value); } = [];
    public ObservableCollection<ClockSlotRow> Slots { get; } = [];

    public ClockTemplate? Selected
    {
        get;
        set
        {
            if (!SetProperty(ref field, value))
                return;
            Load(value);
            OnPropertyChanged(nameof(HasSelection));
        }
    }

    public bool HasSelection => Selected is not null;

    /// <summary>La génération automatique (CON-22) est disponible : médiathèque et journal de diffusion branchés.</summary>
    public bool CanFill => playlist is not null;

    /// <summary>Remplir les emplacements musicaux à la génération ; sinon ils restent « à choisir » (CON-21).</summary>
    public bool FillPlaylist { get; set => SetProperty(ref field, value); } = playlist is not null;
    public string Name { get; set => SetProperty(ref field, value); } = "";

    /// <summary>Durée visée en minutes ; une saisie illisible reste 0 et fait refuser l'enregistrement.</summary>
    public int TargetMinutes { get => field; set { if (SetProperty(ref field, value)) OnPropertyChanged(nameof(Summary)); } }

    public ClockSlotRow? SelectedSlot { get; set => SetProperty(ref field, value); }
    public string Status { get; private set => SetProperty(ref field, value); } = "";
    public bool IsReady { get; private set => SetProperty(ref field, value); } = true;

    public string Summary
    {
        get
        {
            var current = Current();
            var gap = current.Gap;
            string gapText = gap == TimeSpan.Zero ? ClockText.GapExact :
                gap > TimeSpan.Zero ? string.Format(ClockText.GapFree, RundownRow.FormatDuration(gap)) :
                string.Format(ClockText.GapOver, RundownRow.FormatDuration(-gap));
            return string.Format(ClockText.Summary, RundownRow.FormatDuration(current.Planned),
                RundownRow.FormatDuration(current.Target), gapText);
        }
    }

    internal static string KindName(ClockSlotKind kind) => kind switch
    {
        ClockSlotKind.Jingle => ClockText.KindJingle,
        ClockSlotKind.Track => ClockText.KindTrack,
        ClockSlotKind.Advert => ClockText.KindAdvert,
        ClockSlotKind.Chronicle => ClockText.KindChronicle,
        ClockSlotKind.Stop => ClockText.KindStop,
        _ => ClockText.KindNote
    };

    /// <summary>Le modèle tel qu'il est à l'écran, enregistré ou non.</summary>
    internal ClockTemplate Current() =>
        new(Selected?.Id ?? 0, Name, TimeSpan.FromMinutes(Math.Max(TargetMinutes, 0)), [.. Slots.Select(row => row.Slot)]);

    public Task LoadAsync() => RunAsync(async () =>
    {
        await SeedAsync();
        await ReloadAsync(null);
        return "";
    });

    public Task NewAsync() => RunAsync(async () =>
    {
        var names = (await clocks.ListAsync(default)).Select(t => t.Name).ToHashSet(StringComparer.CurrentCultureIgnoreCase);
        string name = ClockText.NewName;
        for (int n = 2; names.Contains(name); n++)
            name = $"{ClockText.NewName} {n}";
        var created = await clocks.SaveAsync(new(0, name, MusicHour, []), default);
        await ReloadAsync(created?.Id);
        return ClockText.Saved;
    });

    public Task SaveAsync() => RunAsync(async () =>
    {
        if (Selected is null)
            return "";
        try
        {
            if (await clocks.SaveAsync(Current(), default) is not { } saved)
                return ClockText.Gone;
            await ReloadAsync(saved.Id);
            return ClockText.Saved;
        }
        catch (ArgumentException error)
        {
            return error.Message.StartsWith("Name", StringComparison.Ordinal) ? ClockText.NameTaken : ClockText.Invalid;
        }
    });

    public Task DeleteAsync() => RunAsync(async () =>
    {
        if (Selected is not { } template)
            return "";
        if (!confirm(string.Format(ClockText.ConfirmDelete, template.Name)))
            return "";
        await clocks.DeleteAsync(template.Id, default);
        await ReloadAsync(null);
        return ClockText.Deleted;
    });

    /// <summary>Crée un conducteur vierge daté du jour (CON-21). L'antenne n'est pas touchée : le conducteur s'ouvre ensuite à la demande.</summary>
    public Task GenerateAsync() => RunAsync(async () =>
    {
        var template = Current();
        if (Selected is null)
            return "";
        if (template.Slots.Count == 0)
            return ClockText.Empty;
        string name = string.Format(ClockText.GeneratedName, template.Name, RundownStore.Format(today));
        name = name[..Math.Min(name.Length, RundownRepository.MaxNameLength)];
        IReadOnlyList<PlaylistChoice> choices = FillPlaylist && playlist is not null
            ? await playlist.FillAsync(template, Categories, today, default) : [];
        await rundowns.ImportAsync(name, today, ToItems(template, choices), default);
        string created = string.Format(ClockText.Generated, name);
        return choices.Count == 0 ? created : created + " " + FillReport(choices);
    });

    /// <summary>Règles de rotation et de séparation enregistrées (CON-22) ; nul si la génération automatique n'est pas branchée.</summary>
    internal async Task<PlaylistRules?> LoadRulesAsync() => playlist is null ? null : await playlist.LoadRulesAsync(default);

    /// <summary>Enregistre les règles ; l'appelant a vérifié le mode Admin.</summary>
    public Task SaveRulesAsync(PlaylistRules rules) => RunAsync(async () =>
    {
        if (playlist is null)
            return "";
        if (!rules.IsValid)
            return ClockText.RulesInvalid;
        await playlist.SaveRulesAsync(rules, default);
        return ClockText.RulesSaved;
    });

    internal static string FillReport(IReadOnlyList<PlaylistChoice> choices)
    {
        int filled = choices.Count(c => c.Pick.IsFilled);
        int relaxed = choices.Count(c => c.Pick.Relaxation != PlaylistRelaxation.None);
        string report = string.Format(ClockText.FillReport, filled, choices.Count - filled);
        return relaxed == 0 ? report : report + " " + string.Format(ClockText.FillRelaxed, relaxed);
    }

    internal void AddSlot(ClockSlot slot)
    {
        Slots.Add(Row(slot));
        OnPropertyChanged(nameof(Summary));
    }

    internal void ReplaceSelectedSlot(ClockSlot slot)
    {
        int index = SelectedSlot is null ? -1 : Slots.IndexOf(SelectedSlot);
        if (index < 0)
            return;
        Slots[index] = Row(slot);
        SelectedSlot = Slots[index];
        OnPropertyChanged(nameof(Summary));
    }

    internal void RemoveSelectedSlot()
    {
        if (SelectedSlot is { } row)
            Slots.Remove(row);
        OnPropertyChanged(nameof(Summary));
    }

    internal void MoveSelectedSlot(int offset)
    {
        int index = SelectedSlot is null ? -1 : Slots.IndexOf(SelectedSlot);
        int target = index + offset;
        if (index < 0 || target < 0 || target >= Slots.Count)
            return;
        var row = Slots[index];
        Slots.Move(index, target);
        SelectedSlot = row;
    }

    /// <summary>
    /// Lignes du conducteur : un titre pour un emplacement rempli par la génération automatique (CON-22), sinon « à choisir »
    /// avec la durée visible dans le texte.
    /// </summary>
    internal List<RundownItem> ToItems(ClockTemplate template, IReadOnlyList<PlaylistChoice> choices)
    {
        var bySlot = choices.Where(c => c.Media is not null).ToDictionary(c => c.Pick.SlotIndex, c => c.Media!);
        var lines = ClockBuilder.Build(template);
        List<RundownItem> items = new(lines.Count);
        for (int index = 0; index < lines.Count; index++)
        {
            var line = lines[index];
            items.Add(bySlot.TryGetValue(index, out var media)
                ? new RundownItem(Guid.NewGuid(), RundownItemKind.Track, media.Id, media.Title, media.Artist,
                    PlaylistFiller.PlayableDuration(media), RundownTransition.Auto, null)
                : new RundownItem(Guid.NewGuid(), line.Kind, null, LineText(line), null, line.Duration, RundownTransition.Auto, null));
        }
        return items;
    }

    private string LineText(ClockLine line)
    {
        var slot = line.Slot;
        string text = slot.CategoryId is { } id && categoryNames.TryGetValue(id, out var category)
            ? string.Format(ClockText.WithCategory, slot.Label, category) : slot.Label;
        if (!slot.IsPlaceholder)
            return text;
        return slot.Duration > TimeSpan.Zero
            ? string.Format(ClockText.PlaceholderTimed, text, RundownRow.FormatDuration(slot.Duration))
            : string.Format(ClockText.Placeholder, text);
    }

    private ClockSlotRow Row(ClockSlot slot) =>
        new(slot, slot.CategoryId is { } id && categoryNames.TryGetValue(id, out var name) ? name : "");

    private void Load(ClockTemplate? template)
    {
        Slots.Clear();
        SelectedSlot = null;
        Name = template?.Name ?? "";
        TargetMinutes = template is null ? 0 : (int)template.Target.TotalMinutes;
        foreach (var slot in template?.Slots ?? [])
            Slots.Add(Row(slot));
        OnPropertyChanged(nameof(Summary));
    }

    private async Task ReloadAsync(long? selectedId)
    {
        Categories = await categories.ListAsync(default);
        categoryNames.Clear();
        foreach (var category in Categories)
            categoryNames[category.Id] = category.Name;
        Templates = await clocks.ListAsync(default);
        var wanted = Templates.FirstOrDefault(t => t.Id == selectedId) ?? (selectedId is null ? Templates.FirstOrDefault() : null);
        if (wanted is not null && ReferenceEquals(wanted, Selected))
            Load(wanted); // même objet : le setter ne relit pas
        Selected = wanted;
    }

    /// <summary>Deux modèles d'exemple à la toute première ouverture ; supprimés, ils ne reviennent pas.</summary>
    private async Task SeedAsync()
    {
        if (await settings.GetAsync(SeededKey, default) is not null)
            return;
        if ((await clocks.ListAsync(default)).Count == 0)
        {
            TimeSpan Min(double minutes) => TimeSpan.FromMinutes(minutes);
            ClockSlot Track() => new(ClockSlotKind.Track, ClockText.SeedTrack, Min(3.5));
            await clocks.SaveAsync(new(0, ClockText.HourMusic, MusicHour,
            [
                new(ClockSlotKind.Jingle, ClockText.SeedJingle, Min(0.25)),
                Track(), Track(), Track(),
                new(ClockSlotKind.Advert, ClockText.SeedAdvert, Min(3)),
                new(ClockSlotKind.Chronicle, ClockText.SeedChronicle, Min(4)),
                Track(), Track(), Track(), Track()
            ]), default);
            await clocks.SaveAsync(new(0, ClockText.HourTalk, MusicHour,
            [
                new(ClockSlotKind.Jingle, ClockText.SeedJingle, Min(0.25)),
                new(ClockSlotKind.Chronicle, ClockText.SeedNews, Min(5)),
                new(ClockSlotKind.Chronicle, ClockText.SeedGuest, Min(20)),
                new(ClockSlotKind.Advert, ClockText.SeedAdvert, Min(3)),
                new(ClockSlotKind.Chronicle, ClockText.SeedChronicle, Min(10))
            ]), default);
        }
        await settings.SetAsync(SeededKey, JsonSerializer.Serialize(true), default);
    }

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
            Log.Warning("Modèles d'émission : {ErrorType}", error.GetType().Name);
            Status = ClockText.Failed;
        }
        finally { IsReady = true; }
    }

    internal static bool TryParseDuration(string text, out TimeSpan duration)
    {
        text = text.Trim();
        if (text.Length == 0)
        {
            duration = default;
            return true;
        }
        return TimeSpan.TryParseExact(text, [@"m\:ss", @"mm\:ss"], CultureInfo.InvariantCulture, out duration);
    }
}
