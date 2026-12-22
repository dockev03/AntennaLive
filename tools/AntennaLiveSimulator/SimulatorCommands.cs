using System.Globalization;

namespace AntennaLive.Tools.FakeStudio;

/// <summary>Commandes saisies au clavier. Une saisie invalide renvoie l'aide, sans exception.</summary>
public static class SimulatorCommands
{
    private const int MaxSeconds = 24 * 60 * 60;

    /// <summary>Texte à afficher, ou null pour quitter.</summary>
    public static async Task<string?> ExecuteAsync(SimulatorSession session, string line, CancellationToken cancellationToken)
    {
        var broadcast = session.Broadcast;
        string[] words = line.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        switch (words)
        {
            case ["direct", "on" or "off"]:
                broadcast.Live = words[1] == "on";
                break;
            case ["micro", "on" or "off"]:
                broadcast.MicrophoneOpen = words[1] == "on";
                break;
            case ["suivant"]:
                broadcast.Next();
                break;
            case ["pause"]:
                broadcast.Pause();
                break;
            case ["reprise"]:
                broadcast.Resume();
                break;
            case ["avance", var text] when int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture,
                out int offset) && offset is >= -MaxSeconds and <= MaxSeconds:
                broadcast.Seek(TimeSpan.FromSeconds(offset));
                break;
            case ["arret" or "arrêt"]:
                broadcast.Stop();
                break;
            case ["silence", var text] when int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture,
                out int seconds) && seconds is > 0 and <= MaxSeconds:
                session.Silence(TimeSpan.FromSeconds(seconds));
                return string.Format(SimulatorText.Silence, seconds);
            case ["conducteur"]:
                await session.LoadRundownAsync(cancellationToken).ConfigureAwait(false);
                return "";
            case ["catalogue"]:
                await session.PublishCatalogAsync(cancellationToken).ConfigureAwait(false);
                return "";
            case ["etat" or "état"]:
                return Describe(session);
            case ["quitter"]:
                return null;
            default:
                return SimulatorText.Help;
        }
        session.Changed();
        return Describe(session);
    }

    private static string Describe(SimulatorSession session)
    {
        var broadcast = session.Broadcast;
        return string.Format(SimulatorText.State,
            broadcast.Live ? SimulatorText.On : SimulatorText.Off,
            broadcast.MicrophoneOpen ? SimulatorText.On : SimulatorText.Off,
            broadcast.Current?.Title ?? SimulatorText.Nothing,
            (int)broadcast.Position.TotalSeconds,
            broadcast.Paused ? SimulatorText.PausedMark : "",
            session.Silent ? SimulatorText.SilentMark : "");
    }
}
