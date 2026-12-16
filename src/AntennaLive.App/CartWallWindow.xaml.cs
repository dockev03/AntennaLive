using System.Windows;
using System.Windows.Threading;

namespace AntennaLive.App;

public partial class CartWallWindow : Window
{
    private readonly CartWallViewModel model;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1.0 / 30) };

    public CartWallWindow(CartWallViewModel model)
    {
        InitializeComponent();
        DataContext = this.model = model;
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

    internal Task AssignAsync(long mediaId) => model.AssignAsync(mediaId);

    private async void PadClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: CartButtonViewModel button })
            await model.PressAsync(button);
    }

    private void StopClick(object sender, RoutedEventArgs e) => model.Stop();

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
