using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using AntennaLive.Core;
using AntennaLive.Data;

namespace AntennaLive.App;

internal sealed record RundownFileRow(
    [property: JsonRequired] Guid Id,
    [property: JsonRequired] RundownItemKind Kind,
    [property: JsonRequired] string Title,
    string? Artist,
    [property: JsonRequired] TimeSpan Duration,
    [property: JsonRequired] RundownTransition Transition,
    FixedTime? Fixed,
    string? MediaPath,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] RundownPriority Priority = RundownPriority.Normal)
{
    internal RundownItem ToItem(long? mediaId) =>
        new(Id, Kind, mediaId, Title, Artist, Duration, Transition, null, Fixed, MediaPath, Priority);
}

internal sealed record RundownFile(int Version, string Name, DateOnly? AirDate, IReadOnlyList<RundownFileRow> Rows,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? TargetEndAt = null)
{
    internal const int CurrentVersion = 1;
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    internal static async Task<RundownFile> ReadAsync(string path, CancellationToken token)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, useAsync: true);
        var file = await JsonSerializer.DeserializeAsync<RundownFile>(stream, Options, token);
        if (file is not { Version: CurrentVersion, Rows: not null } || string.IsNullOrWhiteSpace(file.Name) ||
            file.Name.Trim().Length > RundownRepository.MaxNameLength)
            throw new InvalidDataException();

        var ids = new HashSet<Guid>();
        TimeSpan total = TimeSpan.Zero;
        foreach (var row in file.Rows)
        {
            token.ThrowIfCancellationRequested();
            if (row is null || row.Id == Guid.Empty || !ids.Add(row.Id) || !Enum.IsDefined(row.Kind) ||
                !Enum.IsDefined(row.Priority) || !Enum.IsDefined(row.Transition) || row.Title is null || row.Duration < TimeSpan.Zero ||
                row.Duration > TimeSpan.MaxValue - total ||
                (row.Kind != RundownItemKind.Track && (row.MediaPath is not null || row.Fixed is not null ||
                    row.Title.Length > RundownRepository.MaxTextLength)) ||
                (row.Fixed is { } time && (!Enum.IsDefined(time.Mode) || time.Time.Ticks % TimeSpan.TicksPerSecond != 0)) ||
                (row.MediaPath is { } reference && (!Path.IsPathFullyQualified(reference) || reference.Contains('\0'))))
                throw new InvalidDataException();
            total += row.Duration;
        }
        return file;
    }

    internal async Task WriteAsync(string path, CancellationToken token)
    {
        string temporary = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, Path.GetRandomFileName());
        var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, useAsync: true);
        try
        {
            await using (stream)
                await JsonSerializer.SerializeAsync(stream, this, Options, token);
            token.ThrowIfCancellationRequested();
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}
