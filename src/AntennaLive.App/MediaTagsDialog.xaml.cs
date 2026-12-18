using System.Windows;

namespace AntennaLive.App;

public partial class MediaTagsDialog : Window
{
    public MediaTagsDialog(IReadOnlyList<string> tags)
    {
        InitializeComponent();
        TagNames.Text = string.Join(Environment.NewLine, tags);
        Loaded += (_, _) => TagNames.Focus();
    }

    public string[] Tags => TagNames.Text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);

    private void SaveClick(object sender, RoutedEventArgs e) => DialogResult = true;
}
