using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;

namespace AntennaLive.App;

/// <summary>Fenêtre de réécoute antenne (ANI-13) : la logique est dans <see cref="AirReplayViewModel"/>.</summary>
public partial class AirReplayWindow : Window
{
    private readonly AirReplayViewModel model;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1.0 / 30) };

    public AirReplayWindow(AirReplayViewModel model)
    {
        InitializeComponent();
        DataContext = this.model = model;
        SourcePanel.Visibility = model.HasArchive ? Visibility.Visible : Visibility.Collapsed;
        Wave.Editable = true;
        Wave.ShowRuler = true;
        Wave.TagFor = kind => kind == MarkerKind.CueIn ? AirReplayText.StartTag : AirReplayText.EndTag;
        Wave.CursorChanged += time => model.Cursor = time;
        Wave.MarkerChanged += (kind, time) => model.Drag(kind == MarkerKind.CueIn, time);
        model.PassageChanged += ShowPassage;
        model.SelectionChanged += ShowSelection;
        timer.Tick += (_, _) =>
        {
            Wave.Playhead = model.Playhead;
            Wave.RevealPlayhead();
        };
        Loaded += async (_, _) =>
        {
            timer.Start();
            await model.RefreshAsync();
        };
        Closed += async (_, _) =>
        {
            timer.Stop();
            model.PassageChanged -= ShowPassage;
            model.SelectionChanged -= ShowSelection;
            await model.CloseAsync();
        };
    }

    private void ShowPassage()
    {
        var passage = model.Passage;
        Wave.RulerOrigin = passage?.StartUtc;
        Wave.Gaps = passage is null ? [] : [.. passage.Gaps.Select(gap => (gap.Start, gap.End))];
        Wave.Message = model.Message;
        Wave.EditCursor = null;
        Wave.Playhead = null;
        Wave.SetTrack(passage?.Peaks, passage?.Duration ?? TimeSpan.Zero);
        ShowSelection();
    }

    private void ShowSelection() => Wave.Markers = new(CueIn: model.Start, CueOut: model.End);

    private async void EarlierClick(object sender, RoutedEventArgs e) => await model.EarlierAsync();
    private async void LaterClick(object sender, RoutedEventArgs e) => await model.LaterAsync();
    private async void RefreshClick(object sender, RoutedEventArgs e) => await model.RefreshAsync();

    private async void GoToClick(object sender, RoutedEventArgs e) => await model.GoToAsync();

    private async void GoToKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
            return;
        e.Handled = true;
        await model.GoToAsync();
    }

    // Pendant l'écoute, « ici » est la tête de lecture ; sinon le curseur.
    private void StartClick(object sender, RoutedEventArgs e)
    {
        if ((model.Playhead ?? Wave.EditCursor) is { } at)
            model.SetStart(at);
    }

    private void EndClick(object sender, RoutedEventArgs e)
    {
        if ((model.Playhead ?? Wave.EditCursor) is { } at)
            model.SetEnd(at);
    }

    private async void ListenClick(object sender, RoutedEventArgs e) => await model.ListenAsync();
    private async void StopClick(object sender, RoutedEventArgs e) => await model.StopAsync();
    private async void SendClick(object sender, RoutedEventArgs e) => await model.SendAsync();
}
