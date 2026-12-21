using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AntennaLive.Core;
using AntennaLive.Data;

namespace AntennaLive.App;

public partial class CategoryDialog : Window
{
    /// <param name="processing">Profil propre de la catégorie modifiée (AUD-14), nul = hérité.</param>
    public CategoryDialog(Category? edit, Category? parent, ProcessingProfile? processing = null)
    {
        InitializeComponent();
        var choices = ProcessingChoice.For(child: parent is not null || edit?.ParentId is not null);
        Processing.ItemsSource = choices;
        Processing.SelectedItem = choices.FirstOrDefault(c => c.Profile == processing) ?? choices[0];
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

    /// <summary>Nul : la catégorie reprend le traitement de sa parente (Aucun pour une catégorie racine).</summary>
    public ProcessingProfile? SelectedProcessing => (Processing.SelectedItem as ProcessingChoice)?.Profile;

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

/// <summary>Choix du traitement d'une catégorie (AUD-14). Une sous-catégorie peut reprendre celui de sa parente.</summary>
public sealed record ProcessingChoice(string Label, ProcessingProfile? Profile)
{
    public static IReadOnlyList<ProcessingChoice> For(bool child)
    {
        List<ProcessingChoice> choices = child ? [new(ProcessingText.Inherit, null)] : [];
        choices.Add(new(ProcessingText.ProfileNone, ProcessingProfile.None));
        choices.Add(new(ProcessingText.ProfileVoice, ProcessingProfile.Voice));
        choices.Add(new(ProcessingText.ProfileMusic, ProcessingProfile.Music));
        choices.Add(new(ProcessingText.ProfileAdvert, ProcessingProfile.Advert));
        return choices;
    }
}
