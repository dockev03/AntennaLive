using System.Windows;
using AntennaLive.Audio;

namespace AntennaLive.App;

public partial class MainWindow
{
    private CartridgeWindow? cartridgeWindow;

    private void CartridgeClick(object sender, RoutedEventArgs e) => ShowCartridges();

    private CartridgeWindow ShowCartridges()
    {
        if (cartridgeWindow is null)
        {
            var model = new CartridgeViewModel(cartridgeSlots, players, () => output.Mode == OutputMode.XUsb,
                new CartridgePreferences(rundownSettings), faderStart.Describe);
            cartridgeWindow = new CartridgeWindow(model, createCartridgePicker, micOnAir) { Owner = this };
            cartridgeWindow.Closed += (_, _) => cartridgeWindow = null;
            cartridgeWindow.Show();
        }
        else
        {
            if (cartridgeWindow.WindowState == WindowState.Minimized)
                cartridgeWindow.WindowState = WindowState.Normal;
            cartridgeWindow.Activate();
        }
        return cartridgeWindow;
    }
}
