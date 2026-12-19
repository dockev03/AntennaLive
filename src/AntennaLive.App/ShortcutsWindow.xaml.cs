using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace AntennaLive.App;

/// <summary>Écran des raccourcis clavier (PER-07) : une ligne par action, capture de la touche, enregistrement immédiat.</summary>
public partial class ShortcutsWindow : Window
{
    private readonly ShortcutPreferences preferences;
    private readonly Dictionary<string, TextBlock> chordTexts = [];
    private string? capturing;

    internal ShortcutsWindow(ShortcutPreferences preferences, bool loadFailed)
    {
        InitializeComponent();
        this.preferences = preferences;
        BuildRows();
        Refresh();
        if (loadFailed)
            Note.Text = ShortcutText.LoadError;
        PreviewKeyDown += CaptureKeyDown;
        Deactivated += (_, _) => StopCapture();
    }

    private void BuildRows()
    {
        foreach (var group in ShortcutCatalog.All.GroupBy(a => a.Group))
        {
            var rows = new StackPanel { Margin = new Thickness(0, 4, 0, 8) };
            var first = group.First();
            if (first.Kind == ShortcutKind.Hold)
                rows.Children.Add(Hint(ShortcutText.PanicHint));
            else if (group.Key == ShortcutGroups.CartWallButtons)
                rows.Children.Add(Hint(ShortcutText.ButtonHint));
            foreach (var action in group)
                rows.Children.Add(Row(action));
            Groups.Children.Add(new Expander
            {
                Header = group.Key,
                Foreground = (System.Windows.Media.Brush)FindResource("TextBrush"),
                IsExpanded = group.Key != ShortcutGroups.CartWallButtons && group.Key != ShortcutGroups.Cartridges,
                Content = rows,
                Margin = new Thickness(0, 0, 0, 6)
            });
        }
    }

    private static TextBlock Hint(string text) => new()
    {
        Text = text,
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 0, 0, 6),
        Foreground = (System.Windows.Media.Brush)Application.Current.FindResource("MutedBrush")
    };

    private UIElement Row(ShortcutAction action)
    {
        var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
        var clear = new Button { Content = ShortcutText.Clear, Margin = new Thickness(6, 0, 0, 0), MinWidth = 84 };
        clear.Click += (_, _) => Assign(action.Id, null);
        var change = new Button { Content = ShortcutText.Change, Margin = new Thickness(6, 0, 0, 0), MinWidth = 96 };
        change.Click += (_, _) => StartCapture(action.Id);
        AutomationProperties.SetName(change, $"{ShortcutText.Change} : {action.Label}");
        AutomationProperties.SetName(clear, $"{ShortcutText.Clear} : {action.Label}");
        DockPanel.SetDock(clear, Dock.Right);
        DockPanel.SetDock(change, Dock.Right);
        var chord = new TextBlock
        {
            Width = 190,
            VerticalAlignment = VerticalAlignment.Center,
            FontWeight = FontWeights.SemiBold,
            TextAlignment = TextAlignment.Right
        };
        DockPanel.SetDock(chord, Dock.Right);
        chordTexts[action.Id] = chord;
        row.Children.Add(clear);
        row.Children.Add(change);
        row.Children.Add(chord);
        row.Children.Add(new TextBlock { Text = action.Label, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });
        return row;
    }

    private void Refresh()
    {
        foreach (var (id, text) in chordTexts)
        {
            if (capturing == id)
                text.Text = ShortcutText.Waiting;
            else
                text.Text = preferences.Map.ChordOf(id) is { } chord ? chord.ToString() : ShortcutText.None;
        }
    }

    private void StartCapture(string id)
    {
        capturing = id;
        Note.Text = "";
        Refresh();
    }

    private void StopCapture()
    {
        if (capturing is null)
            return;
        capturing = null;
        Refresh();
    }

    private void CaptureKeyDown(object sender, KeyEventArgs e)
    {
        if (capturing is not { } id)
            return;
        e.Handled = true;
        if (e.Key == Key.Escape)
        {
            StopCapture();
            return;
        }
        if (ShortcutChord.From(e, Keyboard.Modifiers) is { } chord)
            Assign(id, chord);
    }

    private async void Assign(string id, ShortcutChord? chord)
    {
        capturing = null;
        var result = preferences.Map.TryAssign(id, chord, out var conflict);
        Refresh();
        switch (result)
        {
            case ShortcutAssign.Reserved:
                Note.Text = ShortcutText.Reserved;
                return;
            case ShortcutAssign.Conflict:
                Note.Text = string.Format(ShortcutText.Conflict, ShortcutCatalog.Find(conflict!)?.Label);
                return;
            case ShortcutAssign.Done:
                await SaveAsync();
                return;
        }
    }

    private async Task SaveAsync()
    {
        try
        {
            await preferences.SaveAsync(CancellationToken.None);
            Note.Text = "";
        }
        catch (Exception)
        {
            Note.Text = ShortcutText.SaveError;
        }
    }

    private async void ResetClick(object sender, RoutedEventArgs e)
    {
        capturing = null;
        preferences.Map.ResetToDefaults();
        Refresh();
        await SaveAsync();
    }

    private void CloseClick(object sender, RoutedEventArgs e) => Close();
}
