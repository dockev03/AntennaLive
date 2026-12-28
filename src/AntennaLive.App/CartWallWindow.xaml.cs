using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using AntennaLive.Core;
using Microsoft.Win32;

namespace AntennaLive.App;

public partial class CartWallWindow : Window
{
    private readonly CartWallViewModel model;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1.0 / 30) };

    /// <param name="keepModel">Le modèle survit à la fenêtre (télécommande) : il est remis à neuf au lieu d'être fermé.</param>
    public CartWallWindow(CartWallViewModel model, StudioBannerModel? banner = null, bool keepModel = false)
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
            if (keepModel)
                model.Leave();
            else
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
        bool accepts = !model.IsLocked && e.Data.GetDataPresent(typeof(MediaRow)) && e.AllowedEffects.HasFlag(DragDropEffects.Copy);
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

    /// <summary>Remplit à chaque ouverture les sous-menus Voie et Groupe de la case, la valeur actuelle cochée.</summary>
    private void CellMenuOpened(object sender, RoutedEventArgs e)
    {
        if (sender is not ContextMenu { DataContext: CartButtonViewModel button } menu)
            return;
        foreach (var item in menu.Items.OfType<MenuItem>())
        {
            switch (item.Tag)
            {
                case "Lane":
                    item.Items.Clear();
                    foreach (var lane in CartLanes.All)
                        item.Items.Add(SubItem(string.Format(CartWallText.LaneItem, lane), lane, button.Lane == lane, LaneClick));
                    break;
                case "Group":
                    item.Items.Clear();
                    for (int group = CartExclusiveGroup.None; group <= CartExclusiveGroup.Max; group++)
                    {
                        string header = group == CartExclusiveGroup.None
                            ? CartWallText.GroupNone
                            : string.Format(CartWallText.GroupItem, group);
                        item.Items.Add(SubItem(header, group, button.ExclusiveGroup == group, GroupClick));
                    }
                    break;
                case "Gain":
                    item.Items.Clear();
                    // Un gain déjà réglé hors des valeurs proposées reste visible, coché, en tête de liste.
                    var gains = CartButtonGain.Presets.Contains(button.GainDb)
                        ? CartButtonGain.Presets
                        : [.. CartButtonGain.Presets.Append(button.GainDb).Order()];
                    foreach (double gain in gains)
                        item.Items.Add(SubItem(string.Format(CartWallText.GainItem, gain), gain, button.GainDb == gain, GainClick));
                    break;
                case "Color":
                    item.Items.Clear();
                    item.Items.Add(SubItem(CartWallText.ColorCategory, "", button.ChosenColor is null, ColorClick));
                    foreach (var color in CartPalette.All)
                    {
                        var entry = SubItem(CartWallText.ColorName(color.Name), color.Hex,
                            string.Equals(button.ChosenColor, color.Hex, StringComparison.OrdinalIgnoreCase), ColorClick);
                        entry.Icon = new System.Windows.Shapes.Rectangle
                        {
                            Width = 16,
                            Height = 16,
                            RadiusX = 3,
                            RadiusY = 3,
                            Fill = (SolidColorBrush)new BrushConverter().ConvertFromString(color.Hex)!
                        };
                        MenuIcons.SetHasIcon(entry, true);
                        item.Items.Add(entry);
                    }
                    break;
            }
        }
    }

    private async void GainClick(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { DataContext: CartButtonViewModel button, Tag: double gain })
            await model.SetGainAsync(button, gain);
    }

    private async void DuckClick(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { DataContext: CartButtonViewModel button })
            await model.SetDucksAsync(button, !button.Ducks);
    }

    private async void ColorClick(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { DataContext: CartButtonViewModel button, Tag: string color })
            await model.SetColorAsync(button, color.Length == 0 ? null : color);
    }

    private void LockChanged(object sender, RoutedEventArgs e) => model.SetLocked(LockPages.IsChecked == true);

    private async void AddProfileClick(object sender, RoutedEventArgs e)
    {
        if (AccessService.Require(this, Permission.ManageProfiles))
            await model.AddPresenterAsync(ProfileNameBox.Text);
    }

    private async void RenameProfileClick(object sender, RoutedEventArgs e)
    {
        if (AccessService.Require(this, Permission.ManageProfiles))
            await model.RenamePresenterAsync(ProfileNameBox.Text);
    }

    private async void DeleteProfileClick(object sender, RoutedEventArgs e)
    {
        if (!AccessService.Require(this, Permission.ManageProfiles))
            return;
        if (model.SelectedPresenter is not { } presenter)
            return;
        var answer = MessageBox.Show(this, string.Format(CartWallText.ConfirmDeleteProfile, presenter.Name), CartWallText.Title,
            MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (answer == MessageBoxResult.Yes)
            await model.DeletePresenterAsync();
    }

    private static MenuItem SubItem(string header, object tag, bool isChecked, RoutedEventHandler click)
    {
        var item = new MenuItem { Header = header, Tag = tag, IsChecked = isChecked };
        item.Click += click;
        return item;
    }

    private async void LaneClick(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { DataContext: CartButtonViewModel button, Tag: CartLane lane })
            await model.SetLaneAsync(button, lane);
    }

    private async void GroupClick(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { DataContext: CartButtonViewModel button, Tag: int group })
            await model.SetExclusiveGroupAsync(button, group);
    }

    private void StopLaneClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: CartLaneViewModel lane })
            model.StopLane(lane.Lane);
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

    private async void ExportPageClick(object sender, RoutedEventArgs e)
    {
        if (model.SelectedPage is not { } page)
            return;
        var dialog = new SaveFileDialog
        {
            Title = CartWallText.PageExportTitle,
            Filter = CartWallText.PageFileFilter,
            DefaultExt = CartPageExchange.Extension,
            FileName = string.Concat(page.Name.Split(System.IO.Path.GetInvalidFileNameChars())) + CartPageExchange.Extension
        };
        if (dialog.ShowDialog(this) == true)
            await model.ExportPageAsync(dialog.FileName);
    }

    private async void ImportPageClick(object sender, RoutedEventArgs e)
    {
        if (!AccessService.Require(this, Permission.ChangeConfiguration))
            return;
        var dialog = new OpenFileDialog { Title = CartWallText.PageImportTitle, Filter = CartWallText.PageFileFilter, CheckFileExists = true };
        if (dialog.ShowDialog(this) != true || await model.PreviewImportAsync(dialog.FileName) is not { } plan)
            return;

        string summary = CartPageReports.Summary(plan);
        var rows = CartPageReports.Rows(plan);
        if (plan.Assignments.Count == 0)
        {
            await model.ApplyImportAsync(plan); // affiche le message « rien d'importé »
            if (rows.Count > 0)
                new ListReportWindow(CartWallText.PageReportTitle, summary, rows) { Owner = this }.ShowDialog();
            return;
        }
        if (new ListReportWindow(CartWallText.PageReportTitle, summary, rows, confirm: true) { Owner = this }.ShowDialog() == true)
            await model.ApplyImportAsync(plan);
    }
}
