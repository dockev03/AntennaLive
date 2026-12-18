using System.Globalization;

namespace AntennaLive.Tools.AzuraCast;

/// <summary>Commandes saisies au clavier. Une saisie invalide renvoie l'aide, sans exception.</summary>
public static class SimulatorCommands
{
    /// <summary>Texte à afficher, ou null pour quitter.</summary>
    public static string? Execute(SimulatedStation station, string line, DateTimeOffset now)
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
            case ["panne", var kind] when Failure(kind) is { } failure:
                station.Failure = failure;
                return string.Format(SimulatorText.Outage, kind);
            case ["reprise"]:
                station.Failure = SimulatedFailure.None;
                return SimulatorText.Restored;
            case ["etat" or "état"]:
                return Describe(station);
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

    private static string Describe(SimulatedStation station) =>
        string.Format(CultureInfo.CurrentCulture, SimulatorText.State, station.CurrentTitle, station.Listeners,
            station.IsLive ? SimulatorText.Live : SimulatorText.H24, station.Failure, station.Requests);
}
