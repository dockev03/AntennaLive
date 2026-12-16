using System.Windows;

namespace AntennaLive.App;

public partial class MainWindow
{
    private readonly Func<X32Window> createX32Window;
    private X32Window? x32Window;

    private void X32Click(object sender, RoutedEventArgs e)
    {
        if (x32Window is null)
        {
            x32Window = createX32Window();
            x32Window.Owner = this;
            x32Window.Closed += (_, _) => x32Window = null;
            x32Window.Show();
        }
        else
        {
            if (x32Window.WindowState == WindowState.Minimized)
                x32Window.WindowState = WindowState.Normal;
            x32Window.Activate();
        }
    }
}
