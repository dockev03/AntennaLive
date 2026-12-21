using System.IO;
using AntennaLive.Core;
using AntennaLive.Data;
using AntennaLive.Integrations.AzuraCast;

namespace AntennaLive.App;

/// <summary>État d'un titre AzuraCast vu depuis le poste (AZC-03).</summary>
internal enum AzuraCastTrackState { Linked, Found, Missing, Removed, Invalid }

/// <summary>Règles de la synchronisation de la médiathèque AzuraCast (ADR-39), sans réseau ni base.</summary>
internal static class AzuraCastLibraryRules
{
    /// <summary>Écart de durée au-delà duquel les cues d'AzuraCast ne sont pas appliqués : ce n'est pas le même montage.</summary>
    internal static readonly TimeSpan LengthTolerance = TimeSpan.FromSeconds(1);

    private static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".wav", ".mp3", ".flac", ".aac", ".m4a", ".ogg"
    };

    /// <summary>Extension audio lue par AntennaLive.</summary>
    public static bool IsAudio(string path) => Extensions.Contains(Path.GetExtension(path));

    /// <summary>
    /// Chemin local d'un fichier AzuraCast sous le dossier choisi, en gardant ses sous-dossiers. Null si le chemin sortirait
    /// du dossier (« .. », lecteur, racine), contient un caractère interdit ou n'a pas une extension audio lue par AntennaLive.
    /// </summary>
    public static string? LocalPath(string folder, string remotePath)
    {
        if (folder.Length == 0 || remotePath.Length == 0)
            return null;
        var parts = remotePath.Split(['/', '\\']);
        var invalid = Path.GetInvalidFileNameChars();
        foreach (string part in parts)
        {
            if (part.Length == 0 || part is "." or ".." || part.IndexOfAny(invalid) >= 0 || part.EndsWith('.') ||
                part.EndsWith(' '))
                return null;
        }
        if (!Extensions.Contains(Path.GetExtension(parts[^1])))
            return null;
        try
        {
            string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
            string full = Path.GetFullPath(Path.Combine([root, .. parts]));
            return full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ? full : null;
        }
        catch (Exception error) when (error is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    public static AzuraCastCues Cues(AzuraCastMediaRow row) => new(Time(row.CueInTicks), Time(row.CueOutTicks),
        Time(row.FadeOutTicks), Time(row.CrossStartNextTicks));

    public static AzuraCastMediaRow ToRow(AzuraCastMediaItem item, string station) => new(0, station, item.UniqueId,
        item.RemoteId, item.Path, item.Title, item.Artist, item.Album, item.Genre, item.Length?.Ticks, item.Cues.CueIn?.Ticks,
        item.Cues.CueOut?.Ticks, item.Cues.FadeOutFromEnd?.Ticks, item.Cues.CrossStartNext?.Ticks);

    /// <summary>
    /// Marqueurs après import des cues d'AzuraCast : seuls les marqueurs vides sont remplis, la saisie locale l'emporte
    /// (réponse de l'utilisateur). <c>cue_in</c> donne le cue in, <c>cue_out</c> le cue out, <c>cross_start_next</c>
    /// l'enchaînement et <c>fade_out</c>, compté depuis la fin (le cue out s'il existe), le début du fondu. Chaque point est
    /// ajouté seulement si l'ensemble reste valide. Rien n'est appliqué si la durée d'AzuraCast diffère de plus de
    /// <see cref="LengthTolerance"/> de celle du fichier local.
    /// </summary>
    public static PlaybackMarkers MergeCues(PlaybackMarkers local, AzuraCastCues remote, TimeSpan duration, TimeSpan? remoteLength)
    {
        if (remoteLength is { } length && (length - duration).Duration() > LengthTolerance)
            return local;
        var merged = local;
        if (merged.CueIn is null && remote.CueIn is { } cueIn && cueIn > TimeSpan.Zero)
            merged = Keep(merged, merged with { CueIn = Clamp(cueIn, duration) }, duration);
        if (merged.CueOut is null && remote.CueOut is { } cueOut && cueOut > TimeSpan.Zero && cueOut < duration)
            merged = Keep(merged, merged with { CueOut = cueOut }, duration);
        if (merged.Segue is null && remote.CrossStartNext is { } segue && segue > TimeSpan.Zero)
            merged = Keep(merged, merged with { Segue = segue }, duration);
        if (merged.FadeOut is null && remote.FadeOutFromEnd is { } fromEnd && fromEnd > TimeSpan.Zero)
            merged = Keep(merged, merged with { FadeOut = (merged.CueOut ?? duration) - fromEnd }, duration);
        return merged;
    }

    private static PlaybackMarkers Keep(PlaybackMarkers before, PlaybackMarkers after, TimeSpan duration) =>
        after.Fits(duration) ? after : before;

    private static TimeSpan Clamp(TimeSpan value, TimeSpan duration) => value < duration ? value : duration;

    private static TimeSpan? Time(long? ticks) => ticks is long value ? TimeSpan.FromTicks(value) : null;
}
