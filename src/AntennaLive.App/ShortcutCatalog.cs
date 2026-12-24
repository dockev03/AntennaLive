using System.Globalization;
using System.Windows.Input;
using AntennaLive.Core;
using AntennaLive.Data;

namespace AntennaLive.App;

internal enum ShortcutKind
{
    /// <summary>Un appui déclenche une fois ; la répétition automatique du clavier est ignorée.</summary>
    Press,

    /// <summary>Appui long : la touche tenue fait avancer l'appui long de la panique, la relâcher l'annule.</summary>
    Hold
}

internal sealed record ShortcutAction(string Id, string Group, string Label, ShortcutKind Kind = ShortcutKind.Press);

/// <summary>Actions pouvant recevoir un raccourci (PER-07) et leurs touches par défaut. Les identifiants sont stables : ils sont stockés.</summary>
internal static class ShortcutCatalog
{
    public const string RundownStart = "rundown.start";
    public const string RundownStop = "rundown.stop";
    public const string Panic = "panic.hold";
    public const string CartWallStopAll = "cartwall.stopall";
    public const string PortalMarker = "portal.marker";

    public static string CartWallLaneStop(CartLane lane) => $"cartwall.lane.{lane}.stop";

    public static string CartWallButton(int number) => $"cartwall.button.{number.ToString(CultureInfo.InvariantCulture)}";

    public static string CartridgePlay(int number) => $"cartridge.{number.ToString(CultureInfo.InvariantCulture)}.play";

    public static string CartridgeEject(int number) => $"cartridge.{number.ToString(CultureInfo.InvariantCulture)}.eject";

    public static IReadOnlyList<ShortcutAction> All { get; } = Build();

    /// <summary>
    /// Défauts volontairement peu nombreux : Lancer, Stop du conducteur, Stop de la voie, et la panique en appui long.
    /// Les cases et les cartouches n'ont pas de touche tant que l'équipe n'en choisit pas.
    /// </summary>
    public static IReadOnlyDictionary<string, ShortcutChord> Defaults { get; } = new Dictionary<string, ShortcutChord>
    {
        [RundownStart] = new(Key.F5, ModifierKeys.None),
        [RundownStop] = new(Key.F6, ModifierKeys.None),
        [CartWallStopAll] = new(Key.F8, ModifierKeys.None),
        [PortalMarker] = new(Key.F9, ModifierKeys.None),
        [Panic] = new(Key.F12, ModifierKeys.None)
    };

    public static ShortcutAction? Find(string id) => ById.GetValueOrDefault(id);

    private static readonly Lazy<Dictionary<string, ShortcutAction>> LazyById = new(() => All.ToDictionary(a => a.Id));

    private static Dictionary<string, ShortcutAction> ById => LazyById.Value;

    private static List<ShortcutAction> Build()
    {
        var all = new List<ShortcutAction>
        {
            new(RundownStart, ShortcutGroups.Rundown, ShortcutText.RundownStart),
            new(RundownStop, ShortcutGroups.Rundown, ShortcutText.RundownStop),
            new(Panic, ShortcutGroups.Panic, ShortcutText.Panic, ShortcutKind.Hold),
            new(CartWallStopAll, ShortcutGroups.CartWall, ShortcutText.CartWallStopAll),
            new(PortalMarker, ShortcutGroups.Portal, ShortcutText.PortalMarker)
        };
        foreach (var lane in new[] { CartLane.A, CartLane.B, CartLane.C, CartLane.D })
            all.Add(new(CartWallLaneStop(lane), ShortcutGroups.CartWall, string.Format(ShortcutText.CartWallLaneStop, lane)));
        for (int n = 1; n <= CartGridLayout.MaxSize * CartGridLayout.MaxSize; n++)
            all.Add(new(CartWallButton(n), ShortcutGroups.CartWallButtons, string.Format(ShortcutText.CartWallButton, n)));
        for (int n = 1; n <= CartridgeRepository.MaxSlots; n++)
        {
            all.Add(new(CartridgePlay(n), ShortcutGroups.Cartridges, string.Format(ShortcutText.CartridgePlay, n)));
            all.Add(new(CartridgeEject(n), ShortcutGroups.Cartridges, string.Format(ShortcutText.CartridgeEject, n)));
        }
        return all;
    }
}

internal static class ShortcutGroups
{
    public static string Rundown => ShortcutText.GroupRundown;
    public static string Panic => ShortcutText.GroupPanic;
    public static string CartWall => ShortcutText.GroupCartWall;
    public static string CartWallButtons => ShortcutText.GroupCartWallButtons;
    public static string Cartridges => ShortcutText.GroupCartridges;
    public static string Portal => ShortcutText.GroupPortal;
}
