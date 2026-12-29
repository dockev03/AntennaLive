using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using AntennaLive.Audio;
using AntennaLive.Core;

namespace AntennaLive.App;

/// <summary>Rubrique Routage : une paire X-USB par lecteur (AUD-02).</summary>
public partial class SettingsWindow
{
    private readonly ComboBox[] pairs = new ComboBox[RoutingMatrix.PlayerCount];
    private readonly TextBlock[] labels = new TextBlock[RoutingMatrix.PlayerCount];

    /// <summary>Faux si le routage enregistré est illisible : X-USB reste bloqué jusqu'à un nouvel enregistrement.</summary>
    internal bool IsRoutingValid { get; private set; } = true;

    internal event Action? RoutingSaved;

    /// <summary>Noms des lecteurs, dans l'ordre de <see cref="PlayerId"/>.</summary>
    internal static string[] PlayerNames() =>
    [
        string.Format(Strings.Deck, 'A'), string.Format(Strings.Deck, 'B'),
        .. "ABCD".Select(letter => string.Format(Strings.Wall, letter)),
        .. Enumerable.Range(1, 8).Select(number => string.Format(Strings.Cartridge, number)),
        Strings.Preview
    ];

    private async Task LoadRoutingAsync(CancellationToken token)
    {
        IsRoutingValid = await routing.LoadAsync(token);
        BuildRoutes();
        ShowRouting();
        if (!IsRoutingValid)
            Warn(Routes, RoutingItem);
    }

    private void BuildRoutes()
    {
        Routes.Children.Clear();
        var names = PlayerNames();
        string[] choices = Enumerable.Range(0, RoutingMatrix.ChannelCount / 2)
            .Select(i => string.Format(Strings.Pair, 2 * i + 1, 2 * i + 2)).ToArray();
        for (int i = 0; i < names.Length; i++)
        {
            var row = new DockPanel { Margin = new Thickness(0, 2, 4, 2) };
            var pair = new ComboBox { ItemsSource = choices, Width = 96, Margin = new Thickness(24, 0, 0, 0) };
            AutomationProperties.SetName(pair, names[i]);
            pair.SelectionChanged += (_, _) =>
            {
                RoutingStatus.Foreground = Themed("WarningBrush");
                RoutingStatus.Text = Strings.Unsaved;
            };
            DockPanel.SetDock(pair, Dock.Right);
            row.Children.Add(pairs[i] = pair);
            row.Children.Add(labels[i] = new TextBlock { Text = names[i], VerticalAlignment = VerticalAlignment.Center });
            Routes.Children.Add(row);
        }
    }

    private void ShowRouting()
    {
        if (Routes.Children.Count == 0)
            return;
        for (int i = 0; i < pairs.Length; i++)
            pairs[i].SelectedIndex = players.Routing[(PlayerId)i] / 2;
        RoutingStatus.Foreground = Themed("ErrorTextBrush");
        RoutingStatus.Text = IsRoutingValid ? "" : Strings.InvalidRouting;
    }

    /// <summary>Nom des lecteurs en cours de diffusion à la couleur d'accent, tant que la rubrique est à l'écran.</summary>
    internal void ShowActivity(bool online)
    {
        if (!RoutingPage.IsVisible || Routes.Children.Count == 0)
            return;
        for (int i = 0; i < labels.Length; i++)
        {
            bool active = online && players[(PlayerId)i].Snapshot.State is (PlayerState.Playing or PlayerState.Ending);
            var color = Themed(active ? "AccentBrush" : "TextBrush");
            if (labels[i].Foreground != color)
                labels[i].Foreground = color;
        }
    }

    private async void ApplyClick(object sender, RoutedEventArgs e)
    {
        if (!AccessService.Require(this, Permission.ChangeConfiguration))
            return;
        Routes.IsEnabled = Apply.IsEnabled = false;
        RoutingStatus.Foreground = Themed("ErrorTextBrush");
        try
        {
            var matrix = new RoutingMatrix(pairs.Select(pair => 2 * pair.SelectedIndex + 1).ToArray());
            await routing.SaveAsync(matrix, closing);
            IsRoutingValid = true;
            ClearWarning(Routes);
            RoutingSaved?.Invoke();
            RoutingStatus.Foreground = Themed("AccentBrush");
            RoutingStatus.Text = Strings.Saved;
        }
        catch (ArgumentException) { RoutingStatus.Text = Strings.Duplicate; }
        catch (OperationCanceledException) when (closing.IsCancellationRequested) { }
        catch (Exception) { RoutingStatus.Text = Strings.SaveError; }
        finally { Routes.IsEnabled = Apply.IsEnabled = true; }
    }
}
