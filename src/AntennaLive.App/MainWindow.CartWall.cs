using System.Windows;
using AntennaLive.Audio;

namespace AntennaLive.App;

public partial class MainWindow
{
    private CartWallWindow? cartWall;

    private void CartWallClick(object sender, RoutedEventArgs e) => ShowCartWall();

    internal CartWallWindow ShowCartWall()
    {
        if (cartWall is null)
        {
            var model = new CartWallViewModel(cartWallPages, players, () => output.Mode == OutputMode.XUsb,
                new CartWallPreferences(rundownSettings));
            cartWall = new CartWallWindow(model) { Owner = this };
            layout?.Register(StudioModule.CartWall, cartWall);
            cartWall.Closed += (_, _) => cartWall = null;
            cartWall.Show();
        }
        else
        {
            if (cartWall.WindowState == WindowState.Minimized)
                cartWall.WindowState = WindowState.Normal;
            cartWall.Activate();
        }
        return cartWall;
    }
}
