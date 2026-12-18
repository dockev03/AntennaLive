using System.Collections.Concurrent;
using AntennaLive.Audio;
using AntennaLive.Integrations.X32;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AntennaLive.App;

/// <summary>Ce que la montée du fader d'un lecteur du conducteur peut lancer, préparé d'avance par la fenêtre.</summary>
internal sealed record DeckFaderPlan(RundownLaunch? Launch, bool CanStartPrepared, bool CanPlayLoaded);

internal enum DeckFaderAction { Launched, StartedPrepared, Resumed, Played, Stopped }

/// <summary>Action déjà envoyée au moteur, que la fenêtre doit prendre en compte (armement de la suite, affichage).</summary>
internal readonly record struct DeckFaderEvent(PlayerId Deck, DeckFaderAction Action, RundownAudio? Audio = null);

/// <summary>Tranche affichée sur un lecteur. <see cref="IsLow"/> : fader baissé, le lecteur est inaudible.</summary>
public readonly record struct FaderLabel(string Text, bool IsLow);

/// <summary>
/// Fader start (X32-02, CAR-04) : un geste sur la console commande le moteur depuis le thread réseau, sans passer par l'UI.
/// Une commande impossible au moment du geste est abandonnée : rien ne part plus tard par surprise.
/// </summary>
public sealed class FaderStartService(X32Channels channels, X32Preferences preferences, IX32Console console,
    StudioPlayers players, StudioOutput output, ILogger<FaderStartService> logger) : IHostedService
{
    private readonly DeckFaderPlan?[] plans = new DeckFaderPlan?[2];
    private readonly ConcurrentQueue<DeckFaderEvent> events = new();

    public Task StartAsync(CancellationToken cancellationToken)
    {
        channels.FaderMoved += Move;
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        channels.FaderMoved -= Move;
        return Task.CompletedTask;
    }

    /// <summary>Sans plan, la montée du fader de ce lecteur ne lance rien.</summary>
    internal void SetPlan(PlayerId deck, DeckFaderPlan plan) => Volatile.Write(ref plans[(int)deck], plan);

    internal DeckFaderPlan? PlanOf(PlayerId deck) => Volatile.Read(ref plans[(int)deck]);

    internal void ClearPlans()
    {
        for (int i = 0; i < plans.Length; i++)
            Volatile.Write(ref plans[i], null);
        events.Clear();
    }

    internal bool TryTakeEvent(out DeckFaderEvent taken) => events.TryDequeue(out taken);

    public FaderLabel Describe(PlayerId player)
    {
        var status = console.State.Status;
        if (status == X32Status.Disabled || preferences.Channels[player] is not { } channel)
            return new("", false);
        if (status != X32Status.Connected)
            return new(string.Format(X32Text.FaderOffline, channel), false);
        if (!preferences.FaderStart)
            return new(string.Format(X32Text.FaderStartOff, channel), false);
        if (channels.IgnoredFor(channel) is { } odd)
            return new(string.Format(X32Text.FaderIgnored, channel, odd), false);
        return channels.IsRaised(channel) switch
        {
            true => new(string.Format(X32Text.FaderRaised, channel), false),
            false => new(string.Format(X32Text.FaderLow, channel), true),
            _ => new(string.Format(X32Text.FaderUnknown, channel), false)
        };
    }

    private void Move(int channel, bool raised)
    {
        if (!preferences.FaderStart || preferences.Channels.PlayerOf(channel) is not { } player ||
            channels.IgnoredFor(channel) is not null)
            return;
        // Sans sortie, une commande partirait au retour de la carte.
        bool sent = output.IsAudible(player) && (player <= PlayerId.DeckB ? MoveDeck(player, raised) : MoveCartridge(player, raised));
        // Après la commande, et sur un autre thread : l'écriture du journal ne doit pas retarder le geste suivant.
        ThreadPool.QueueUserWorkItem(_ => logger.LogInformation("Fader start : tranche {Channel}, {Player}, {Move}, {Result}",
            channel, player, raised ? "levé" : "baissé", sent ? "commande envoyée" : "sans effet"));
    }

    // Le moteur ignore lui-même Lecture sur une cartouche vide ou déjà en lecture, et Pause sur une cartouche arrêtée.
    private bool MoveCartridge(PlayerId id, bool raised)
    {
        var player = players[id];
        return raised ? player.CanStartMedia(player.Snapshot.Display?.MediaId) && player.TryPlay() : player.TryPause();
    }

    private bool MoveDeck(PlayerId deck, bool raised)
    {
        var player = players[deck];
        var state = player.Snapshot.State;
        bool playing = state is PlayerState.Playing or PlayerState.Ending;
        if (!raised)
            return playing && Send(player.TryStop(), new(deck, DeckFaderAction.Stopped));
        if (playing || PlanOf(deck) is not { } plan)
            return false;
        if (state == PlayerState.Paused)
            return player.CanStartMedia(player.Snapshot.Display?.MediaId) && Send(player.TryPlay(), new(deck, DeckFaderAction.Resumed));
        if (plan.Launch is { } launch)
        {
            if (!players.CanStartMedia(launch.Next.TrackDisplay?.MediaId))
                return false;
            // Annoncé avant le départ : la fenêtre sait alors, en l'observant, qu'il vient du fader.
            events.Enqueue(new(deck, DeckFaderAction.Launched, launch.Next));
            players.StartRundownNow(launch);
            return true;
        }
        if (plan.CanStartPrepared)
            return Send(player.TryStartNext(), new(deck, DeckFaderAction.StartedPrepared));
        // Un titre arrivé au bout (Played) n'est jamais rejoué par le fader.
        return plan.CanPlayLoaded && state == PlayerState.Loaded && player.CanStartMedia(player.Snapshot.Display?.MediaId) && Send(player.TryPlay(), new(deck, DeckFaderAction.Played));
    }

    private bool Send(bool accepted, DeckFaderEvent sent)
    {
        if (accepted)
            events.Enqueue(sent);
        return accepted;
    }
}
