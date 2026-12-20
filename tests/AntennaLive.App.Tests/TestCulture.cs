using System.Globalization;
using System.Runtime.CompilerServices;

namespace AntennaLive.App.Tests;

/// <summary>
/// Les tests lisent les textes français : l'interface a une traduction anglaise (PER-09) et une machine d'intégration en anglais
/// la choisirait d'elle-même. La culture d'interface est donc fixée avant tout test.
/// </summary>
internal static class TestCulture
{
#pragma warning disable CA2255 // Initialiseur de module voulu : il doit passer avant le premier thread de test.
    [ModuleInitializer]
    internal static void UseFrench()
    {
        var french = CultureInfo.GetCultureInfo("fr");
        CultureInfo.DefaultThreadCurrentUICulture = french;
        CultureInfo.CurrentUICulture = french;
    }
#pragma warning restore CA2255
}
