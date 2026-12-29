using System.Windows;
using System.Windows.Media;
using AntennaLive.Library;

namespace AntennaLive.App;

public partial class CartridgeWindow : Window
{
    private readonly CartridgeViewModel model;
    private readonly Func<CartridgePickerViewModel> createPicker;
    private readonly Action? openReplay;

    private readonly ExplorerMediaDrop? explorerDrop;
    internal event Action? ExplorerImported;

    public CartridgeWindow(CartridgeViewModel model, Func<CartridgePickerViewModel> createPicker, StudioBannerModel? banner = null,
        ExplorerMediaDrop? explorerDrop = null, RegieColumnModel? regie = null, RecorderViewModel? recorder = null,
        AirBufferViewModel? airBuffer = null, Action? openReplay = null)
    {
        InitializeComponent();
        this.explorerDrop = explorerDrop;
        DataContext = this.model = model;
        if (banner is null)
            Banner.Visibility = Visibility.Collapsed;
        else
            Banner.DataContext = banner;
        if (regie is null)
            Regie.Visibility = Visibility.Collapsed;
        else
            Regie.DataContext = regie;
        AzuraFooter.DataContext = banner?.AzuraCastPanel; // Sans bandeau, pas de pied AzuraCast non plus.
        H24Footer.DataContext = banner?.H24ReturnPanel;
        if (recorder is null)
            RecorderBar.Visibility = RecorderSettings.Visibility = Visibility.Collapsed;
        else
            RecorderBar.DataContext = RecorderSettings.DataContext = recorder;
        if (airBuffer is null)
            AirBufferBar.Visibility = AirBufferSettings.Visibility = Visibility.Collapsed;
        else
            AirBufferBar.DataContext = AirBufferSettings.DataContext = airBuffer;
        this.openReplay = openReplay;
        if (openReplay is null)
            ReplayButton.Visibility = Visibility.Collapsed;
        this.createPicker = createPicker;
        // Chargement, rafraîchissement et fermeture du modèle appartiennent à la fenêtre principale (PER-01) :
        // fermer cette fenêtre la masque, les cartouches restent chargées pour le fader start.
    }

    private H24ScheduleWindow? scheduleWindow;

    // Grille H24 (AZC-11) : une seule fenêtre, en lecture seule.
    private void ScheduleClick(object sender, RoutedEventArgs e)
    {
        if (AzuraFooter.DataContext is not AzuraCastPanel panel)
            return;
        if (scheduleWindow is not null)
        {
            scheduleWindow.Activate();
            return;
        }
        scheduleWindow = new H24ScheduleWindow(panel) { Owner = this };
        scheduleWindow.Closed += (_, _) => scheduleWindow = null;
        scheduleWindow.Show();
    }

    /// <summary>Dépôt tactile d'un titre de la médiathèque : vrai si le point écran tombe dans cette fenêtre.</summary>
    internal bool TryDropTouch(MediaRow track, Point screen)
    {
        if (!IsVisible || WindowState == WindowState.Minimized)
            return false;
        var point = PointFromScreen(screen);
        if (!new Rect(RenderSize).Contains(point))
            return false;
        for (var element = InputHitTest(point) as DependencyObject; element is not null;
             element = element is Visual or System.Windows.Media.Media3D.Visual3D
                 ? VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element))
        {
            if (element is FrameworkElement { DataContext: CartridgeSlotViewModel slot })
            {
                _ = model.DropAsync(slot, track.Track.Id);
                return true;
            }
        }
        return true; // Sur la fenêtre mais pas sur une cartouche : le dépôt est absorbé.
    }

    private async void RecordClick(object sender, RoutedEventArgs e)
    {
        if (RecorderBar.DataContext is RecorderViewModel recorder)
            await recorder.ToggleAsync();
    }

    // Une entrée branchée après le démarrage apparaît à l'ouverture de la liste.
    private async void RecorderInputsOpened(object? sender, EventArgs e)
    {
        if (RecorderBar.DataContext is RecorderViewModel recorder)
            await recorder.ReloadInputsAsync();
    }

    private async void AirBufferInputsOpened(object? sender, EventArgs e)
    {
        if (AirBufferBar.DataContext is AirBufferViewModel airBuffer)
            await airBuffer.ReloadInputsAsync();
    }

    private void ReplayClick(object sender, RoutedEventArgs e) => openReplay?.Invoke();

    private void PlayClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: CartridgeSlotViewModel slot })
            model.PlayPause(slot);
    }

    private async void EjectClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: CartridgeSlotViewModel slot })
            await model.EjectAsync(slot);
    }

    private async void LoadClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: CartridgeSlotViewModel slot })
            return;
        var dialog = new CartridgePickerDialog(createPicker(), slot.Number) { Owner = this };
        if (dialog.ShowDialog() == true && dialog.ChosenMediaId is long mediaId)
            await model.DropAsync(slot, mediaId);
    }

    private void QueueClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: CartridgeSlotViewModel slot })
            new CartridgeQueueDialog(model, slot, createPicker) { Owner = this }.ShowDialog();
    }

    private void CardDragOver(object sender, DragEventArgs e)
    {
        bool accepts = e.AllowedEffects.HasFlag(DragDropEffects.Copy) &&
            (e.Data.GetDataPresent(typeof(MediaRow)) || (explorerDrop is not null &&
                e.Data.GetData(DataFormats.FileDrop) is string[] { Length: 1 } paths && MediaImporter.SupportsFile(paths[0])));
        e.Effects = accepts ? DragDropEffects.Copy : DragDropEffects.None;
        if (sender is FrameworkElement { DataContext: CartridgeSlotViewModel slot })
            slot.IsDropTarget = accepts;
        e.Handled = true;
    }

    private void CardDragLeave(object sender, DragEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: CartridgeSlotViewModel slot })
            slot.IsDropTarget = false;
    }

    private async void CardDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (sender is not FrameworkElement { DataContext: CartridgeSlotViewModel slot })
            return;
        slot.IsDropTarget = false;
        if (!e.AllowedEffects.HasFlag(DragDropEffects.Copy))
            return;
        if (e.Data.GetData(typeof(MediaRow)) is MediaRow row)
            await model.DropAsync(slot, row.Track.Id);
        else if (explorerDrop is not null && e.Data.GetData(DataFormats.FileDrop) is string[] paths)
        {
            if (await model.DropFileAsync(slot, paths, explorerDrop))
                ExplorerImported?.Invoke();
        }
    }

    private async void ApplyAlertsClick(object sender, RoutedEventArgs e) =>
        await model.ApplyAlertsAsync(int.TryParse(OrangeBox.Text, out int orange) ? orange : 0,
            int.TryParse(RedBox.Text, out int red) ? red : 0, BlinkBox.IsChecked == true);

    private async void ApplyCountClick(object sender, RoutedEventArgs e) =>
        await model.ApplyCountAsync(int.TryParse(CountBox.Text, out int count) ? count : 0);
}
