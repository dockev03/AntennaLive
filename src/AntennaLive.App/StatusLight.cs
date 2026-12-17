using CommunityToolkit.Mvvm.ComponentModel;

namespace AntennaLive.App;

public enum LightState { Off, Ok, Warning, Error }

/// <summary>
/// Voyant d'état du bandeau. L'état est toujours donné par le texte : la couleur ne fait que le renforcer.
/// Peut être mis à jour depuis n'importe quel thread : WPF ramène les notifications sur le sien.
/// </summary>
public sealed class StatusLight(string id, string label) : ObservableObject
{
    private LightState state;
    private string stateText = "";
    private string detail = "";

    public string Id { get; } = id;
    public string Label { get; } = label;
    public LightState State => state;
    public string StateText => stateText;
    public string Detail => detail;
    public string Text => stateText.Length == 0 ? Label : $"{Label} {stateText}";

    public void Set(LightState newState, string newStateText, string newDetail = "")
    {
        SetProperty(ref state, newState, nameof(State));
        SetProperty(ref stateText, newStateText, nameof(StateText));
        SetProperty(ref detail, newDetail, nameof(Detail));
        OnPropertyChanged(nameof(Text));
    }
}
