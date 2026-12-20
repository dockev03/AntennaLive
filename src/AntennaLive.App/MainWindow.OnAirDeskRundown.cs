using System.Windows;
using AntennaLive.Integrations.OnAirDesk;
using Microsoft.Win32;
using Serilog;

namespace AntennaLive.App;

public partial class MainWindow
{
    private IOnAirDeskRundownTransport? onAirDeskRundown;
    private bool importingOnAirDesk;
    private bool linkingRundownMedia;

    internal void InitializeOnAirDeskRundown(IOnAirDeskRundownTransport transport, OnAirDeskPlaySync plays)
    {
        onAirDeskRundown = transport;
        if (integrationPreferences is { } preferences)
        {
            preferences.Changed += SettingsChanged;
            Closed += (_, _) => preferences.Changed -= SettingsChanged;
        }
        plays.StatusChanged += PlayStatusChanged;
        Closed += (_, _) => plays.StatusChanged -= PlayStatusChanged;
        RefreshOnAirDeskImport();
        RefreshPlayStatus();

        void SettingsChanged() => Dispatcher.InvokeAsync(() =>
        {
            RefreshOnAirDeskImport();
            RefreshPlayStatus();
        });
        void PlayStatusChanged() => Dispatcher.InvokeAsync(RefreshPlayStatus);
        void RefreshPlayStatus() => OnAirDeskPlayStatus.Text = integrationPreferences?.Current.OnAirDeskEnabled != true ? ""
            : plays.HasRejection ? RundownText.OnAirDeskPlayRejected : plays.IsRetrying ? RundownText.OnAirDeskPlayPending : "";
    }

    private void RefreshOnAirDeskImport() => ImportOnAirDesk.IsEnabled =
        !importingOnAirDesk && rundownStore is not null && integrationPreferences?.Current.OnAirDeskEnabled == true;

    private async void ImportOnAirDeskClick(object sender, RoutedEventArgs e)
    {
        if (importingOnAirDesk || onAirDeskRundown is not { } transport || rundownStore is not { } store ||
            integrationPreferences is not { } preferences ||
            preferences.Current is not { OnAirDeskEnabled: true, Endpoint: { } endpoint } settings)
            return;

        var previouslyOpen = openRundown?.Id;
        importingOnAirDesk = true;
        RefreshOnAirDeskImport();
        OnAirDeskImportStatus.Text = RundownText.OnAirDeskImporting;
        try
        {
            OnAirDeskRundown? rundown;
            using (var attempt = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token))
            {
                attempt.CancelAfter(TimeSpan.FromSeconds(10));
                rundown = await transport.ReadRundownAsync(endpoint, preferences.ReadToken(settings), attempt.Token);
            }
            if (!ReferenceEquals(settings, preferences.Current))
            {
                OnAirDeskImportStatus.Text = RundownText.OnAirDeskImportFailed;
                return;
            }
            if (rundown is null)
            {
                OnAirDeskImportStatus.Text = RundownText.OnAirDeskNoRundown;
                return;
            }
            var imported = await store.ImportOnAirDeskAsync(rundown, endpoint.GetLeftPart(UriPartial.Authority), lifetime.Token);
            bool opened = previouslyOpen == openRundown?.Id && await OpenRundownAsync(imported.Info.Id);
            OnAirDeskImportStatus.Text = imported.Missing > 0
                ? string.Format(opened ? RundownText.ImportedWithMissing : RundownText.OnAirDeskSavedWithMissing, imported.Missing)
                : opened ? RundownText.OnAirDeskOpened : RundownText.Imported;
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception error)
        {
            Log.Warning("Import du conducteur OnAir-Desk : {ErrorType}", error.GetType().Name);
            OnAirDeskImportStatus.Text = RundownText.OnAirDeskImportFailed;
        }
        finally
        {
            importingOnAirDesk = false;
            RefreshOnAirDeskImport();
        }
    }

    private async void LinkRundownMediaClick(object sender, RoutedEventArgs e)
    {
        if (linkingRundownMedia || rundownStore is not { } store || RundownList.SelectedItem is not RundownRow
            { IsMissing: true, IsPlayed: false, Display.OnAirDesk: not null } row)
            return;
        var dialog = new OpenFileDialog { Filter = Strings.Filter };
        if (dialog.ShowDialog(this) != true)
            return;

        linkingRundownMedia = true;
        RefreshRundownActions();
        try
        {
            var media = await store.ResolveMediaRowAsync(dialog.FileName, lifetime.Token);
            ObserveRundownStarts();
            int index = rundownRows.IndexOf(row);
            if (openingRundown || index < rundownNext || row.HasStarted)
                return;
            if (media is null)
            {
                OnAirDeskImportStatus.Text = RundownText.OnAirDeskLinkFailed;
                return;
            }

            var linked = RundownRow.Restore(row.ToItem() with { SourcePath = media.Track.Path }, media);
            RecordRundownUndo();
            BeginRundownEdit(index);
            rundownRows[index] = linked;
            FinishRundownEdit(linked);
            OnAirDeskImportStatus.Text = "";
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception error)
        {
            Log.Warning("Rattachement d’un média de conducteur : {ErrorType}", error.GetType().Name);
            OnAirDeskImportStatus.Text = RundownText.OnAirDeskLinkFailed;
        }
        finally
        {
            linkingRundownMedia = false;
            RefreshRundownActions();
        }
    }
}
