using System.Windows;
using System.Windows.Input;

namespace AntennaLive.App;

public partial class CartridgePickerDialog : Window
{
    private readonly CartridgePickerViewModel model;

    public CartridgePickerDialog(CartridgePickerViewModel model, int cartridge)
        : this(model, string.Format(CartridgeText.PickerTitle, cartridge))
    {
    }

    /// <summary>Même recherche pour choisir un titre ailleurs (fusion AzuraCast, AZC-03).</summary>
    public CartridgePickerDialog(CartridgePickerViewModel model, string title)
    {
        InitializeComponent();
        DataContext = this.model = model;
        Title = title;
        Loaded += async (_, _) =>
        {
            SearchBox.Focus();
            await model.LoadAsync();
        };
        Closed += (_, _) => model.Close();
    }

    /// <summary>Titre choisi, ou null si la boîte a été annulée.</summary>
    public long? ChosenMediaId { get; private set; }

    private void SearchKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Down or Key.Up) || model.Results.Count == 0)
            return;
        int index = Math.Clamp(ResultList.SelectedIndex + (e.Key == Key.Down ? 1 : -1), 0, model.Results.Count - 1);
        ResultList.SelectedIndex = index;
        ResultList.ScrollIntoView(ResultList.SelectedItem);
        e.Handled = true;
    }

    private void ChooseClick(object sender, RoutedEventArgs e) => Choose();

    private void ResultDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (model.Selected is not null)
            Choose();
    }

    private void Choose()
    {
        if (model.Selected is not { } row)
            return;
        ChosenMediaId = row.Track.Id;
        DialogResult = true;
    }
}
