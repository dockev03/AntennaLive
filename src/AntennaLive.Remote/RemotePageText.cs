using System.Collections;
using System.Globalization;
using System.Resources;

namespace AntennaLive.Remote;

/// <summary>Textes de la page web (PER-09), envoyés à la tablette dans la langue du studio.</summary>
public static class RemotePageText
{
    private static readonly ResourceManager Resources = new("AntennaLive.Remote.RemotePageText", typeof(RemotePageText).Assembly);

    public static IReadOnlyDictionary<string, string> All(CultureInfo culture) =>
        Resources.GetResourceSet(CultureInfo.InvariantCulture, true, true)!.Cast<DictionaryEntry>()
            .ToDictionary(e => (string)e.Key, e => Resources.GetString((string)e.Key, culture)!);
}
