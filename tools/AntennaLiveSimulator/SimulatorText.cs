using System.Resources;

namespace AntennaLive.Tools.FakeStudio;

internal static class SimulatorText
{
    private static readonly ResourceManager Resources =
        new("AntennaLive.Tools.FakeStudio.SimulatorText", typeof(SimulatorText).Assembly);

    public static string Usage => Resources.GetString(nameof(Usage))!;
    public static string Warning => Resources.GetString(nameof(Warning))!;
    public static string Help => Resources.GetString(nameof(Help))!;
    public static string State => Resources.GetString(nameof(State))!;
    public static string On => Resources.GetString(nameof(On))!;
    public static string Off => Resources.GetString(nameof(Off))!;
    public static string Nothing => Resources.GetString(nameof(Nothing))!;
    public static string PausedMark => Resources.GetString(nameof(PausedMark))!;
    public static string SilentMark => Resources.GetString(nameof(SilentMark))!;
    public static string Silence => Resources.GetString(nameof(Silence))!;
    public static string SendRefused => Resources.GetString(nameof(SendRefused))!;
    public static string NoRundown => Resources.GetString(nameof(NoRundown))!;
    public static string RundownLoaded => Resources.GetString(nameof(RundownLoaded))!;
    public static string PlayAccepted => Resources.GetString(nameof(PlayAccepted))!;
    public static string PlayRefused => Resources.GetString(nameof(PlayRefused))!;
    public static string PlayPending => Resources.GetString(nameof(PlayPending))!;
    public static string CatalogSent => Resources.GetString(nameof(CatalogSent))!;
    public static string CatalogRefused => Resources.GetString(nameof(CatalogRefused))!;
    public static string Error => Resources.GetString(nameof(Error))!;
    public static string ScenarioPassed => Resources.GetString(nameof(ScenarioPassed))!;
    public static string ScenarioFailed => Resources.GetString(nameof(ScenarioFailed))!;
}
