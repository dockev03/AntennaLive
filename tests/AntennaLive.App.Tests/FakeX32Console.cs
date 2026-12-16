using System.Net;
using AntennaLive.Integrations.X32;

namespace AntennaLive.App.Tests;

/// <summary>Console sans réseau : note les liaisons demandées, l'état est posé par le test.</summary>
internal sealed class FakeX32Console : IX32Console
{
    private readonly Lock gate = new();
    private readonly List<string> runs = [];

    public X32ConsoleState State { get; private set; } = new(X32Status.Disabled);
    public event Action? StateChanged;
    public event Action? Synchronizing;
    public event Action<X32ChannelValue>? ValueReceived;

    /// <summary>Nombre de prochaines liaisons qui échouent aussitôt.</summary>
    public int Failures { get; set; }

    public string[] Runs { get { lock (gate) return [.. runs]; } }

    public void Set(X32ConsoleState state)
    {
        State = state;
        StateChanged?.Invoke();
    }

    /// <summary>Connexion suivie de la lecture des 32 tranches, comme la vraie console. Non liées, OFF et baissées par défaut.</summary>
    public void Connect(int[]? raised = null, int[]? on = null)
    {
        Synchronizing?.Invoke();
        Set(new X32ConsoleState(X32Status.Connected));
        for (int channel = 1; channel <= X32ChannelValue.ChannelCount; channel++)
        {
            Fader(channel, raised?.Contains(channel) == true ? .75f : 0);
            Send(X32Parameter.On, channel, on?.Contains(channel) == true ? 1 : 0);
        }
    }

    public void Fader(int channel, float level) => Send(X32Parameter.Fader, channel, level);

    public void Send(X32Parameter parameter, int channel, float level) =>
        ValueReceived?.Invoke(new X32ChannelValue(parameter, channel, level));

    public async Task RunAsync(IPAddress? address, CancellationToken token)
    {
        lock (gate)
            runs.Add(address?.ToString() ?? "recherche");
        if (Failures-- > 0)
            throw new InvalidOperationException();
        await Task.Delay(Timeout.InfiniteTimeSpan, token);
    }
}
