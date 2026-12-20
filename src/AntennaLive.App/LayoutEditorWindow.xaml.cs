using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace AntennaLive.App;

/// <summary>
/// Choix de l'écran de chaque module et du découpage du 34" (PER-05). Le brouillon se règle par <see cref="StudioLayout"/> :
/// l'écran ne fait que le montrer. Rien ne bouge avant Appliquer ; seul « Appliquer et mémoriser » écrit.
/// </summary>
public partial class LayoutEditorWindow : Window
{
    private static readonly StudioModule[] Modules =
        [StudioModule.Rundown, StudioModule.CartWall, StudioModule.Cartridges, StudioModule.Library];

    private readonly ScreenLayoutService service;
    private readonly IReadOnlyList<MonitorInfo> monitors;
    private readonly Dictionary<StudioModule, ComboBox> choices = [];
    private StudioLayout draft;
    private bool refreshing = true;

    internal LayoutEditorWindow(ScreenLayoutService service)
    {
        InitializeComponent();
        this.service = service;
        monitors = service.Monitors;
        draft = service.Layout;
        BuildRows();
        Refresh();
        if (monitors.Count == 0)
            Note.Text = LayoutText.EditorNoScreen;
    }

    private static string ModuleName(StudioModule module) => module switch
    {
        StudioModule.Rundown => LayoutText.ModuleRundown,
        StudioModule.CartWall => LayoutText.ModuleCartWall,
        StudioModule.Cartridges => LayoutText.ModuleCartridges,
        _ => LayoutText.ModuleLibrary
    };

    private string MonitorLabel(int index) =>
        string.Format(LayoutText.MonitorFormat, index + 1, monitors[index].Bounds.Width, monitors[index].Bounds.Height) +
        (monitors[index].IsPrimary ? LayoutText.MonitorPrimary : "");

    private void BuildRows()
    {
        for (int row = 0; row < Modules.Length; row++)
        {
            var module = Modules[row];
            Rows.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var name = new TextBlock { Text = ModuleName(module), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 8, 4) };
            var combo = new ComboBox { MinHeight = TouchTargets.Minimum, Margin = new Thickness(0, 4, 8, 4) };
            AutomationProperties.SetName(combo, ModuleName(module));
            for (int i = 0; i < monitors.Count; i++)
                combo.Items.Add(MonitorLabel(i));
            combo.SelectionChanged += (_, _) => MonitorChanged(module, combo.SelectedIndex);
            var open = new CheckBox
            {
                Content = LayoutText.OpenAtStartup,
                VerticalContentAlignment = VerticalAlignment.Center,
                MinHeight = TouchTargets.Minimum,
                Margin = new Thickness(0, 4, 0, 4),
                Tag = module
            };
            open.Click += (_, _) =>
            {
                draft = draft.WithOpenAtStartup(module, open.IsChecked == true);
                Refresh();
            };
            Grid.SetRow(name, row);
            Grid.SetRow(combo, row);
            Grid.SetColumn(combo, 1);
            Grid.SetRow(open, row);
            Grid.SetColumn(open, 2);
            Rows.Children.Add(name);
            Rows.Children.Add(combo);
            Rows.Children.Add(open);
            choices[module] = combo;
        }
    }

    private void MonitorChanged(StudioModule module, int index)
    {
        if (refreshing || index < 0 || index >= monitors.Count)
            return;
        draft = draft.WithMonitor(module, monitors[index].Id);
        Refresh();
    }

    private void Refresh()
    {
        refreshing = true;
        foreach (var module in Modules)
        {
            var layout = draft.Find(module);
            int index = layout?.MonitorId is { } id ? monitors.ToList().FindIndex(m => m.Id == id) : -1;
            choices[module].SelectedIndex = index;
            foreach (var open in Rows.Children.OfType<CheckBox>().Where(c => c.Tag is StudioModule m && m == module))
            {
                open.IsChecked = layout?.OpenAtStartup == true;
                open.IsEnabled = module != StudioModule.Rundown;
            }
        }
        if (draft.RundownShare is { } share)
        {
            SplitPanel.Visibility = Visibility.Visible;
            SplitSlider.Value = Math.Round(share * 100);
            SplitLabel.Text = string.Format(LayoutText.EditorSplitValue, (int)SplitSlider.Value, 100 - (int)SplitSlider.Value);
        }
        else
        {
            SplitPanel.Visibility = Visibility.Collapsed;
        }
        refreshing = false;
    }

    private void SplitChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (refreshing)
            return;
        draft = draft.WithSplit(e.NewValue / 100);
        Refresh();
    }

    private async void ApplyClick(object sender, RoutedEventArgs e) => await ApplyAsync(false);

    private async void ApplyRememberClick(object sender, RoutedEventArgs e) => await ApplyAsync(true);

    private async Task ApplyAsync(bool remember)
    {
        bool done = await service.ApplyEditedAsync(draft, remember, CancellationToken.None);
        Note.Text = !done ? LayoutText.SaveError : remember ? LayoutText.Saved : LayoutText.EditorApplied;
    }

    private void CloseClick(object sender, RoutedEventArgs e) => Close();
}
