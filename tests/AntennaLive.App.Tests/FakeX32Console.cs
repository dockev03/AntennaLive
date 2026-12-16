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

    /// <summary>Nombre de prochaines liaisons qui échouent aussitôt.</summary>
    public int Failures { get; set; }

    public string[] Runs { get { lock (gate) return [.. runs]; } }

    public void Set(X32ConsoleState state)
    {
        State = state;
        StateChanged?.Invoke();
    }

    public async Task RunAsync(IPAddress? address, CancellationToken token)
    {
        lock (gate)
            runs.Add(address?.ToString() ?? "recherche");
        if (Failures-- > 0)
            throw new InvalidOperationException();
        await Task.Delay(Timeout.InfiniteTimeSpan, token);
    }
}
