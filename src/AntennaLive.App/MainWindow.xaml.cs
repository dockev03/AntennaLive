using System.Resources;
using System.Windows;

namespace AntennaLive.App;

public partial class MainWindow : Window
{
    public MainWindow() => InitializeComponent();
}

public static class Strings
{
    private static readonly ResourceManager Resources = new("AntennaLive.App.Strings", typeof(Strings).Assembly);
    public static string Title => Resources.GetString(nameof(Title))!;
    public static string Status => Resources.GetString(nameof(Status))!;
    public static string StartError => Resources.GetString(nameof(StartError))!;
}
