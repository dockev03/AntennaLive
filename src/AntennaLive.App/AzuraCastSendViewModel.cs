using System.Collections.ObjectModel;
using System.Globalization;
using AntennaLive.Core;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AntennaLive.App;

/// <summary>Un titre de la fenêtre d'envoi et son sort.</summary>
public sealed class AzuraCastSendRow(long id, string title, string artist) : ObservableObject
{
    public long Id { get; } = id;
    public string Title { get; } = title;
    public string Artist { get; } = artist;
    public string StateText { get; internal set => SetProperty(ref field, value); } = AzuraCastSendText.Waiting;
}

/// <summary>Fenêtre d'envoi vers AzuraCast (AZC-10) : envoi manuel, refusé en direct.</summary>
internal sealed class AzuraCastSendViewModel : ObservableObject
{
    private readonly AzuraCastLibrarySync sync;
    private readonly AzuraCastLibraryPreferences preferences;
    private readonly StudioAir air;
    private readonly SynchronizationContext? context = SynchronizationContext.Current;
    private CancellationTokenSource? closing = new();
    private bool sending;

    public AzuraCastSendViewModel(AzuraCastLibrarySync sync, AzuraCastLibraryPreferences preferences, StudioAir air)
    {
        this.sync = sync;
        this.preferences = preferences;
        this.air = air;
        air.Changed += OnAirChanged;
        Refresh();
    }

    public ObservableCollection<AzuraCastSendRow> Rows { get; } = [];
    public string Intro => string.Format(CultureInfo.CurrentCulture, AzuraCastSendText.Intro,
        preferences.Current.UploadFolderOrDefault);
    public string Message { get; private set => SetProperty(ref field, value); } = "";
    public bool CanSend { get; private set => SetProperty(ref field, value); }

    public void Load(IReadOnlyList<MediaItem> items)
    {
        Rows.Clear();
        foreach (var item in items)
            Rows.Add(new AzuraCastSendRow(item.Id, item.Title, item.Artist ?? ""));
        Refresh();
    }

    public async Task SendAsync()
    {
        if (closing is not { } source || sending || Rows.Count == 0)
            return;
        sending = true;
        Message = "";
        Refresh();
        try
        {
            var report = await sync.SendAsync([.. Rows.Select(row => row.Id)], OnProgress, source.Token);
            foreach (var row in Rows)
                if (report.Results.TryGetValue(row.Id, out var state))
                    row.StateText = TextOf(state);
            int done = report.Results.Values.Count(state =>
                state is AzuraCastSendState.Sent or AzuraCastSendState.Linked or AzuraCastSendState.AlreadyThere);
            string summary = string.Format(CultureInfo.CurrentCulture, AzuraCastSendText.Summary, done, report.Results.Count);
            string cause = report.Status switch
            {
                LibrarySyncStatus.Done => "",
                LibrarySyncStatus.Unauthorized => AzuraCastSendText.NoKey,
                LibrarySyncStatus.Unreachable => AzuraCastSendText.ServerError,
                _ => AzuraCastLibraryViewModel.TextOf(report.Status)
            };
            Message = cause.Length == 0 ? summary : summary + " " + cause;
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            sending = false;
            Refresh();
        }
    }

    public void Close()
    {
        air.Changed -= OnAirChanged;
        Interlocked.Exchange(ref closing, null)?.Cancel();
    }

    internal static string TextOf(AzuraCastSendState state) => AzuraCastSendText.Get(state.ToString());

    private void OnProgress(long id, AzuraCastSendState state) => Post(() =>
    {
        if (Rows.FirstOrDefault(row => row.Id == id) is { } row)
            row.StateText = TextOf(state);
    });

    private void OnAirChanged() => Post(Refresh);

    private void Refresh()
    {
        CanSend = !sending && !air.IsOnAir && Rows.Count > 0;
        if (air.IsOnAir && !sending)
            Message = AzuraCastLibraryText.OnAir;
    }

    private void Post(Action action)
    {
        if (context is null)
            action();
        else
            context.Post(_ => action(), null);
    }
}
