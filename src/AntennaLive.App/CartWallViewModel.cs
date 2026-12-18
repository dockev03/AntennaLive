using System.Collections.ObjectModel;
using System.Diagnostics;
using AntennaLive.Audio;
using AntennaLive.Core;
using AntennaLive.Data;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AntennaLive.App;

public sealed class CartPageItem(CartPage page) : ObservableObject
{
    public long Id { get; } = page.Id;
    public string Name { get; set => SetProperty(ref field, value); } = page.Name;
    public int Columns { get; set => SetProperty(ref field, value); } = page.Columns;
    public int Rows { get; set => SetProperty(ref field, value); } = page.Rows;
}

/// <summary>
/// Cart wall : une seule voix (WallA), modes de bouton (CW-04), fondu à l'arrêt (CW-05), affectation par
/// glisser-déposer (CW-06). Le lecteur n'est touché que par les commandes publiques du <see cref="Player"/>.
/// </summary>
public sealed class CartWallViewModel(CartWallRepository wall, StudioPlayers players, Func<bool> canPlay,
    CartWallPreferences preferences, Func<bool>? isMixed = null, TimeProvider? time = null)
    : ObservableObject
{
    private const PlayerId Lane = PlayerId.WallA;
    private readonly CancellationTokenSource lifetime = new();
    private readonly MeterBallistics ballistics = new(players[Lane].Levels, time ?? TimeProvider.System);
    private int pageVersion;
    private CancellationTokenSource? press;

    public ObservableCollection<CartPageItem> Pages { get; } = [];

    public CartPageItem? SelectedPage
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                UpdatePageLabel();
                PageTask = ShowPageAsync();
            }
        }
    }

    internal Task PageTask { get; private set; } = Task.CompletedTask;

    public IReadOnlyList<CartButtonViewModel> Buttons { get; private set => SetProperty(ref field, value); } = [];
    public int Columns { get; private set => SetProperty(ref field, value); } = CartGridLayout.DefaultColumns;
    public int Rows { get; private set => SetProperty(ref field, value); } = CartGridLayout.DefaultRows;
    public string PageLabel { get; private set => SetProperty(ref field, value); } = "";
    public string LaneOutput { get; private set => SetProperty(ref field, value); } = "";
    /// <summary>Niveau de la voie (AUD-08).</summary>
    public MeterReading Level { get; private set => SetProperty(ref field, value); }
    public string Status { get; private set => SetProperty(ref field, value); } = "";
    public bool IsOnline { get; private set => SetProperty(ref field, value); } = true;

    /// <summary>Durée du fondu à l'arrêt, en millisecondes (réglage local, CW-05).</summary>
    public int StopFadeMilliseconds { get; private set => SetProperty(ref field, value); } =
        CartWallPreferences.DefaultStopFadeMilliseconds;

    /// <summary>Durée du dernier démarrage (appui jusqu'à la commande envoyée au moteur), pour la mesure au studio.</summary>
    public TimeSpan LastStartLatency { get; private set => SetProperty(ref field, value); }

    public void Close()
    {
        lifetime.Cancel();
        press?.Cancel();
    }

    public Task LoadAsync() => GuardAsync(async token =>
    {
        await preferences.LoadAsync(token);
        StopFadeMilliseconds = preferences.StopFadeMilliseconds;
        var pages = await wall.ListPagesAsync(token);
        SelectedPage = null;
        Pages.Clear();
        foreach (var page in pages)
            Pages.Add(new CartPageItem(page));
        SelectedPage = Pages.FirstOrDefault();
        await PageTask;
    }, CartWallText.LoadError);

    /// <summary>
    /// Appui sur une case. Le mode décide de ce qui se passe quand la case joue déjà : one-shot ignore l'appui,
    /// toggle et boucle arrêtent avec fondu, redémarrage repart du début. Un autre son est toujours remplacé avec fondu.
    /// </summary>
    public async Task PressAsync(CartButtonViewModel button)
    {
        if (button.Slot is not { } slot)
            return;
        if (!canPlay())
        {
            Status = CartWallText.Offline;
            return;
        }

        var player = players[Lane];
        var fade = preferences.StopFade;
        if (CartButtonState.Resolve(true, button.Display, player.Snapshot).IsPlaying)
        {
            switch (slot.Mode)
            {
                case CartButtonMode.OneShot:
                    return;
                case CartButtonMode.Toggle:
                case CartButtonMode.Loop:
                    CancelPendingPress();
                    Status = player.TryFadeStop(fade) ? "" : CartWallText.Busy;
                    return;
            }
        }

        if (!player.CanStartMedia(slot.MediaId))
        {
            Status = LibraryText.OutsideValidity;
            return;
        }

        // Un appui plus récent, ou un Stop, annule celui qui est encore en train d'ouvrir son fichier.
        button.PrepareDisplay();
        var mine = StartPress();
        var watch = Stopwatch.StartNew();
        try
        {
            await player.PlayReplacingAsync(slot.Path, fade, button.Display, slot.Mode == CartButtonMode.Loop, mine.Token,
                slot.Loudness);
            LastStartLatency = watch.Elapsed;
            Debug.WriteLine($"CartWall: démarrage en {LastStartLatency.TotalMilliseconds:F0} ms");
            Status = "";
        }
        catch (OperationCanceledException) { }
        catch (InvalidOperationException) when (!player.CanStartMedia(slot.MediaId)) { Status = LibraryText.OutsideValidity; }
        catch (Exception) { Status = CartWallText.FileError; }
    }

    public void Stop()
    {
        CancelPendingPress();
        Status = players[Lane].TryFadeStop(preferences.StopFade) ? "" : CartWallText.Busy;
    }

    /// <summary>Glisser-déposer d'un titre de la médiathèque sur une case (CW-06).</summary>
    public Task DropAsync(CartButtonViewModel button, long mediaId) => GuardAsync(async token =>
    {
        if (SelectedPage is not { } page || RefuseIfPlaying(button))
            return;
        await wall.AssignAsync(page.Id, button.Row, button.Column, mediaId, token);
        var slots = await wall.ListButtonsAsync(page.Id, token);
        button.Assign(slots.FirstOrDefault(s => s.Row == button.Row && s.Column == button.Column));
        Status = string.Format(CartWallText.Assigned, button.Title, button.Number);
        Refresh();
    }, CartWallText.SaveError);

    public Task ClearAsync(CartButtonViewModel button) => GuardAsync(async token =>
    {
        if (SelectedPage is not { } page || button.Slot is null || RefuseIfPlaying(button))
            return;
        if (await wall.ClearAsync(page.Id, button.Row, button.Column, token))
        {
            button.Assign(null);
            Status = string.Format(CartWallText.Cleared, button.Number);
        }
    }, CartWallText.SaveError);

    public Task SetModeAsync(CartButtonViewModel button, CartButtonMode mode) => GuardAsync(async token =>
    {
        if (SelectedPage is not { } page || button.Slot is null)
            return;
        if (await wall.SetModeAsync(page.Id, button.Row, button.Column, mode, token))
            button.SetMode(mode);
    }, CartWallText.SaveError);

    public Task ApplyStopFadeAsync(int milliseconds) => GuardAsync(async token =>
    {
        await preferences.SaveAsync(milliseconds, token);
        StopFadeMilliseconds = preferences.StopFadeMilliseconds;
    }, CartWallText.InvalidFade);

    private bool RefuseIfPlaying(CartButtonViewModel button)
    {
        if (!CartButtonState.Resolve(button.Slot is not null, button.Display, players[Lane].Snapshot).IsPlaying)
            return false;
        Status = CartWallText.CellPlaying;
        return true;
    }

    private CancellationTokenSource StartPress()
    {
        var next = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        Interlocked.Exchange(ref press, next)?.Cancel();
        return next;
    }

    /// <summary>Abandonne l'appui encore en train d'ouvrir son fichier (bouton panique, ANI-03).</summary>
    public void CancelPending() => CancelPendingPress();

    private void CancelPendingPress() => Interlocked.Exchange(ref press, null)?.Cancel();

    public Task AddPageAsync(string? name) => GuardAsync(async token =>
    {
        if (string.IsNullOrWhiteSpace(name))
            name = string.Format(CartWallText.DefaultPageName, Pages.Count + 1);
        var item = new CartPageItem(await wall.AddPageAsync(name, token));
        Pages.Add(item);
        SelectedPage = item;
        UpdatePageLabel();
        await PageTask;
    }, CartWallText.InvalidName);

    public Task RenamePageAsync(string? name) => GuardAsync(async token =>
    {
        if (SelectedPage is not { } page)
            return;
        string trimmed = (name ?? "").Trim();
        if (!await wall.RenamePageAsync(page.Id, trimmed, token))
            throw new InvalidOperationException("Unknown page.");
        page.Name = trimmed;
    }, CartWallText.InvalidName);

    public Task DeletePageAsync() => GuardAsync(async token =>
    {
        if (SelectedPage is not { } page)
            return;
        if (Pages.Count <= 1)
        {
            Status = CartWallText.LastPage;
            return;
        }
        if (!await wall.DeletePageAsync(page.Id, token))
            throw new InvalidOperationException("Unknown page.");
        int index = Pages.IndexOf(page);
        Pages.Remove(page);
        SelectedPage = Pages[Math.Min(index, Pages.Count - 1)];
        UpdatePageLabel();
        await PageTask;
    }, CartWallText.SaveError);

    public Task ResizeAsync(int columns, int rows) => GuardAsync(async token =>
    {
        if (SelectedPage is not { } page)
            return;
        if (!await wall.ResizePageAsync(page.Id, columns, rows, token))
            throw new InvalidOperationException("Unknown page.");
        page.Columns = columns;
        page.Rows = rows;
        PageTask = ShowPageAsync();
        await PageTask;
    }, CartWallText.InvalidGrid);

    /// <summary>Appelé à 30 Hz par la fenêtre : lecture de l'instantané sans verrou, aucun effet sur le moteur audio.</summary>
    public void Refresh()
    {
        int left = players.Routing[Lane];
        LaneOutput = isMixed?.Invoke() == true ? CartWallText.LaneMix : string.Format(CartWallText.LaneOutput, left, left + 1);
        Level = ballistics.Update();
        IsOnline = canPlay();
        var snapshot = players[Lane].Snapshot;
        foreach (var button in Buttons)
        {
            button.Apply(CartButtonState.Resolve(button.Slot is not null, button.Display, snapshot, button.IsLoop));
            button.IsOutsideValidity = !button.IsPlaying && !players.CanStartMedia(button.Slot?.MediaId);
        }
    }

    private async Task ShowPageAsync()
    {
        int mine = ++pageVersion;
        var page = SelectedPage;
        if (page is null)
        {
            Buttons = [];
            return;
        }

        try
        {
            var slots = await wall.ListButtonsAsync(page.Id, lifetime.Token);
            if (mine != pageVersion)
                return;
            var layout = new CartGridLayout(page.Columns, page.Rows);
            var buttons = new List<CartButtonViewModel>(layout.CellCount);
            for (int row = 0; row < layout.Rows; row++)
            {
                for (int column = 0; column < layout.Columns; column++)
                {
                    var button = new CartButtonViewModel(layout.Number(row, column), row, column);
                    button.Assign(slots.FirstOrDefault(s => s.Row == row && s.Column == column));
                    buttons.Add(button);
                }
            }
            Columns = layout.Columns;
            Rows = layout.Rows;
            Buttons = buttons;
            Refresh();
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception) { Status = CartWallText.LoadError; }
    }

    private void UpdatePageLabel() => PageLabel = SelectedPage is { } page
        ? string.Format(CartWallText.PageLabel, Pages.IndexOf(page) + 1, Pages.Count)
        : "";

    private async Task GuardAsync(Func<CancellationToken, Task> action, string invalidMessage)
    {
        Status = "";
        try
        {
            await action(lifetime.Token);
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (ArgumentException) { Status = invalidMessage; }
        catch (Exception) { Status = CartWallText.SaveError; }
    }
}
