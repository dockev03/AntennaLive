using System.Windows;
using System.Windows.Controls;

namespace AntennaLive.App;

/// <summary>Nom sous lequel enregistrer la recherche actuelle (MED-25).</summary>
public partial class FilterNameDialog : Window
{
    public FilterNameDialog(string name)
    {
        InitializeComponent();
        FilterName.Text = name;
        Loaded += (_, _) =>
        {
            FilterName.Focus();
            FilterName.SelectAll();
        };
    }

    public string FilterNameText => FilterName.Text.Trim();

    private void NameChanged(object sender, TextChangedEventArgs e) => SaveButton.IsEnabled = FilterNameText.Length > 0;

    private void SaveClick(object sender, RoutedEventArgs e) => DialogResult = true;
}
