using System.Windows;
using System.Windows.Threading;
using AntennaLive.Audio;

namespace AntennaLive.App;

public partial class MainWindow
{
    private CartridgeWindow? cartridgeWindow;
    private CartridgeViewModel? cartridgeModel;
    private Task? cartridgeStart;
    private readonly DispatcherTimer cartridgeTimer = new() { Interval = TimeSpan.FromSeconds(1.0 / 30) };

    private void CartridgeClick(object sender, RoutedEventArgs e) => ShowCartridges();

    /// <summary>
    /// Le cartoucheur vit avec l'application, pas avec sa fenêtre : ses cartouches sont chargées dès que la sortie audio
    /// est active et rembobinées en fin de fichier, fenêtre ouverte ou non. Le fader start les trouve donc prêtes.
    /// </summary>
    private CartridgeViewModel EnsureCartridges()
    {
        if (cartridgeModel is null)
        {
            var model = cartridgeModel = new CartridgeViewModel(cartridgeSlots, players, () => output.Mode != OutputMode.Offline,
                new CartridgePreferences(rundownSettings), faderStart.Describe, () => output.Mode == OutputMode.Mix, time);
            cartridgeTimer.Tick += (_, _) => model.Refresh();
            cartridgeStart = StartCartridgesAsync(model);
        }
        return cartridgeModel;
    }

    private async Task StartCartridgesAsync(CartridgeViewModel model)
    {
        await model.LoadAsync();
        cartridgeTimer.Start();
    }

    internal Task EnsureCartridgesStarted()
    {
        EnsureCartridges();
        return cartridgeStart!;
    }

    internal CartridgeWindow ShowCartridges()
    {
        var model = EnsureCartridges();
        if (cartridgeWindow is null)
        {
            cartridgeWindow = new CartridgeWindow(model, createCartridgePicker, bannerModel, explorerDrop) { Owner = this };
            shortcuts.Attach(cartridgeWindow);
            cartridgeWindow.ExplorerImported += () => library?.RefreshCatalog();
            layout?.Register(StudioModule.Cartridges, cartridgeWindow);
            cartridgeWindow.Closed += (_, _) => cartridgeWindow = null;
        }
        if (!cartridgeWindow.IsVisible)
            cartridgeWindow.Show();
        if (cartridgeWindow.WindowState == WindowState.Minimized)
            cartridgeWindow.WindowState = WindowState.Normal;
        cartridgeWindow.Activate();
        return cartridgeWindow;
    }
}
