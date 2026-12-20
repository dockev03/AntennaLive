using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AntennaLive.App;

/// <summary>Bandeau « RÉPÉTITION » partagé par les trois écrans (CON-26, ADR-66) et sa sortie.</summary>
public sealed class RehearsalState : ObservableObject
{
    public RehearsalState() => EndCommand = new RelayCommand(() => EndRequested?.Invoke());

    public bool IsActive { get; internal set => SetProperty(ref field, value); }

    public string Text { get; internal set => SetProperty(ref field, value); } = "";

    public IRelayCommand EndCommand { get; }

    /// <summary>Demande de fin de répétition ; le conducteur de la fenêtre principale l'exécute.</summary>
    internal Action? EndRequested { get; set; }
}
