using System.IO;
using System.Globalization;
using System.Text.Json;
using AntennaLive.Data;

namespace AntennaLive.App;

/// <summary>
/// Réglages de la synchronisation de la médiathèque AzuraCast (AZC-03, ADR-39) : dossier local où les fichiers sont cherchés
/// puis téléchargés, et planning (jours de la semaine, une ou plusieurs heures locales). Aucun secret : la clé API reste
/// celle d'AzuraCast, dans <c>integrations.v1</c>.
/// </summary>
internal sealed record AzuraCastLibrarySettings(string Folder = "", bool Scheduled = false, DayOfWeek[]? Days = null,
    TimeOnly[]? Times = null, string? UploadFolder = null)
{
    /// <summary>Dossier de destination des envois dans AzuraCast (AZC-10).</summary>
    public string UploadFolderOrDefault => UploadFolder is { Length: > 0 } folder ? folder : AzuraCastUploadRules.DefaultFolder;

    public const int MaxTimes = 8;

    public IReadOnlyList<DayOfWeek> DaysOrEmpty => Days ?? [];
    public IReadOnlyList<TimeOnly> TimesOrEmpty => Times ?? [];
    public bool HasFolder => Folder.Length > 0;

    public bool IsValid =>
        (Folder.Length == 0 || IsFolder(Folder)) &&
        AzuraCastUploadRules.IsFolder(UploadFolderOrDefault) &&
        DaysOrEmpty.All(Enum.IsDefined) && DaysOrEmpty.Distinct().Count() == DaysOrEmpty.Count &&
        TimesOrEmpty.Count <= MaxTimes && TimesOrEmpty.Distinct().Count() == TimesOrEmpty.Count &&
        TimesOrEmpty.All(time => time.Second == 0 && time.Millisecond == 0) &&
        (!Scheduled || DaysOrEmpty.Count > 0 && TimesOrEmpty.Count > 0);

    /// <summary>Chemin absolu complet (disque local ou partage réseau).</summary>
    public static bool IsFolder(string folder)
    {
        try
        {
            return Path.IsPathFullyQualified(folder) && Path.GetFullPath(folder) == folder &&
                folder.IndexOfAny(Path.GetInvalidPathChars()) < 0;
        }
        catch (Exception error) when (error is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    /// <summary>Heures saisies « 06:00, 18:30 » : vide autorisé ; null si une heure est illisible ou répétée.</summary>
    public static TimeOnly[]? ParseTimes(string text)
    {
        var times = new List<TimeOnly>();
        foreach (string part in text.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries))
        {
            if (!TimeOnly.TryParseExact(part, ["H:mm", "HH:mm"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) ||
                times.Contains(time))
                return null;
            times.Add(time);
        }
        return times.Count <= MaxTimes ? [.. times.Order()] : null;
    }

    public static string FormatTimes(IEnumerable<TimeOnly> times) =>
        string.Join(", ", times.Select(time => time.ToString("HH:mm", CultureInfo.InvariantCulture)));
}

internal sealed class AzuraCastLibraryPreferences(SettingRepository repository)
{
    internal const string Key = "azuracast.library.v1";
    private AzuraCastLibrarySettings current = new();
    public AzuraCastLibrarySettings Current => Volatile.Read(ref current);
    public bool LoadFailed { get; private set; }
    public event Action? Changed;

    public async Task LoadAsync(CancellationToken token)
    {
        try
        {
            var json = await repository.GetAsync(Key, token).ConfigureAwait(false);
            if (json is null)
                return;
            var stored = JsonSerializer.Deserialize<AzuraCastLibrarySettings>(json);
            if (stored is { IsValid: true })
                Volatile.Write(ref current, Normalize(stored));
            else
                LoadFailed = true;
        }
        catch (Exception) when (!token.IsCancellationRequested)
        {
            LoadFailed = true;
        }
    }

    public async Task<bool> SaveAsync(AzuraCastLibrarySettings settings, CancellationToken token)
    {
        settings = Normalize(settings with { Folder = settings.Folder.Trim() });
        if (!settings.IsValid)
            return false;
        await repository.SetAsync(Key, JsonSerializer.Serialize(settings), token).ConfigureAwait(false);
        Volatile.Write(ref current, settings);
        LoadFailed = false;
        Changed?.Invoke();
        return true;
    }

    private static AzuraCastLibrarySettings Normalize(AzuraCastLibrarySettings settings) => settings with
    {
        Days = [.. settings.DaysOrEmpty.Order()],
        Times = [.. settings.TimesOrEmpty.Order()],
        UploadFolder = settings.UploadFolder?.Trim().Trim('/')
    };
}

/// <summary>
/// Règle du planning (ADR-39) : un créneau est un jour de la semaine et une heure locale. Il est dû s'il tombe dans
/// l'intervalle ]depuis, maintenant]. Une heure qui n'existe pas (passage à l'heure d'été) est prise une heure plus tard ;
/// une heure qui existe deux fois (retour à l'heure d'hiver) ne compte qu'une fois, à la première.
/// </summary>
internal static class LibrarySchedule
{
    private static readonly TimeSpan MaxLookBack = TimeSpan.FromDays(8);

    public static bool SlotPassed(AzuraCastLibrarySettings settings, DateTimeOffset since, DateTimeOffset now, TimeZoneInfo zone)
    {
        if (!settings.Scheduled || now <= since)
            return false;
        if (now - since > MaxLookBack)
            since = now - MaxLookBack;
        var firstDay = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(since, zone).DateTime);
        var lastDay = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        for (var day = firstDay; day <= lastDay; day = day.AddDays(1))
        {
            if (!settings.DaysOrEmpty.Contains(day.DayOfWeek))
                continue;
            foreach (var time in settings.TimesOrEmpty)
            {
                var slot = ToInstant(day.ToDateTime(time), zone);
                if (slot > since && slot <= now)
                    return true;
            }
        }
        return false;
    }

    internal static DateTimeOffset ToInstant(DateTime local, TimeZoneInfo zone)
    {
        if (zone.IsInvalidTime(local))
            local = local.AddHours(1);
        var offset = zone.IsAmbiguousTime(local) ? zone.GetAmbiguousTimeOffsets(local).Max() : zone.GetUtcOffset(local);
        return new DateTimeOffset(local, offset);
    }
}
