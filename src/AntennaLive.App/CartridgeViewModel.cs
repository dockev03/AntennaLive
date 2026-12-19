using System.Collections.ObjectModel;
using System.Diagnostics;
using AntennaLive.Audio;
using AntennaLive.Core;
using AntennaLive.Data;
using AntennaLive.Library;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AntennaLive.App;

/// <summary>
/// Cartoucheur (CAR-01 à CAR-03) : une cartouche = un lecteur dédié, sa propre paire USB, un fichier chargé à
/// l'avance (état Loaded) puis Lecture, Pause, Reprise, Éjection. Le lecteur n'est touché que par ses commandes publiques.
/// </summary>
public sealed class CartridgeViewModel(CartridgeRepository cartridges, StudioPlayers players, Func<bool> canPlay,
    CartridgePreferences preferences, Func<PlayerId, FaderLabel>? describeFader = null, Func<bool>? isMixed = null,
    TimeProvider? time = null) : ObservableObject
{
    private readonly CancellationTokenSource lifetime = new();
    private readonly List<CartridgeSlot> assignments = [];
    private readonly HashSet<int> assigning = [];

    public ObservableCollection<CartridgeSlotViewModel> Slots { get; } = [];

    public int Count { get; private set => SetProperty(ref field, value); } = CartridgePreferences.DefaultCount;
    public int Columns { get; private set => SetProperty(ref field, value); } = 3;
    public int Rows { get; private set => SetProperty(ref field, value); } = 2;
    public string Header { get; private set => SetProperty(ref field, value); } = "";
    public string Status { get; private set => SetProperty(ref field, value); } = "";
    public bool IsOnline { get; private set => SetProperty(ref field, value); } = true;

    /// <summary>Alertes de fin (CAR-05) : seuils réglables et clignotement du rouge, réglage local du cartoucheur.</summary>
    internal CartridgeAlertSettings Alerts
    {
        get;
        private set
        {
            if (!SetProperty(ref field, value))
                return;
            OnPropertyChanged(nameof(AlertOrangeSeconds));
            OnPropertyChanged(nameof(AlertRedSeconds));
            OnPropertyChanged(nameof(AlertBlink));
        }
    } = CartridgeAlertSettings.Default;

    public int AlertOrangeSeconds => Alerts.OrangeSeconds;
    public int AlertRedSeconds => Alerts.RedSeconds;
    public bool AlertBlink => Alerts.Blink;

    /// <summary>Durée du dernier appui sur Lecture jusqu'à la commande envoyée au moteur, pour la mesure au studio.</summary>
    public TimeSpan LastStartLatency { get; private set => SetProperty(ref field, value); }

    public void Close() => lifetime.Cancel();

    private Player PlayerOf(CartridgeSlotViewModel slot) => players[slot.Player];

    public Task LoadAsync() => GuardAsync(async token =>
    {
        await preferences.LoadAsync(token);
        if (!await preferences.LoadAlertsAsync(token))
            Status = CartridgeText.AlertsLoadError;
        Alerts = preferences.Alerts;
        assignments.Clear();
        assignments.AddRange(await cartridges.ListAsync(token));
        Slots.Clear();
        SetCount(preferences.Count);
        Refresh();
    }, CartridgeText.LoadError);

    /// <summary>Ajoute ou retire des cartouches affichées sans toucher à celles qui restent.</summary>
    private void SetCount(int count)
    {
        while (Slots.Count > count)
            Slots.RemoveAt(Slots.Count - 1);
        while (Slots.Count < count)
        {
            var slot = new CartridgeSlotViewModel(Slots.Count + 1) { Alerts = Alerts };
            slot.Assign(assignments.FirstOrDefault(a => a.Slot == slot.Number));
            Slots.Add(slot);
        }
        Count = count;
        Columns = count <= 4 ? 2 : 3;
        Rows = (count + Columns - 1) / Columns;
        Header = string.Format(CartridgeText.Header, count);
    }

    /// <summary>Lecture/Pause : démarre, met en pause ou reprend selon l'état. Une cartouche finie est déjà revenue à PRÊT.</summary>
    public void PlayPause(CartridgeSlotViewModel slot)
    {
        if (slot.Slot is null)
            return;
        if (!canPlay())
        {
            Status = CartridgeText.Offline;
            return;
        }
        if (slot.State.Phase == CartridgePhase.Unavailable)
        {
            Status = slot.Failed ? string.Format(CartridgeText.FileError, slot.Number) : CartridgeText.Busy;
            return;
        }

        var player = PlayerOf(slot);
        if (!slot.State.IsOnAir && !player.CanStartMedia(slot.Slot.MediaId))
        {
            Status = LibraryText.OutsideValidity;
            return;
        }
        var watch = Stopwatch.StartNew();
        bool sent = slot.State.IsOnAir ? player.TryPause() : player.TryPlay();
        if (sent && !slot.State.IsOnAir)
        {
            LastStartLatency = watch.Elapsed;
            Debug.WriteLine($"Cartoucheur: démarrage en {LastStartLatency.TotalMilliseconds:F1} ms");
        }
        Status = sent ? "" : CartridgeText.Busy;
    }

    /// <summary>Glisser-déposer ou sélecteur (CAR-02). Refusé en lecture et en pause : il faut éjecter d'abord.</summary>
    public Task DropAsync(CartridgeSlotViewModel slot, long mediaId) =>
        DropAsync(slot, _ => Task.FromResult<long?>(mediaId));

    private Task DropAsync(CartridgeSlotViewModel slot, Func<CancellationToken, Task<long?>> resolve) => GuardAsync(async token =>
    {
        if (!CanAssign(slot) || !assigning.Add(slot.Number))
        {
            if (assigning.Contains(slot.Number))
                Status = CartridgeText.Busy;
            return;
        }
        try
        {
            if (await resolve(token) is long id && CanAssign(slot))
                await AssignAsync(slot, id, token);
        }
        finally { assigning.Remove(slot.Number); }
    }, CartridgeText.SaveError);

    internal async Task<bool> DropFileAsync(CartridgeSlotViewModel slot, string[] paths, ExplorerMediaDrop drop)
    {
        bool imported = false;
        await DropAsync(slot, async token =>
        {
            if (paths.Length != 1 || (await drop.ResolveAsync(paths, token)).FirstOrDefault() is not { } track)
            {
                Status = LibraryText.DropFileError;
                return null;
            }

            imported = true;
            return track.Id;
        });
        return imported;
    }

    private bool CanAssign(CartridgeSlotViewModel slot)
    {
        var player = PlayerOf(slot).Snapshot;
        if (slot.State.IsLocked || (slot.Display is not null && ReferenceEquals(slot.Display, player.Display) &&
            player.State is PlayerState.Playing or PlayerState.Ending or PlayerState.Paused))
        {
            Status = string.Format(CartridgeText.Locked, slot.Number);
            return false;
        }
        if (slot.Loading || !Slots.Contains(slot))
        {
            Status = CartridgeText.Busy;
            return false;
        }
        return true;
    }

    private async Task AssignAsync(CartridgeSlotViewModel slot, long mediaId, CancellationToken token)
    {
        await cartridges.AssignAsync(slot.Number, mediaId, token);
        var stored = (await cartridges.ListAsync(token)).FirstOrDefault(a => a.Slot == slot.Number);
        assignments.RemoveAll(a => a.Slot == slot.Number);
        if (stored is not null)
            assignments.Add(stored);
        slot.Assign(stored);
        Status = string.Format(CartridgeText.Assigned, slot.Title, slot.Number);
        if (canPlay())
            await LoadIntoPlayerAsync(slot, token);
        Refresh();
    }

    /// <summary>Éjecte une cartouche à l'arrêt, prête ou en pause. Une cartouche en lecture est refusée.</summary>
    public Task EjectAsync(CartridgeSlotViewModel slot) => GuardAsync(async token =>
    {
        if (slot.Slot is null)
            return;
        if (assigning.Contains(slot.Number))
        {
            Status = CartridgeText.Busy;
            return;
        }
        if (slot.State.IsOnAir)
        {
            Status = string.Format(CartridgeText.PlayingNoEject, slot.Number);
            return;
        }
        await cartridges.ClearAsync(slot.Number, token);
        assignments.RemoveAll(a => a.Slot == slot.Number);
        slot.Assign(null);
        await PlayerOf(slot).UnloadAsync();
        Status = string.Format(CartridgeText.Ejected, slot.Number);
        Refresh();
    }, CartridgeText.SaveError);

    public Task ApplyCountAsync(int count) => GuardAsync(async token =>
    {
        if (count is < CartridgePreferences.MinCount or > CartridgePreferences.MaxCount)
            throw new ArgumentOutOfRangeException(nameof(count));
        if (Slots.Skip(count).Any(slot => slot.State.IsLocked))
        {
            Status = CartridgeText.CountBlocked;
            return;
        }
        await preferences.SaveAsync(count, token);
        var removed = Slots.Skip(count).ToArray();
        SetCount(count);
        foreach (var slot in removed)
            await players[slot.Player].UnloadAsync();
        Refresh();
    }, CartridgeText.InvalidCount);

    /// <summary>Enregistre les seuils d'alerte de fin (orange &gt; rouge &gt; 0) et le clignotement du rouge (CAR-05).</summary>
    internal Task ApplyAlertsAsync(int orange, int red, bool blink) => GuardAsync(async token =>
    {
        var value = new CartridgeAlertSettings(orange, red, blink);
        if (!value.IsValid)
            throw new ArgumentOutOfRangeException(nameof(orange));
        await preferences.SaveAlertsAsync(value, token);
        Alerts = value;
        Refresh();
        Status = CartridgeText.AlertsSaved;
    }, CartridgeText.InvalidAlerts);

    internal void Relink(MediaItem track)
    {
        for (int i = 0; i < assignments.Count; i++)
        {
            var assignment = assignments[i];
            if (assignment.MediaId != track.Id)
                continue;
            var updated = assignment with { Path = track.Path, Duration = track.Duration, Loudness = track.Loudness };
            assignments[i] = updated;
            if (Slots.FirstOrDefault(slot => slot.Number == assignment.Slot) is { } slot)
                slot.PendingRelink = updated;
        }
        Refresh();
    }

    private async Task LoadIntoPlayerAsync(CartridgeSlotViewModel slot, CancellationToken token)
    {
        if (slot.Slot is not { } data)
            return;
        slot.PrepareDisplay();
        slot.Loading = true;
        try
        {
            await PlayerOf(slot).LoadAsync(data.Path, token, FadeSettings.None, slot.Display, data.Loudness);
            slot.Loaded = true;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception)
        {
            slot.Failed = true;
            Status = string.Format(CartridgeText.FileError, slot.Number);
        }
        finally
        {
            slot.Loading = false;
        }
    }

    /// <summary>
    /// Appelé à 30 Hz par la fenêtre : lit les instantanés sans verrou. Ramène à PRÊT une cartouche arrivée au bout
    /// (rembobinage du lecteur) et charge celles qui attendaient la sortie. Rien ne touche au callback audio.
    /// </summary>
    public void Refresh()
    {
        bool online = IsOnline = canPlay();
        bool mixed = isMixed?.Invoke() == true;
        var outputs = players.Routing;
        foreach (var slot in Slots)
        {
            var player = PlayerOf(slot);
            var snapshot = player.Snapshot;
            if (slot.PendingRelink is { } replacement && !slot.Loading &&
                snapshot.State is not (PlayerState.Playing or PlayerState.Ending or PlayerState.Paused))
                slot.Assign(replacement);
            int left = outputs[slot.Player];
            slot.Output = mixed ? CartridgeText.OutputMix : string.Format(CartridgeText.Output, left, left + 1);
            slot.UpdateLevel(player.Levels, time ?? TimeProvider.System);
            slot.Alerts = Alerts;
            slot.Apply(CartridgeState.Resolve(slot.Slot is not null, slot.Display, snapshot, slot.Slot?.Duration ?? default));

            slot.IsOutsideValidity = !slot.IsOnAir && !player.CanStartMedia(slot.Slot?.MediaId);

            if (describeFader is not null)
                slot.ShowFader(describeFader(slot.Player));

            bool finished = slot.Display is not null && ReferenceEquals(snapshot.Display, slot.Display) &&
                snapshot.State == PlayerState.Played;
            if (!finished)
                slot.Rewinding = false;
            else if (!slot.Rewinding && player.TryStop())
                slot.Rewinding = true;

            if (online && slot.NeedsLoad)
                _ = GuardAsync(token => LoadIntoPlayerAsync(slot, token), CartridgeText.LoadError, keepStatus: true);
        }
    }

    private async Task GuardAsync(Func<CancellationToken, Task> action, string invalidMessage, bool keepStatus = false)
    {
        if (!keepStatus)
            Status = "";
        try
        {
            await action(lifetime.Token);
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (ArgumentException) { Status = invalidMessage; }
        catch (Exception) { Status = CartridgeText.SaveError; }
    }
}
