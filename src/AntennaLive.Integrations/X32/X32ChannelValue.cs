using System.Globalization;

namespace AntennaLive.Integrations.X32;

public enum X32Parameter
{
    /// <summary>Position du fader, de 0 à 1.</summary>
    Fader,
    /// <summary>Touche ON de la tranche, 0 ou 1.</summary>
    On,
    /// <summary>Liaison stéréo avec la tranche suivante, 0 ou 1. La tranche indiquée est l'impaire de la paire.</summary>
    Link
}

/// <summary>Valeur d'une tranche (1 à 32) annoncée par la console, en réponse à une demande ou après un geste.</summary>
public readonly record struct X32ChannelValue(X32Parameter Parameter, int Channel, float Level)
{
    public const int ChannelCount = 32;

    /// <summary>Tous les réglages suivis : faders, touches ON et liaisons des 32 tranches.</summary>
    internal static IReadOnlyList<(X32Parameter Parameter, int Channel)> All { get; } =
        [.. Enumerable.Range(1, ChannelCount).Select(channel => (X32Parameter.Fader, channel)),
            .. Enumerable.Range(1, ChannelCount).Select(channel => (X32Parameter.On, channel)),
            .. Enumerable.Range(0, ChannelCount / 2).Select(pair => (X32Parameter.Link, 2 * pair + 1))];

    public static string Address(X32Parameter parameter, int channel) => parameter switch
    {
        X32Parameter.Fader => string.Create(CultureInfo.InvariantCulture, $"/ch/{channel:00}/mix/fader"),
        X32Parameter.On => string.Create(CultureInfo.InvariantCulture, $"/ch/{channel:00}/mix/on"),
        _ => string.Create(CultureInfo.InvariantCulture, $"/config/chlink/{channel}-{channel + 1}")
    };

    /// <summary>Reconnaît l'adresse seule, sans lire les arguments.</summary>
    public static bool TryParseAddress(string address, out X32Parameter parameter, out int channel)
    {
        (parameter, channel) = (default, 0);
        switch (address.Split('/'))
        {
            case ["", "ch", { Length: 2 } number, "mix", "fader" or "on"]:
                parameter = address.EndsWith("/fader", StringComparison.Ordinal) ? X32Parameter.Fader : X32Parameter.On;
                return TryParseChannel(number, out channel);
            case ["", "config", "chlink", var pair]:
                parameter = X32Parameter.Link;
                return TryParseChannel(pair.Split('-')[0], out channel) && address == Address(parameter, channel) && channel % 2 == 1;
            default:
                return false;
        }
    }

    /// <summary>Faux pour toute autre adresse, une valeur absente, d'un autre type ou hors limites.</summary>
    internal static bool TryRead(OscMessage message, out X32ChannelValue value)
    {
        value = default;
        if (!TryParseAddress(message.Address, out var parameter, out int channel))
            return false;
        float? level = message.Arguments switch
        {
            [float position] when parameter == X32Parameter.Fader && position is >= 0 and <= 1 => position,
            [int flag] when parameter != X32Parameter.Fader && flag is 0 or 1 => flag,
            _ => null
        };
        if (level is not { } accepted)
            return false;
        value = new X32ChannelValue(parameter, channel, accepted);
        return true;
    }

    private static bool TryParseChannel(string text, out int channel) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out channel) && channel is >= 1 and <= ChannelCount;
}
