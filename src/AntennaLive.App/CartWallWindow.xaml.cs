using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using AntennaLive.Core;

namespace AntennaLive.App;

public partial class CartWallWindow : Window
{
    private readonly CartWallViewModel model;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1.0 / 30) };

    public CartWallWindow(CartWallViewModel model, StudioBannerModel? banner = null)
    {
        InitializeComponent();
        DataContext = this.model = model;
        if (banner is null)
            Banner.Visibility = Visibility.Collapsed;
        else
            Banner.DataContext = banner;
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

    /// <summary>Dépôt tactile d'un titre de la médiathèque : vrai si le point écran tombe sur une case du cart wall.</summary>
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
            if (element is FrameworkElement { DataContext: CartButtonViewModel button } and Button)
            {
                _ = model.DropAsync(button, track.Track.Id);
                return true;
            }
        }
        return true; // Sur la fenêtre mais pas sur une case : le dépôt est absorbé, il ne tombe pas sur le conducteur dessous.
    }

    private void EditCellsChanged(object sender, RoutedEventArgs e) =>
        EditCellsStatus.Text = EditCells.IsChecked == true ? CartWallText.EditCellsHint : "";

    private async void PadClick(object sender, RoutedEventArgs e)
    {
        if (EditCells.IsChecked == true && sender is Button { ContextMenu: { } menu } pad)
        {
            // Mode cases : l'appui ouvre le menu de la case, sans la lancer (alternative visible à l'appui long).
            menu.PlacementTarget = pad;
            menu.IsOpen = true;
            return;
        }
        if (sender is FrameworkElement { DataContext: CartButtonViewModel button })
            await model.PressAsync(button);
    }

    private void PadDragOver(object sender, DragEventArgs e)
    {
        bool accepts = e.Data.GetDataPresent(typeof(MediaRow)) && e.AllowedEffects.HasFlag(DragDropEffects.Copy);
        e.Effects = accepts ? DragDropEffects.Copy : DragDropEffects.None;
        if (sender is FrameworkElement { DataContext: CartButtonViewModel button })
            button.IsDropTarget = accepts;
        e.Handled = true;
    }

    private void PadDragLeave(object sender, DragEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: CartButtonViewModel button })
            button.IsDropTarget = false;
    }

    private async void PadDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (sender is not FrameworkElement { DataContext: CartButtonViewModel button })
            return;
        button.IsDropTarget = false;
        if (e.Data.GetData(typeof(MediaRow)) is MediaRow row)
            await model.DropAsync(button, row.Track.Id);
    }

    private async void ModeClick(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { DataContext: CartButtonViewModel button, Tag: CartButtonMode mode })
            await model.SetModeAsync(button, mode);
    }

    private async void ClearClick(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { DataContext: CartButtonViewModel button })
            await model.ClearAsync(button);
    }

    private void StopClick(object sender, RoutedEventArgs e) => model.Stop();

    private async void ApplyStopFadeClick(object sender, RoutedEventArgs e)
    {
        if (int.TryParse(StopFadeBox.Text, out int milliseconds))
            await model.ApplyStopFadeAsync(milliseconds);
        else
            await model.ApplyStopFadeAsync(-1);
    }

    private async void AddPageClick(object sender, RoutedEventArgs e) => await model.AddPageAsync(PageName.Text);

    private async void RenamePageClick(object sender, RoutedEventArgs e) => await model.RenamePageAsync(PageName.Text);

    private async void DeletePageClick(object sender, RoutedEventArgs e)
    {
        if (model.SelectedPage is not { } page)
            return;
        var answer = MessageBox.Show(this, string.Format(CartWallText.ConfirmDelete, page.Name), CartWallText.Title,
            MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (answer == MessageBoxResult.Yes)
            await model.DeletePageAsync();
    }

    private async void ApplyGridClick(object sender, RoutedEventArgs e)
    {
        if (int.TryParse(GridColumns.Text, out int columns) && int.TryParse(GridRows.Text, out int rows))
            await model.ResizeAsync(columns, rows);
        else
            await model.ResizeAsync(0, 0);
    }
}
