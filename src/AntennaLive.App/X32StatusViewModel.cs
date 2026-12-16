using AntennaLive.Integrations.X32;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AntennaLive.App;

/// <summary>Voyant X32 (X32-01), partagé par les fenêtres. L'état est donné par le texte, la couleur ne fait que le renforcer.</summary>
public sealed class X32StatusViewModel : ObservableObject
{
    private readonly IX32Console console;

    public X32StatusViewModel(IX32Console console)
    {
        this.console = console;
        console.StateChanged += () => OnPropertyChanged(string.Empty); // WPF ramène ces notifications sur son thread.
    }

    public X32Status Status => console.State.Status;

    public string Text => Status switch
    {
        X32Status.Searching => X32Text.Searching,
        X32Status.Connected => X32Text.Connected,
        X32Status.Offline => X32Text.Offline,
        _ => X32Text.Disabled
    };

    public string Detail
    {
        get
        {
            var state = console.State;
            return state switch
            {
                { Status: X32Status.Connected, EndPoint: { } found } =>
                    string.Format(X32Text.ConnectedDetail, state.Model, found.Address, state.Firmware),
                { Status: X32Status.Disabled } => X32Text.DisabledDetail,
                { EndPoint: { } expected } => string.Format(X32Text.ExpectedDetail, expected.Address),
                _ => X32Text.SearchDetail
            };
        }
    }
}
