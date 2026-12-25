using System.Globalization;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;

namespace AntennaLive.App;

/// <summary>Une alerte du bandeau (POR-13).</summary>
public sealed record PortalNoticeLine(string Text, ICommand Seen);

/// <summary>
/// Partie portail du bandeau commun : alertes de dernière minute (POR-13) et marqueurs (POR-15). Aucune fenêtre modale,
/// aucun son, rien vers le conducteur.
/// </summary>
public sealed class PortalNotices : ObservableObject
{
    private PortalInboxService? inbox;
    private PortalMarkers? markers;
    private MarkerDraft? draft;

    public PortalNotices()
    {
        MarkCommand = new RelayCommand(Mark);
        ValidateCommand = new AsyncRelayCommand(() => FinishAsync(Label));
        AbandonCommand = new AsyncRelayCommand(() => FinishAsync(null));
    }

    public IReadOnlyList<PortalNoticeLine> Alerts { get; private set => SetProperty(ref field, value); } = [];
    /// <summary>Antenne prise et portail associé, hors répétition.</summary>
    public bool CanMark { get; private set => SetProperty(ref field, value); }
    public bool IsNaming { get; private set => SetProperty(ref field, value); }
    public string Label { get; set => SetProperty(ref field, value); } = "";
    /// <summary>État de l'antenne à connaître : écrans pas encore confiés, antenne reprise ou bientôt rendue (POR-16).</summary>
    public string Air
    {
        get;
        internal set
        {
            if (SetProperty(ref field, value))
                OnPropertyChanged(nameof(IsVisible));
        }
    } = "";
    public string Error { get; private set => SetProperty(ref field, value); } = "";
    /// <summary>Vrai s'il y a quelque chose à montrer sous le bandeau.</summary>
    public bool IsVisible => Alerts.Count > 0 || IsNaming || Air.Length > 0 || Error.Length > 0;

    public ICommand MarkCommand { get; }
    public ICommand ValidateCommand { get; }
    public ICommand AbandonCommand { get; }

    internal void Attach(PortalInboxService service, PortalMarkers store)
    {
        inbox = service;
        markers = store;
    }

    internal void SetState(bool paired, bool live)
    {
        CanMark = paired && live && markers is not null;
        inbox?.SetLive(live);
    }

    internal void Refresh()
    {
        Alerts = [.. (inbox?.Alerts ?? []).Select(alert => new PortalNoticeLine(
            PortalText.Alert(alert.Change, alert.Label, alert.DueAt.ToLocalTime()),
            new AsyncRelayCommand(() => SeenAsync(alert.Id))))];
        OnPropertyChanged(nameof(IsVisible));
    }

    /// <summary>Clic ou raccourci. Un second marqueur valide le libellé du précédent.</summary>
    internal void Mark()
    {
        if (!CanMark || markers is null)
            return;
        var next = markers.Place();
        if (next is null)
            return;
        if (draft is not null)
            _ = ReleaseAsync(draft, Label);
        draft = next;
        Label = "";
        Error = "";
        IsNaming = true;
        OnPropertyChanged(nameof(IsVisible));
    }

    internal async Task FinishAsync(string? label)
    {
        if (draft is not { } current)
            return;
        draft = null;
        IsNaming = false;
        Label = "";
        OnPropertyChanged(nameof(IsVisible));
        await ReleaseAsync(current, label);
    }

    private async Task ReleaseAsync(MarkerDraft marker, string? label)
    {
        try
        {
            await markers!.ReleaseAsync(marker, label, CancellationToken.None);
        }
        catch (Exception error)
        {
            Log.Warning("Portail : marqueur non enregistré ({ErrorType})", error.GetType().Name);
            Error = string.Format(CultureInfo.CurrentCulture, PortalText.MarkerFailed, marker.At.ToLocalTime());
            OnPropertyChanged(nameof(IsVisible));
        }
    }

    private async Task SeenAsync(Guid message)
    {
        try
        {
            await inbox!.MarkSeenAsync(message, CancellationToken.None);
        }
        catch (Exception error)
        {
            // Le « Vu » part quand même : seul son souvenir après un redémarrage est perdu.
            Log.Warning("Portail : « Vu » non enregistré ({ErrorType})", error.GetType().Name);
        }
    }
}
