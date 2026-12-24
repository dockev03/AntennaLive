using System.Windows;
using System.Windows.Controls;

namespace AntennaLive.App;

/// <summary>Choix de l'émission du portail à charger (POR-11).</summary>
internal sealed class PortalRundownDialog : Window
{
    private readonly ListBox list;

    public PortalRundownDialog(IReadOnlyList<string> shows)
    {
        Title = PortalText.LoadRundown;
        Width = 560;
        Height = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "BackgroundBrush");
        SetResourceReference(ForegroundProperty, "TextBrush");

        var panel = new DockPanel { Margin = new(18) };
        var hint = new TextBlock { Text = PortalText.ChooseRundown, Margin = new(0, 0, 0, 10) };
        DockPanel.SetDock(hint, Dock.Top);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new(0, 12, 0, 0) };
        DockPanel.SetDock(buttons, Dock.Bottom);
        var load = new Button { Content = PortalText.Load, IsDefault = true, MinHeight = TouchTargets.Minimum, Padding = new(18, 6, 18, 6), Margin = new(0, 0, 8, 0) };
        load.Click += (_, _) => Accept();
        buttons.Children.Add(load);
        buttons.Children.Add(new Button { Content = PortalText.CancelLoad, IsCancel = true, MinHeight = TouchTargets.Minimum, Padding = new(18, 6, 18, 6) });
        list = new ListBox { ItemsSource = shows, SelectedIndex = 0 };
        list.MouseDoubleClick += (_, _) => Accept();
        panel.Children.Add(hint);
        panel.Children.Add(buttons);
        panel.Children.Add(list);
        Content = panel;
    }

    public int Choice => list.SelectedIndex;

    private void Accept()
    {
        if (list.SelectedIndex >= 0)
            DialogResult = true;
    }
}
