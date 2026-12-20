using AntennaLive.Core;
using System.Windows;

namespace AntennaLive.App;

public partial class X32Window : Window
{
    private readonly X32ViewModel model;
    private readonly CancellationTokenSource lifetime = new();

    public X32Window(X32ViewModel model)
    {
        InitializeComponent();
        DataContext = this.model = model;
        Loaded += async (_, _) => await RunAsync(Editors, model.LoadAsync);
        Closed += (_, _) =>
        {
            lifetime.Cancel();
            model.Close();
        };
    }

    private async void SaveConnectionClick(object sender, RoutedEventArgs e)
    {
        if (AccessService.Require(this, Permission.ChangeConfiguration))
            await RunAsync(ConnectionEditor, model.SaveConnectionAsync);
    }

    private async void SaveChannelsClick(object sender, RoutedEventArgs e)
    {
        if (AccessService.Require(this, Permission.ChangeConfiguration))
            await RunAsync(ChannelsEditor, model.SaveChannelsAsync);
    }

    private async Task RunAsync(UIElement editor, Func<CancellationToken, Task> action)
    {
        editor.IsEnabled = false;
        try
        {
            await action(lifetime.Token);
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        finally
        {
            editor.IsEnabled = true;
        }
    }
}
