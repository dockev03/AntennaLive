using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using AntennaLive.Core;
using AntennaLive.Data;
using Microsoft.Win32;

namespace AntennaLive.App;

public partial class AsRunWindow : Window
{
    private readonly AsRunRepository repository;
    private readonly IncidentNoteRepository? incidents;
    private readonly CancellationTokenSource lifetime = new();
    private AsRunEntry[] entries = [];
    private StatisticsPlay[] statistics = [];
    private bool fillingFilters;

    /// <summary>Choix d'un filtre des statistiques ; <paramref name="Id"/> nul pour « toutes les diffusions ».</summary>
    internal sealed record FilterChoice(long? Id, string Name);

    internal AsRunWindow(AsRunRepository repository, IClock clock, IncidentNoteRepository? incidents = null)
    {
        InitializeComponent();
        this.repository = repository;
        this.incidents = incidents;
        FromDate.SelectedDate = ThroughDate.SelectedDate = clock.Now.Date;
        FromDate.SelectedDateChanged += (_, _) => ExportButton.IsEnabled = false;
        ThroughDate.SelectedDateChanged += (_, _) => ExportButton.IsEnabled = false;
        Loaded += async (_, _) => await RefreshAsync();
        Closed += (_, _) =>
        {
            lifetime.Cancel();
            lifetime.Dispose();
        };
    }

    private async void RefreshClick(object sender, RoutedEventArgs e) => await RefreshAsync();

    private async Task RefreshAsync()
    {
        ExportButton.IsEnabled = false;
        Entries.ItemsSource = null;
        statistics = [];
        ShowStatistics();
        if (FromDate.SelectedDate is not { } from || ThroughDate.SelectedDate is not { } through ||
            from > through || through.Date == DateTime.MaxValue.Date)
        {
            Status.Text = AsRunText.InvalidDates;
            return;
        }

        Filters.IsEnabled = false;
        Status.Text = "";
        try
        {
            var start = new DateTimeOffset(from);
            var end = new DateTimeOffset(through.AddDays(1));
            var plays = await repository.ReadAsync(start, end, lifetime.Token);
            entries = incidents is null ? plays : Merge(plays, await incidents.ReadAsync(start, end, lifetime.Token));
            Entries.ItemsSource = entries;
            Status.Text = string.Format(CultureInfo.CurrentCulture, AsRunText.Total, plays.Length);
            ExportButton.IsEnabled = true;
            statistics = await repository.ReadStatisticsAsync(start, end, lifetime.Token);
            FillFilters(await repository.RootCategoriesAsync(lifetime.Token));
            ShowStatistics();
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception)
        {
            Status.Text = AsRunText.ReadError;
        }
        finally
        {
            Filters.IsEnabled = true;
        }
    }

    // Les choix sont conservés d'une période à l'autre ; à l'ouverture, la catégorie Musiques est proposée.
    private void FillFilters(StatisticsCategory[] categories)
    {
        var category = CategoryFilter.SelectedItem as FilterChoice;
        var show = ShowFilter.SelectedItem as FilterChoice;
        FilterChoice[] choices = [.. categories.Select(item => new FilterChoice(item.Id, item.Name))];
        FilterChoice[] shows = [new(null, AsRunText.AllPlays), .. statistics
            .Where(play => play.RundownId is not null && play.RundownName is not null)
            .DistinctBy(play => play.RundownId)
            .Select(play => new FilterChoice(play.RundownId, play.RundownName!))];

        fillingFilters = true;
        CategoryFilter.ItemsSource = choices;
        CategoryFilter.SelectedItem = choices.FirstOrDefault(choice => choice.Id == category?.Id)
            ?? choices.FirstOrDefault(choice => string.Equals(choice.Name, "Musiques", StringComparison.OrdinalIgnoreCase))
            ?? choices.FirstOrDefault();
        ShowFilter.ItemsSource = shows;
        ShowFilter.SelectedItem = shows.FirstOrDefault(choice => choice.Id == show?.Id) ?? shows[0];
        fillingFilters = false;
    }

    private void StatisticsFilterChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!fillingFilters)
            ShowStatistics();
    }

    private void ShowStatistics()
    {
        long? category = (CategoryFilter.SelectedItem as FilterChoice)?.Id;
        long? show = (ShowFilter.SelectedItem as FilterChoice)?.Id;
        var report = PlayStatistics.Compute([.. statistics
            .Where(play => play.CategoryId == category && category is not null)
            .Where(play => show is null || play.RundownId == show)
            .Select(play => new PlayedTrack(play.Title, play.Artist, play.French))]);
        TopTitles.ItemsSource = report.Titles;
        TopArtists.ItemsSource = report.Artists;
        FrenchShare.Text = report.Total == 0 ? AsRunText.NoPlay
            : string.Format(CultureInfo.CurrentCulture, AsRunText.FrenchShare, report.French, report.Total, report.FrenchPercent);
    }

    /// <summary>Intercale la main courante (ANI-11) à son heure : texte en titre, profil en artiste.</summary>
    internal static AsRunEntry[] Merge(AsRunEntry[] plays, IncidentNote[] notes) =>
        [.. plays.Concat(notes.Select(note => new AsRunEntry($"incident-{note.Id}", note.RecordedUtcTicks, IncidentSource,
                null, note.RundownId, null, note.Text, note.Author)))
            .OrderBy(entry => entry.StartedUtcTicks)];

    internal const string IncidentSource = "Incident";

    private async void ExportClick(object sender, RoutedEventArgs e)
    {
        var save = new SaveFileDialog { Filter = AsRunText.CsvFilter, DefaultExt = ".csv", FileName = "as-run.csv" };
        if (save.ShowDialog(this) != true)
            return;

        Filters.IsEnabled = false;
        try
        {
            await AsRunCsv.SaveAsync(save.FileName, entries, lifetime.Token);
            Status.Text = AsRunText.Exported;
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status.Text = AsRunText.ExportError;
        }
        finally
        {
            Filters.IsEnabled = true;
        }
    }
}
