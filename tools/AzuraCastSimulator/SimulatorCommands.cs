using System.Globalization;

namespace AntennaLive.Tools.AzuraCast;

/// <summary>Commandes saisies au clavier. Une saisie invalide renvoie l'aide, sans exception.</summary>
public static class SimulatorCommands
{
    /// <summary>Texte à afficher, ou null pour quitter.</summary>
    public static string? Execute(SimulatedStation station, string line, DateTimeOffset now, TimeZoneInfo? zone = null)
    {
        string[] words = line.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        switch (words)
        {
            case ["suivant"]:
                station.NextSong(now);
                return Describe(station);
            case ["auditeurs", var text] when int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int count):
                station.Listeners = count;
                return Describe(station);
            case ["direct", "0" or "1"]:
                station.SetLive(words[1] == "1", now);
                return Describe(station);
            case ["grille", "aucune" or "aucun"]:
                station.SetLiveSlot(null, now, zone ?? TimeZoneInfo.Local);
                station.FullSchedule = false;
                return DescribeSlot(station, zone);
            case ["grille", var text] when TimeOnly.TryParseExact(text, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None,
                out var end):
                station.SetLiveSlot(end, now, zone ?? TimeZoneInfo.Local);
                return DescribeSlot(station, zone);
            case ["grille", "journée" or "journee"]:
                station.FullSchedule = true;
                return SimulatorText.FullSchedule;
            case ["historique"]:
                return station.History.Count == 0 ? SimulatorText.NoHistory : string.Join(Environment.NewLine,
                    station.History.Select(row => TimeZoneInfo.ConvertTime(row.At, zone ?? TimeZoneInfo.Local)
                        .ToString("HH:mm:ss", CultureInfo.InvariantCulture) + " " + row.Text));
            case ["panne", "historique"]:
                station.HistoryFailure = true;
                return string.Format(SimulatorText.Outage, words[1]);
            case ["métadonnées" or "metadonnees"]:
                return station.LastMetadata is { } received
                    ? string.Format(SimulatorText.Metadata, received.Via, received.Text)
                    : SimulatorText.NoMetadata;
            case ["panne", "métadonnées" or "metadonnees"]:
                station.MetadataFailure = true;
                return string.Format(SimulatorText.Outage, words[1]);
            case ["panne", var kind] when Failure(kind) is { } failure:
                station.Failure = failure;
                return string.Format(SimulatorText.Outage, kind);
            case ["médias" or "medias", var text] when int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int count):
                station.SetMedia(count);
                return string.Format(CultureInfo.CurrentCulture, SimulatorText.Media, station.MediaCount);
            case ["médias" or "medias", "retirer", var text] when int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int count):
                station.RemoveMedia(count);
                return string.Format(CultureInfo.CurrentCulture, SimulatorText.Media, station.MediaCount);
            case ["panne", "médias" or "medias"]:
                station.MediaFailure = true;
                return string.Format(SimulatorText.Outage, words[1]);
            case ["panne", "envoi"]:
                station.UploadFailure = true;
                return string.Format(SimulatorText.Outage, words[1]);
            case ["stockage", "plein"]:
                station.StorageFull = true;
                return string.Format(SimulatorText.Outage, line);
            case ["fichier", "illisible"]:
                station.UnreadableUpload = true;
                return string.Format(SimulatorText.Outage, line);
            case ["reprise"]:
                station.Failure = SimulatedFailure.None;
                station.MediaFailure = false;
                station.MetadataFailure = false;
                station.HistoryFailure = false;
                station.UploadFailure = false;
                station.StorageFull = false;
                station.UnreadableUpload = false;
                return SimulatorText.Restored;
            case ["etat" or "état"]:
                return Describe(station);
            case ["flux"]:
                return DescribeStream(station.Stream);
            case ["flux", "coupe" or "coupé" or "couper"]:
                station.Stream.Cut();
                return SimulatorText.StreamCut;
            case ["flux", "ok" or "reprise"]:
                station.Stream.Restore();
                return DescribeStream(station.Stream);
            case ["flux", "retard", var text] when int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int seconds) &&
                seconds <= 120:
                station.Stream.SetDelay(TimeSpan.FromSeconds(seconds));
                return DescribeStream(station.Stream);
            case ["quitter"]:
                return null;
            default:
                return SimulatorText.Help;
        }
    }

    private static SimulatedFailure? Failure(string kind) => kind switch
    {
        "delai" or "délai" => SimulatedFailure.Timeout,
        "401" => SimulatedFailure.Unauthorized,
        "500" => SimulatedFailure.ServerError,
        "json" => SimulatedFailure.InvalidJson,
        "404" => SimulatedFailure.NotFound,
        _ => null
    };

    private static string DescribeSlot(SimulatedStation station, TimeZoneInfo? zone) =>
        station.LiveSlot is { } slot
            ? string.Format(SimulatorText.Slot, TimeZoneInfo.ConvertTime(slot.Start, zone ?? TimeZoneInfo.Local).ToString("HH:mm", CultureInfo.InvariantCulture),
                TimeZoneInfo.ConvertTime(slot.End, zone ?? TimeZoneInfo.Local).ToString("HH:mm", CultureInfo.InvariantCulture))
            : SimulatorText.NoSlot;

    private static string DescribeStream(SimulatedStream stream) =>
        !stream.IsAvailable ? SimulatorText.StreamMissing
            : string.Format(CultureInfo.CurrentCulture, SimulatorText.StreamState, stream.IsCut ? SimulatorText.StreamOff : SimulatorText.StreamOn,
                stream.Listeners, (int)stream.Delay.TotalSeconds);

    private static string Describe(SimulatedStation station) =>
        string.Format(CultureInfo.CurrentCulture, SimulatorText.State, station.CurrentTitle, station.Listeners,
            station.IsLive ? SimulatorText.Live : SimulatorText.H24, station.Failure, station.Requests);
}
