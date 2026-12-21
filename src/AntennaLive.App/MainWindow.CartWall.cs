using System.Windows;
using AntennaLive.Audio;

namespace AntennaLive.App;

public partial class MainWindow
{
    private CartWallWindow? cartWall;
    /// <summary>Moteur du cart wall, gardé quand la fenêtre se ferme : la télécommande s'en sert aussi (ANI-10).</summary>
    private CartWallViewModel? cartWallCore;

    private CartWallViewModel EnsureCartWall() => cartWallCore ??= new CartWallViewModel(cartWallPages, players,
        () => output.Mode != OutputMode.Offline, new CartWallPreferences(rundownSettings), () => output.Mode == OutputMode.Mix, time);

    private void CartWallClick(object sender, RoutedEventArgs e) => ShowCartWall();

    internal CartWallWindow ShowCartWall()
    {
        if (cartWall is null)
        {
            var model = EnsureCartWall();
            cartWallModel = model;
            cartWall = new CartWallWindow(model, bannerModel, keepModel: true) { Owner = this };
            shortcuts.Attach(cartWall);
            layout?.Register(StudioModule.CartWall, cartWall);
            cartWall.Closed += (_, _) =>
            {
                cartWall = null;
                cartWallModel = null;
            };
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
