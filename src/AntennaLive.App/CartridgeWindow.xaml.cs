using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using AntennaLive.Data;

namespace AntennaLive.App;

public partial class CartridgeWindow : Window
{
    private readonly CartridgeViewModel model;
    private readonly Func<CartridgePickerViewModel> createPicker;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1.0 / 30) };

    public CartridgeWindow(CartridgeViewModel model, Func<CartridgePickerViewModel> createPicker, MicOnAir? mic = null)
    {
        InitializeComponent();
        DataContext = this.model = model;
        Mic.DataContext = mic;
        this.createPicker = createPicker;
        timer.Tick += (_, _) => model.Refresh();
        Loaded += async (_, _) =>
        {
            await model.LoadAsync();
            timer.Start();
        };
        Closed += (_, _) =>
        {
            timer.Stop();
            model.Close();
        };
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

    private void CardDragOver(object sender, DragEventArgs e)
    {
        bool accepts = e.Data.GetDataPresent(typeof(MediaRow)) && e.AllowedEffects.HasFlag(DragDropEffects.Copy);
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
        if (e.Data.GetData(typeof(MediaRow)) is MediaRow row)
            await model.DropAsync(slot, row.Track.Id);
    }

    private async void ApplyAlertsClick(object sender, RoutedEventArgs e) =>
        await model.ApplyAlertsAsync(int.TryParse(OrangeBox.Text, out int orange) ? orange : 0,
            int.TryParse(RedBox.Text, out int red) ? red : 0, BlinkBox.IsChecked == true);

    private async void ApplyCountClick(object sender, RoutedEventArgs e) =>
        await model.ApplyCountAsync(int.TryParse(CountBox.Text, out int count) ? count : 0);
}
