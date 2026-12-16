using System.Globalization;

namespace AntennaLive.X32Simulator;

/// <summary>Commandes saisies au clavier. Une saisie invalide renvoie l'aide, sans exception.</summary>
public static class SimulatorCommands
{
    /// <summary>Texte à afficher, ou null pour quitter.</summary>
    public static string? Execute(X32SimulatorServer server, string line)
    {
        string[] words = line.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        switch (words)
        {
            case ["fader", var number, var text] when Channel(number) is { } channel &&
                float.TryParse(text.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out float level) &&
                level is >= 0 and <= 1:
                server.SetFader(channel, level);
                return Describe(server, channel);
            case ["on", var number, "0" or "1"] when Channel(number) is { } channel:
                server.SetOn(channel, words[2] == "1");
                return Describe(server, channel);
            case ["lier", var number, "0" or "1"] when Channel(number) is { } channel:
                server.SetLinked(channel, words[2] == "1");
                int odd = (channel - 1) / 2 * 2 + 1;
                return string.Format(words[2] == "1" ? SimulatorText.Linked : SimulatorText.Unlinked, odd, odd + 1);
            case ["panne"]:
                server.Online = false;
                return SimulatorText.Outage;
            case ["reprise"]:
                server.Online = true;
                return SimulatorText.Restored;
            case ["etat" or "état"]:
                return string.Join(Environment.NewLine,
                    Enumerable.Range(1, X32SimulatorServer.ChannelCount)
                        .Where(channel => server.Fader(channel) > 0 || server.IsOn(channel))
                        .Select(channel => Describe(server, channel))
                        .Prepend(string.Format(SimulatorText.State,
                            server.Online ? SimulatorText.Online : SimulatorText.Offline, server.SubscriberCount)));
            case ["quitter"]:
                return null;
            default:
                return SimulatorText.Help;
        }
    }

    private static int? Channel(string text) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int channel) &&
        channel is >= 1 and <= X32SimulatorServer.ChannelCount ? channel : null;

    private static string Describe(X32SimulatorServer server, int channel) =>
        string.Format(SimulatorText.Channel, channel, server.Fader(channel), server.IsOn(channel) ? "ON" : "OFF");
}
