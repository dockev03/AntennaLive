using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using AntennaLive.Integrations.Webhooks;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AntennaLive.App;

/// <summary>Réglage des webhooks (demande PO sur OAD-03). Les valeurs d'en-têtes ne sont jamais réaffichées.</summary>
public partial class WebhookWindow : Window
{
    private sealed class HeaderDraft(string name, bool saved)
    {
        public string Name { get; set; } = name;
        public string NewValue { get; set; } = "";
        public bool Saved { get; } = saved;
    }

    private sealed class Draft(Guid id) : ObservableObject
    {
        private string name = "";
        public Guid Id { get; } = id;
        public string Name { get => name; set { if (SetProperty(ref name, value)) OnPropertyChanged(nameof(Label)); } }
        public string Label => string.IsNullOrWhiteSpace(name) ? WebhookText.NewRule : name;
        public bool Enabled { get; set; } = true;
        public WebhookEvent Event { get; set; } = WebhookEvent.MicOn;
        public string Method { get; set; } = "POST";
        public string Url { get; set; } = "";
        public string Body { get; set; } = "";
        public List<HeaderDraft> Headers { get; set; } = [];
    }

    private sealed record EventChoice(WebhookEvent Value, string Label);

    private sealed record HeaderRow(HeaderDraft Draft, TextBox Name, PasswordBox Value);

    private readonly WebhookPreferences preferences;
    private readonly WebhookService service;
    private readonly CancellationTokenSource lifetime = new();
    private readonly ObservableCollection<Draft> drafts = [];
    private readonly List<HeaderRow> headerRows = [];
    private Draft? shown;

    internal WebhookWindow(WebhookPreferences preferences, WebhookService service)
    {
        this.preferences = preferences;
        this.service = service;
        InitializeComponent();
        EventBox.ItemsSource = new[]
        {
            new EventChoice(WebhookEvent.MicOn, WebhookText.EventMicOn),
            new EventChoice(WebhookEvent.MicOff, WebhookText.EventMicOff),
            new EventChoice(WebhookEvent.TrackStarted, WebhookText.EventTrackStarted),
            new EventChoice(WebhookEvent.LiveChanged, WebhookText.EventLiveChanged)
        };
        MethodBox.ItemsSource = WebhookRules.Methods;
        Rules.ItemsSource = drafts;
        Reload(null);
        if (preferences.LoadFailed)
            Note.Text = WebhookText.LoadError;
    }

    private void Reload(Guid? select)
    {
        shown = null;
        drafts.Clear();
        foreach (var stored in preferences.Current)
            drafts.Add(new Draft(stored.Id)
            {
                Name = stored.Name,
                Enabled = stored.Enabled,
                Event = stored.Event,
                Method = stored.Method,
                Url = stored.Url,
                Body = stored.Body,
                Headers = [.. stored.Headers.Select(h => new HeaderDraft(h.Name, saved: true))]
            });
        Rules.SelectedItem = drafts.FirstOrDefault(d => d.Id == select) ?? drafts.FirstOrDefault();
        ShowForm();
    }

    private void RuleSelected(object sender, SelectionChangedEventArgs e)
    {
        Commit();
        shown = Rules.SelectedItem as Draft;
        ShowForm();
    }

    private void ShowForm()
    {
        bool any = shown is not null;
        FormScroll.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        EmptyNote.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
        HeaderRows.Children.Clear();
        headerRows.Clear();
        if (shown is null)
            return;
        EnabledBox.IsChecked = shown.Enabled;
        NameBox.Text = shown.Name;
        EventBox.SelectedItem = ((IEnumerable<EventChoice>)EventBox.ItemsSource).First(c => c.Value == shown.Event);
        MethodBox.SelectedItem = shown.Method;
        UrlBox.Text = shown.Url;
        BodyBox.Text = shown.Body;
        foreach (var header in shown.Headers)
            AddHeaderRow(header);
    }

    /// <summary>Recopie le formulaire dans le brouillon affiché.</summary>
    private void Commit()
    {
        if (shown is null)
            return;
        shown.Enabled = EnabledBox.IsChecked == true;
        shown.Name = NameBox.Text;
        shown.Event = (EventBox.SelectedItem as EventChoice)?.Value ?? shown.Event;
        shown.Method = MethodBox.SelectedItem as string ?? shown.Method;
        shown.Url = UrlBox.Text;
        shown.Body = BodyBox.Text;
        shown.Headers = [.. headerRows.Select(row =>
            new HeaderDraft(row.Name.Text, row.Draft.Saved) { NewValue = row.Value.Password })];
    }

