using System.Windows;
using AntennaLive.Core;

namespace AntennaLive.App;

/// <summary>Modèles d'émission (CON-21). La génération est ouverte à tous ; modifier un modèle demande le mode Admin.</summary>
public partial class ClockTemplatesWindow : Window
{
    private readonly ClockTemplatesViewModel model;

    internal ClockTemplatesWindow(ClockTemplatesViewModel model)
    {
        InitializeComponent();
        DataContext = this.model = model;
        Loaded += async (_, _) => await model.LoadAsync();
    }

    private bool CanEdit() => AccessService.Require(this, Permission.ChangeConfiguration);

    private async void NewClick(object sender, RoutedEventArgs e)
    {
        if (CanEdit())
            await model.NewAsync();
    }

    private async void SaveClick(object sender, RoutedEventArgs e)
    {
        if (CanEdit())
            await model.SaveAsync();
    }

    private async void DeleteClick(object sender, RoutedEventArgs e)
    {
        if (CanEdit())
            await model.DeleteAsync();
    }

    private async void GenerateClick(object sender, RoutedEventArgs e) => await model.GenerateAsync();

    /// <summary>Règles de rotation et de séparation (CON-22) : réglage du poste, réservé au mode Admin.</summary>
    private async void RulesClick(object sender, RoutedEventArgs e)
    {
        if (!CanEdit() || await model.LoadRulesAsync() is not { } rules)
            return;
        var dialog = new PlaylistRulesDialog(rules) { Owner = this };
        if (dialog.ShowDialog() == true)
            await model.SaveRulesAsync(dialog.Result);
    }

    private void AddSlotClick(object sender, RoutedEventArgs e)
    {
        if (!CanEdit())
            return;
        var dialog = new ClockSlotDialog(model.Categories, null) { Owner = this };
        if (dialog.ShowDialog() == true)
            model.AddSlot(dialog.Result);
    }

    private void EditSlotClick(object sender, RoutedEventArgs e)
    {
        if (model.SelectedSlot is not { } row || !CanEdit())
            return;
        var dialog = new ClockSlotDialog(model.Categories, row.Slot) { Owner = this };
        if (dialog.ShowDialog() == true)
            model.ReplaceSelectedSlot(dialog.Result);
    }

    private void UpSlotClick(object sender, RoutedEventArgs e)
    {
        if (CanEdit())
            model.MoveSelectedSlot(-1);
    }

    private void DownSlotClick(object sender, RoutedEventArgs e)
    {
        if (CanEdit())
            model.MoveSelectedSlot(1);
    }

    private void RemoveSlotClick(object sender, RoutedEventArgs e)
    {
        if (CanEdit())
            model.RemoveSelectedSlot();
    }

    private void CloseClick(object sender, RoutedEventArgs e) => Close();
}
