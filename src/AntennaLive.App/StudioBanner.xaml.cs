using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace AntennaLive.App;

/// <summary>
/// Bandeau supérieur commun (UI.md) : ON AIR, horloge, secours en cours et bouton panique à appui long. Son contexte est le
/// <see cref="StudioBannerModel"/> partagé. Le toucher est promu en souris par WPF : un seul jeu de gestionnaires.
/// </summary>
public partial class StudioBanner : UserControl
{
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(50) };

    public StudioBanner()
    {
        InitializeComponent();
        timer.Tick += (_, _) => Tick();
        Loaded += (_, _) => timer.Start();
        Unloaded += (_, _) =>
        {
            timer.Stop();
            Model?.Hold.Release();
        };
    }

    private StudioBannerModel? Model => DataContext as StudioBannerModel;

    private void Tick()
    {
        if (Model is not { } model)
            return;
        model.Clock.Refresh();
        PanicProgressBar.Value = model.Hold.Progress;
        if (model.Hold.Poll())
            _ = TriggerAsync(model);
    }

    private static async Task TriggerAsync(StudioBannerModel model)
    {
        try { await model.Panic.TriggerAsync(); }
        catch (Exception) { /* PanicService journalise chaque étape ; rien ne doit remonter jusqu'à l'interface. */ }
    }

    private void PanicDown(object sender, MouseButtonEventArgs e)
    {
        PanicSurface.Focus();
        PanicSurface.CaptureMouse();
        Model?.Hold.Press();
        e.Handled = true;
    }

    private void PanicUp(object sender, MouseButtonEventArgs e)
    {
        PanicSurface.ReleaseMouseCapture();
        Model?.Hold.Release();
        PanicProgressBar.Value = 0;
        e.Handled = true;
    }

    private void PanicLost(object sender, MouseEventArgs e)
    {
        Model?.Hold.Release();
        PanicProgressBar.Value = 0;
    }

    private void PanicKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Space)
            return;
        Model?.Hold.Press();
        e.Handled = true;
    }

    private void PanicKeyUp(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Space)
            return;
        Model?.Hold.Release();
        PanicProgressBar.Value = 0;
        e.Handled = true;
    }

    private void StopBackupClick(object sender, RoutedEventArgs e) => Model?.Panic.StopBackup();
}