    private void NameChanged(object sender, TextChangedEventArgs e)
    {
        if (shown is not null)
            shown.Name = NameBox.Text;
    }

    private void AddHeaderClick(object sender, RoutedEventArgs e) => AddHeaderRow(new HeaderDraft("", saved: false));

    private void AddHeaderRow(HeaderDraft header)
    {
        var name = new TextBox
        {
            Text = header.Name,
            MaxLength = 64,
            Padding = new Thickness(8, 6, 8, 6),
            Margin = new Thickness(0, 0, 8, 0)
        };
        System.Windows.Automation.AutomationProperties.SetName(name, WebhookText.HeaderName);
        var value = new PasswordBox { MaxLength = 2048, Padding = new Thickness(8, 6, 8, 6), Margin = new Thickness(0, 0, 8, 0) };
        System.Windows.Automation.AutomationProperties.SetName(value, header.Saved ? WebhookText.HeaderValueSaved : WebhookText.HeaderValue);
        var remove = new Button { Content = WebhookText.RemoveHeader };
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.4, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(value, 1);
        Grid.SetColumn(remove, 2);
        grid.Children.Add(name);
        grid.Children.Add(value);
        grid.Children.Add(remove);
        var panel = new StackPanel();
        panel.Children.Add(grid);
        if (header.Saved)
            panel.Children.Add(new TextBlock
            {
                Text = WebhookText.HeaderValueSaved,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, -2, 0, 8),
                Foreground = (System.Windows.Media.Brush)FindResource("MutedBrush")
            });
        var row = new HeaderRow(header, name, value);
        remove.Click += (_, _) =>
        {
            headerRows.Remove(row);
            HeaderRows.Children.Remove(panel);
        };
        headerRows.Add(row);
        HeaderRows.Children.Add(panel);
    }

    private void AddClick(object sender, RoutedEventArgs e)
    {
        Commit();
        var draft = new Draft(Guid.NewGuid());
        drafts.Add(draft);
        Rules.SelectedItem = draft;
    }

    private void RemoveClick(object sender, RoutedEventArgs e)
    {
        if (Rules.SelectedItem is not Draft draft)
            return;
        int index = drafts.IndexOf(draft);
        shown = null;
        drafts.Remove(draft);
        Rules.SelectedItem = drafts.Count == 0 ? null : drafts[Math.Min(index, drafts.Count - 1)];
        if (Rules.SelectedItem is null)
            ShowForm();
    }

    private async void SaveClick(object sender, RoutedEventArgs e) => await SaveAsync(test: false);

    private async void TestClick(object sender, RoutedEventArgs e) => await SaveAsync(test: true);

    private async Task SaveAsync(bool test)
    {
        Commit();
        var selected = shown?.Id;
        if (test && selected is null)
        {
            Note.Text = WebhookText.SelectFirst;
            return;
        }
        Editor.IsEnabled = false;
        var token = lifetime.Token;
        try
        {
            var edits = drafts.Select(d => new WebhookEdit(d.Id, d.Name, d.Enabled, d.Event, d.Method, d.Url, d.Body,
                [.. d.Headers.Select(h => new HeaderEdit(h.Name, h.NewValue))])).ToList();
            if (!await preferences.SaveAsync(edits, token))
            {
                Note.Text = WebhookText.InvalidInput;
                return;
            }
            Reload(selected);
            Note.Text = Strings.Saved;
            if (test && preferences.Current.FirstOrDefault(w => w.Id == selected) is { } stored)
            {
                var result = await service.TestAsync(stored, token);
                Note.Text = result.Delivered
                    ? string.Format(WebhookText.TestOk, result.Status)
                    : string.Format(WebhookText.TestFailed, result.Status is { } code ? $"HTTP {code}" : result.Error);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception) { Note.Text = Strings.SaveError; }
        finally { Editor.IsEnabled = true; }
    }

    protected override void OnClosed(EventArgs e)
    {
        foreach (var row in headerRows)
            row.Value.Clear();
        lifetime.Cancel();
        lifetime.Dispose();
        base.OnClosed(e);
    }
}
