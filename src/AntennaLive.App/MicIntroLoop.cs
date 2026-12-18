using System.ComponentModel;
using AntennaLive.Audio;

namespace AntennaLive.App;

/// <summary>
/// Relaie le voyant micro (X32-04) à la boucle d'intro des lecteurs (MED-09), sur le thread réseau, sans passer par
/// l'interface. Seul un micro vu ouvert fait boucler : inconnu ou X32 absente, le titre continue.
/// </summary>
internal sealed class MicIntroLoop : IDisposable
{
    private readonly MicOnAir mic;
    private readonly StudioPlayers players;

    public MicIntroLoop(MicOnAir mic, StudioPlayers players)
    {
        this.mic = mic;
        this.players = players;
        mic.PropertyChanged += Changed;
        Update();
    }

    private void Changed(object? sender, PropertyChangedEventArgs e)
    {
        if (string.IsNullOrEmpty(e.PropertyName))
            Update();
    }

    private void Update() => players.MicOpen = mic.State == MicState.Open;

    public void Dispose()
    {
        mic.PropertyChanged -= Changed;
        players.MicOpen = false;
    }
}
