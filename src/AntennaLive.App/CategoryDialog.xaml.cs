using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AntennaLive.Data;

namespace AntennaLive.App;

public partial class CategoryDialog : Window
{
    public CategoryDialog(Category? edit, Category? parent)
    {
        InitializeComponent();
        Title = parent != null ? string.Format(LibraryText.Child, parent.Name)
            : edit != null ? LibraryText.Edit : LibraryText.Create;
        CategoryName.Text = edit?.Name ?? "";
        Hex.Text = edit?.Color ?? parent?.Color ?? "#52E1BE";
        string[] colors = ["#52E1BE", "#FFB86A", "#75B9FF", "#FF8494", "#BEA1FF", "#FFDA70", "#70D6FF", "#F6A2DC"];
        foreach (var color in colors)
        {
            var button = new Button { Background = BrushOf(color), ToolTip = color, MinWidth = 0, Height = TouchTargets.Minimum };
            button.Click += (_, _) => Hex.Text = color;
            Palette.Children.Add(button);
        }
        Loaded += (_, _) => CategoryName.Focus();
    }

    private static Brush BrushOf(string hex) => new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));

    private void ColorChanged(object sender, TextChangedEventArgs e)
    {
        string hex = Hex.Text;
        Sample.Fill = hex.Length == 7 && hex[0] == '#' && hex.Skip(1).All(char.IsAsciiHexDigit) ? BrushOf(hex) : null;
    }

    private void SaveClick(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(CategoryName.Text) || Sample.Fill is null)
            Error.Text = LibraryText.Invalid;
        else
            DialogResult = true;
    }
}
