using System.Windows;
using AntennaLive.Core;
using Serilog;

namespace AntennaLive.App;

public partial class MainWindow
{
    private ShortcutPreferences shortcutPreferences = null!;
    private ShortcutService shortcuts = null!;
    private ShortcutsWindow? shortcutsWindow;
    private bool shortcutsLoadFailed;

    /// <summary>Raccourcis clavier (PER-07, CW-08) : les touches commandent les mêmes actions que les boutons.</summary>
    private void InitializeShortcuts()
    {
        shortcutPreferences = new ShortcutPreferences(rundownSettings);
        shortcuts = new ShortcutService(shortcutPreferences.Map, bannerModel.Hold);
        shortcuts.Attach(this);

        shortcuts.Register(ShortcutCatalog.RundownStart, StartRundown);
        shortcuts.Register(ShortcutCatalog.RundownStop, () =>
        {
            int index = rundownSource is { } source ? (int)source.Deck : SourcePicker.SelectedIndex;
            if (index >= 0)
                StopSource(index);
        });
        shortcuts.Register(ShortcutCatalog.CartWallStopAll, () => cartWallModel?.Stop());
        shortcuts.Register(ShortcutCatalog.PortalMarker, bannerModel.Notices.Mark);
        foreach (var lane in CartLanes.All)
            shortcuts.Register(ShortcutCatalog.CartWallLaneStop(lane), () => cartWallModel?.StopLane(lane));
        for (int number = 1; number <= CartGridLayout.MaxSize * CartGridLayout.MaxSize; number++)
        {
            int cell = number;
            shortcuts.Register(ShortcutCatalog.CartWallButton(cell), () => PressCartWallCell(cell));
        }
        for (int number = 1; number <= AntennaLive.Data.CartridgeRepository.MaxSlots; number++)
        {
            int slot = number;
            shortcuts.Register(ShortcutCatalog.CartridgePlay(slot), () =>
            {
                if (cartridgeModel is { } model && model.Slots.FirstOrDefault(s => s.Number == slot) is { } found)
                    model.PlayPause(found);
            });
            shortcuts.Register(ShortcutCatalog.CartridgeEject(slot), () =>
            {
                if (cartridgeModel is { } model && model.Slots.FirstOrDefault(s => s.Number == slot) is { } found)
                    _ = model.EjectAsync(found);
            });
        }
    }

    private void PressCartWallCell(int number)
    {
        if (cartWallModel is not { } model || model.Buttons.FirstOrDefault(b => b.Number == number) is not { } button)
            return;
        _ = PressSafelyAsync(model, button);
    }

    private static async Task PressSafelyAsync(CartWallViewModel model, CartButtonViewModel button)
    {
        try { await model.PressAsync(button); }
        catch (Exception exception) { Log.Warning(exception, "Raccourci de la case {Number} : échec", button.Number); }
    }

    private async Task LoadShortcutsAsync(CancellationToken token)
        => shortcutsLoadFailed = !await shortcutPreferences.LoadAsync(token);

    private void ShortcutsClick(object sender, RoutedEventArgs e)
    {
        if (!AccessService.Require(settingsWindow, Permission.ChangeConfiguration))
            return;
        if (shortcutsWindow is not null)
        {
            shortcutsWindow.Activate();
            return;
        }
        shortcutsWindow = new ShortcutsWindow(shortcutPreferences, shortcutsLoadFailed) { Owner = this };
        shortcutsWindow.Closed += (_, _) => shortcutsWindow = null;
        shortcutsWindow.Show();
    }
}
