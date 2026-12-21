using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Text;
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

public sealed class CartPresenterItem(CartPresenter presenter) : ObservableObject
{
    public long Id { get; } = presenter.Id;
    public string Name { get; set => SetProperty(ref field, value); } = presenter.Name;
}

/// <summary>
/// Cart wall : quatre voies indépendantes A à D (CW-07), groupes exclusifs (CW-12), modes de bouton (CW-04), fondu à
/// l'arrêt (CW-05), affectation par glisser-déposer (CW-06), profils animateur (CW-09), verrouillage des pages (CW-10),
/// gain et couleur par case (CW-11). Le lecteur n'est touché que par les commandes publiques du <see cref="Player"/>.
/// </summary>
public sealed class CartWallViewModel(CartWallRepository wall, StudioPlayers players, Func<bool> canPlay,
    CartWallPreferences preferences, Func<bool>? isMixed = null, TimeProvider? time = null)
    : ObservableObject
{
    private readonly CancellationTokenSource lifetime = new();
    // Un appui en cours d'ouverture par voie : un appui sur B n'annule pas un départ en attente sur A.
    private readonly PendingPress?[] presses = new PendingPress?[CartLanes.All.Count];
    private int pageVersion;
    private int presenterVersion;
    private bool loading;

    private sealed record PendingPress(CancellationTokenSource Source, int Group);

    /// <summary>Pied du cart wall : une entrée par voie, de A à D (CW-07).</summary>
    public IReadOnlyList<CartLaneViewModel> Lanes { get; } = [.. CartLanes.All.Select(lane =>
        new CartLaneViewModel(lane, new MeterBallistics(players[CartLanes.Player(lane)].Levels, time ?? TimeProvider.System)))];

    /// <summary>Profils animateur (CW-09) : chacun a ses pages. Aucun droit, les comptes arrivent en 21a.</summary>
    public ObservableCollection<CartPresenterItem> Presenters { get; } = [];

    public CartPresenterItem? SelectedPresenter
    {
        get;
        set
        {
            if (SetProperty(ref field, value) && !loading && value is not null)
                PresenterTask = ShowPresenterAsync(value);
        }
    }

    internal Task PresenterTask { get; private set; } = Task.CompletedTask;

    /// <summary>
    /// Verrou des pages (CW-10) : tant qu'il est posé, ni les cases, ni les pages, ni les profils ne se modifient.
    /// Lancer une case, changer de page ou de profil reste possible. Posé à la main, jamais mémorisé.
    /// </summary>
    public bool IsLocked { get; private set => SetProperty(ref field, value); }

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
        CancelPending();
    }

    /// <summary>
    /// La fenêtre se ferme mais le modèle reste (télécommande, ANI-10) : tout ce qui est affiché s'efface, verrou compris
    /// (il n'est jamais mémorisé). Les sons en cours continuent.
    /// </summary>
    internal void Leave()
    {
        CancelPending();
        presenterVersion++;
        IsLocked = false;
        SelectedPage = null;
        Pages.Clear();
        loading = true;
        try
        {
            SelectedPresenter = null;
            Presenters.Clear();
        }
        finally
        {
            loading = false;
        }
        Status = "";
    }

    /// <summary>Lit le fondu d'arrêt, seul réglage utile à un appui sans fenêtre.</summary>
    internal async Task LoadFadeAsync(CancellationToken token)
    {
        await preferences.LoadAsync(token);
        StopFadeMilliseconds = preferences.StopFadeMilliseconds;
    }

    public Task LoadAsync() => GuardAsync(async token =>
    {
        await LoadFadeAsync(token);
        var presenters = await wall.ListPresentersAsync(token);
        loading = true;
        try
        {
            Presenters.Clear();
            foreach (var presenter in presenters)
                Presenters.Add(new CartPresenterItem(presenter));
            SelectedPresenter = Presenters.FirstOrDefault(p => p.Id == preferences.ProfileId) ?? Presenters.FirstOrDefault();
        }
        finally
        {
            loading = false;
        }
        await LoadPagesAsync(token);
    }, CartWallText.LoadError);

    /// <summary>Charge les pages du profil ouvert et affiche la première.</summary>
    private async Task LoadPagesAsync(CancellationToken token)
    {
        int mine = ++presenterVersion;
        if (SelectedPresenter is not { } presenter)
            return;
        var pages = await wall.ListPagesAsync(presenter.Id, token);
        if (mine != presenterVersion)
            return;
        SelectedPage = null;
        Pages.Clear();
        foreach (var page in pages)
            Pages.Add(new CartPageItem(page));
        SelectedPage = Pages.FirstOrDefault();
        await PageTask;
    }

    private Task ShowPresenterAsync(CartPresenterItem presenter) => GuardAsync(async token =>
    {
        await preferences.SaveProfileAsync(presenter.Id, token);
        await LoadPagesAsync(token);
    }, CartWallText.LoadError);

    /// <summary>Pose ou lève le verrou des pages (CW-10).</summary>
    public void SetLocked(bool locked)
    {
        IsLocked = locked;
        Status = locked ? CartWallText.LockedOn : "";
        ApplyLock();
    }

    private void ApplyLock()
    {
        foreach (var button in Buttons)
            button.IsLocked = IsLocked;
    }

    /// <summary>Vrai, avec un message dans la barre d'état, si les pages sont verrouillées : l'édition est alors refusée.</summary>
    private bool RefuseIfLocked()
    {
        if (!IsLocked)
            return false;
        Status = CartWallText.Locked;
        return true;
    }

    /// <summary>
    /// Appui sur une case. Le mode décide de ce qui se passe quand la case joue déjà : one-shot ignore l'appui,
    /// toggle et boucle arrêtent avec fondu, redémarrage repart du début. Un autre son de la même voie est remplacé
    /// avec fondu ; les autres voies continuent (CW-07), sauf les sons du même groupe exclusif, arrêtés avec le fondu
    /// d'arrêt une fois le nouveau son parti (CW-12).
    /// </summary>
    /// <param name="token">Annulé avant le départ du son, il l'abandonne (délai d'un appui à distance, ANI-10).</param>
    /// <returns>Faux si l'appui est refusé ou abandonné ; <see cref="Status"/> dit pourquoi.</returns>
    public async Task<bool> PressAsync(CartButtonViewModel button, CancellationToken token = default)
    {
        if (button.Slot is not { } slot)
            return false;
        if (!canPlay())
        {
            Status = CartWallText.Offline;
            return false;
        }

        var lane = slot.Lane;
        var player = players[CartLanes.Player(lane)];
        var fade = preferences.StopFade;
        if (CartButtonState.Resolve(true, button.Display, player.Snapshot).IsPlaying)
        {
            switch (slot.Mode)
            {
                case CartButtonMode.OneShot:
                    return true;
                case CartButtonMode.Toggle:
                case CartButtonMode.Loop:
                    CancelPendingPress(lane);
                    bool stopped = player.TryFadeStop(fade);
                    Status = stopped ? "" : CartWallText.Busy;
                    return stopped;
            }
        }

        if (!player.CanStartMedia(slot.MediaId))
        {
            Status = LibraryText.OutsideValidity;
            return false;
        }

        // Un appui plus récent sur la voie ou dans le groupe, ou un Stop, annule celui qui ouvre encore son fichier.
        button.PrepareDisplay();
        var mine = StartPress(lane, slot.ExclusiveGroup, token);
        var watch = Stopwatch.StartNew();
        try
        {
            await player.PlayReplacingAsync(slot.Path, fade, button.Display, slot.Mode == CartButtonMode.Loop, mine.Token,
                slot.Loudness, gainDb: slot.GainDb, ducks: slot.Ducks);
            LastStartLatency = watch.Elapsed;
            Debug.WriteLine($"CartWall: démarrage en {LastStartLatency.TotalMilliseconds:F0} ms");
            Status = StopGroup(lane, slot.ExclusiveGroup, fade) ? "" : CartWallText.Busy;
            return true;
        }
        catch (OperationCanceledException) { }
        catch (InvalidOperationException) when (!player.CanStartMedia(slot.MediaId)) { Status = LibraryText.OutsideValidity; }
        catch (Exception) { Status = CartWallText.FileError; }
        return false;
    }

    /// <summary>Arrête les quatre voies avec le fondu d'arrêt.</summary>
    public void Stop()
    {
        bool sent = true;
        foreach (var lane in CartLanes.All)
            sent &= StopLaneCore(lane);
        Status = sent ? "" : CartWallText.Busy;
    }

    /// <summary>Arrête une seule voie avec le fondu d'arrêt ; les autres continuent (CW-07).</summary>
    public void StopLane(CartLane lane) => TryStopLane(lane);

    internal bool TryStopLane(CartLane lane)
    {
        bool sent = StopLaneCore(lane);
        Status = sent ? "" : CartWallText.Busy;
        return sent;
    }

    private bool StopLaneCore(CartLane lane)
    {
        CancelPendingPress(lane);
        return players[CartLanes.Player(lane)].TryFadeStop(preferences.StopFade);
    }

    /// <summary>
    /// Groupe exclusif (CW-12) : arrête avec fondu, sur les autres voies, le son qui porte le même groupe. Le groupe
    /// est lu sur le son en cours (<see cref="PlaybackDisplay.ExclusiveGroup"/>), donc aussi pour une case d'une autre
    /// page ou lancée avant la réouverture de la fenêtre. La voie du nouveau son est déjà traitée par le remplacement.
    /// </summary>
    private bool StopGroup(CartLane started, int group, TimeSpan fade)
    {
        if (group == CartExclusiveGroup.None)
            return true;
        bool sent = true;
        foreach (var lane in CartLanes.All)
        {
            if (lane == started)
                continue;
            var player = players[CartLanes.Player(lane)];
            var snapshot = player.Snapshot;
            if (snapshot.State is PlayerState.Playing or PlayerState.Ending && snapshot.Display?.ExclusiveGroup == group)
                sent &= player.TryFadeStop(fade);
        }
        return sent;
    }

    /// <summary>Glisser-déposer d'un titre de la médiathèque sur une case (CW-06).</summary>
    public Task DropAsync(CartButtonViewModel button, long mediaId) => GuardAsync(async token =>
    {
        if (SelectedPage is not { } page || RefuseIfLocked() || RefuseIfPlaying(button))
            return;
        await wall.AssignAsync(page.Id, button.Row, button.Column, mediaId, token);
        var slots = await wall.ListButtonsAsync(page.Id, token);
        button.Assign(slots.FirstOrDefault(s => s.Row == button.Row && s.Column == button.Column));
        Status = string.Format(CartWallText.Assigned, button.Title, button.Number);
        Refresh();
    }, CartWallText.SaveError);

    public Task ClearAsync(CartButtonViewModel button) => GuardAsync(async token =>
    {
        if (SelectedPage is not { } page || button.Slot is null || RefuseIfLocked() || RefuseIfPlaying(button))
            return;
        if (await wall.ClearAsync(page.Id, button.Row, button.Column, token))
        {
            button.Assign(null);
            Status = string.Format(CartWallText.Cleared, button.Number);
        }
    }, CartWallText.SaveError);

    public Task SetModeAsync(CartButtonViewModel button, CartButtonMode mode) => GuardAsync(async token =>
    {
        if (SelectedPage is not { } page || button.Slot is null || RefuseIfLocked())
            return;
        if (await wall.SetModeAsync(page.Id, button.Row, button.Column, mode, token))
            button.SetMode(mode);
    }, CartWallText.SaveError);

    public Task ApplyStopFadeAsync(int milliseconds) => GuardAsync(async token =>
    {
        await preferences.SaveAsync(milliseconds, token);
        StopFadeMilliseconds = preferences.StopFadeMilliseconds;
    }, CartWallText.InvalidFade);

    /// <summary>Voie de la case (CW-07). Refusé pendant sa lecture : le son resterait sur l'ancienne voie.</summary>
    public Task SetLaneAsync(CartButtonViewModel button, CartLane lane) => GuardAsync(async token =>
    {
        if (SelectedPage is not { } page || button.Slot is null || RefuseIfLocked() || RefuseIfPlaying(button))
            return;
        if (await wall.SetLaneAsync(page.Id, button.Row, button.Column, lane, token))
            button.SetLane(lane);
    }, CartWallText.SaveError);

    /// <summary>Groupe exclusif de la case (CW-12, 0 = aucun). Refusé pendant sa lecture, comme la voie.</summary>
    public Task SetExclusiveGroupAsync(CartButtonViewModel button, int group) => GuardAsync(async token =>
    {
        if (SelectedPage is not { } page || button.Slot is null || RefuseIfLocked() || RefuseIfPlaying(button))
            return;
        if (await wall.SetExclusiveGroupAsync(page.Id, button.Row, button.Column, group, token))
            button.SetExclusiveGroup(group);
    }, CartWallText.SaveError);

    /// <summary>
    /// Gain de la case en dB (CW-11), appliqué à la lecture après la normalisation. Refusé pendant la lecture de la
    /// case : le gain est fixé à l'ouverture du fichier, il ne suivrait pas le son en cours.
    /// </summary>
    public Task SetGainAsync(CartButtonViewModel button, double gainDb) => GuardAsync(async token =>
    {
        if (SelectedPage is not { } page || button.Slot is null || RefuseIfLocked() || RefuseIfPlaying(button))
            return;
        if (await wall.SetGainAsync(page.Id, button.Row, button.Column, gainDb, token))
            button.SetGain(gainDb);
    }, CartWallText.SaveError);

    /// <summary>
    /// Atténuation (CW-13) : la case baisse les lecteurs A/B et les cartouches tant qu'elle joue. Refusée pendant la
    /// lecture de la case : l'option est fixée à l'ouverture du fichier.
    /// </summary>
    public Task SetDucksAsync(CartButtonViewModel button, bool ducks) => GuardAsync(async token =>
    {
        if (SelectedPage is not { } page || button.Slot is null || RefuseIfLocked() || RefuseIfPlaying(button))
            return;
        if (await wall.SetDucksAsync(page.Id, button.Row, button.Column, ducks, token))
            button.SetDucks(ducks);
    }, CartWallText.SaveError);

    /// <summary>Couleur de la case (CW-11) : une couleur de la palette, ou <c>null</c> pour celle de la catégorie.</summary>
    public Task SetColorAsync(CartButtonViewModel button, string? color) => GuardAsync(async token =>
    {
        if (SelectedPage is not { } page || button.Slot is null || RefuseIfLocked())
            return;
        string? stored = CartPalette.Normalize(color);
        if (await wall.SetColorAsync(page.Id, button.Row, button.Column, stored, token))
            button.SetColor(stored);
    }, CartWallText.SaveError);

    private bool RefuseIfPlaying(CartButtonViewModel button)
    {
        if (!CartButtonState.Resolve(button.Slot is not null, button.Display, LaneSnapshot(button)).IsPlaying)
            return false;
        Status = CartWallText.CellPlaying;
        return true;
    }

    private PlayerSnapshot LaneSnapshot(CartButtonViewModel button) => players[CartLanes.Player(button.Lane)].Snapshot;

    private CancellationTokenSource StartPress(CartLane lane, int group, CancellationToken token)
    {
        var next = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token, token);
        Interlocked.Exchange(ref presses[(int)lane], new PendingPress(next, group))?.Source.Cancel();
        if (group != CartExclusiveGroup.None)
        {
            foreach (var other in CartLanes.All)
            {
                if (other != lane && Volatile.Read(ref presses[(int)other]) is { } pending && pending.Group == group)
                    CancelPendingPress(other);
            }
        }
        return next;
    }

    /// <summary>Abandonne les appuis encore en train d'ouvrir leur fichier, sur toutes les voies (bouton panique, ANI-03).</summary>
    public void CancelPending()
    {
        foreach (var lane in CartLanes.All)
            CancelPendingPress(lane);
    }

    private void CancelPendingPress(CartLane lane) => Interlocked.Exchange(ref presses[(int)lane], null)?.Source.Cancel();

    /// <summary>Ajoute un profil avec une première page, et l'ouvre (CW-09).</summary>
    public Task AddPresenterAsync(string? name) => GuardAsync(async token =>
    {
        if (RefuseIfLocked())
            return;
        var created = await wall.AddPresenterAsync(name ?? "", string.Format(CartWallText.DefaultPageName, 1), token);
        var item = new CartPresenterItem(created);
        Presenters.Add(item);
        SelectedPresenter = item; // ouvre le profil et mémorise le choix
        await PresenterTask;
    }, CartWallText.InvalidProfileName);

    public Task RenamePresenterAsync(string? name) => GuardAsync(async token =>
    {
        if (SelectedPresenter is not { } presenter || RefuseIfLocked())
            return;
        string trimmed = (name ?? "").Trim();
        if (!await wall.RenamePresenterAsync(presenter.Id, trimmed, token))
            throw new InvalidOperationException("Unknown presenter.");
        presenter.Name = trimmed;
    }, CartWallText.InvalidProfileName);

    /// <summary>Supprime le profil ouvert et toutes ses pages. Le dernier profil reste.</summary>
    public Task DeletePresenterAsync() => GuardAsync(async token =>
    {
        if (SelectedPresenter is not { } presenter || RefuseIfLocked())
            return;
        if (Presenters.Count <= 1)
        {
            Status = CartWallText.LastProfile;
            return;
        }
        if (!await wall.DeletePresenterAsync(presenter.Id, token))
            throw new InvalidOperationException("Unknown presenter.");
        int index = Presenters.IndexOf(presenter);
        Presenters.Remove(presenter);
        SelectedPresenter = Presenters[Math.Min(index, Presenters.Count - 1)];
        await PresenterTask;
    }, CartWallText.SaveError);

    public Task AddPageAsync(string? name) => GuardAsync(async token =>
    {
        if (SelectedPresenter is not { } presenter || RefuseIfLocked())
            return;
        if (string.IsNullOrWhiteSpace(name))
            name = string.Format(CartWallText.DefaultPageName, Pages.Count + 1);
        var item = new CartPageItem(await wall.AddPageAsync(presenter.Id, name, token));
        Pages.Add(item);
        SelectedPage = item;
        UpdatePageLabel();
        await PageTask;
    }, CartWallText.InvalidName);

    public Task RenamePageAsync(string? name) => GuardAsync(async token =>
    {
        if (SelectedPage is not { } page || RefuseIfLocked())
            return;
        string trimmed = (name ?? "").Trim();
        if (!await wall.RenamePageAsync(page.Id, trimmed, token))
            throw new InvalidOperationException("Unknown page.");
        page.Name = trimmed;
    }, CartWallText.InvalidName);

    public Task DeletePageAsync() => GuardAsync(async token =>
    {
        if (SelectedPage is not { } page || RefuseIfLocked())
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
        if (SelectedPage is not { } page || RefuseIfLocked())
            return;
        if (!await wall.ResizePageAsync(page.Id, columns, rows, token))
            throw new InvalidOperationException("Unknown page.");
        page.Columns = columns;
        page.Rows = rows;
        PageTask = ShowPageAsync();
        await PageTask;
    }, CartWallText.InvalidGrid);

    // ---- Import / export de page (CW-14) ----

    /// <summary>Écrit la page ouverte dans un fichier de page. Permis page verrouillée : c'est une lecture.</summary>
    public async Task ExportPageAsync(string path)
    {
        Status = "";
        if (SelectedPage is not { } page)
            return;
        try
        {
            var file = await wall.ExportPageAsync(page.Id, lifetime.Token);
            if (file is null)
                return;
            await File.WriteAllTextAsync(path, CartPageExchange.Serialize(file), new UTF8Encoding(false), lifetime.Token);
            Status = string.Format(CartWallText.PageExported, page.Name, file.Cells.Count);
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status = CartWallText.PageExportFailed;
        }
        catch (Exception) { Status = CartWallText.SaveError; }
    }

    /// <summary>Lit le fichier et rapproche ses cases de la médiathèque sans rien écrire ; <c>null</c> si illisible ou page verrouillée.</summary>
    public async Task<CartPageImportPlan?> PreviewImportAsync(string path)
    {
        Status = "";
        if (RefuseIfLocked())
            return null;
        try
        {
            var file = CartPageExchange.Parse(await File.ReadAllTextAsync(path, lifetime.Token));
            return CartPageExchange.Plan(file, await wall.ListCandidatesAsync(lifetime.Token));
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception ex) when (ex is FormatException or IOException or UnauthorizedAccessException)
        {
            Status = CartWallText.PageImportUnreadable;
        }
        catch (Exception) { Status = CartWallText.SaveError; }
        return null;
    }

    /// <summary>Crée la page du plan chez le profil ouvert et l'ouvre. La page ouverte avant n'est pas modifiée.</summary>
    public Task ApplyImportAsync(CartPageImportPlan plan) => GuardAsync(async token =>
    {
        if (SelectedPresenter is not { } presenter || RefuseIfLocked())
            return;
        if (plan.Assignments.Count == 0)
        {
            Status = CartWallText.PageImportNothing;
            return;
        }
        var item = new CartPageItem(await wall.ImportPageAsync(presenter.Id, plan, token));
        Pages.Add(item);
        SelectedPage = item;
        UpdatePageLabel();
        await PageTask;
        Status = string.Format(CartWallText.PageImported, item.Name, plan.Assignments.Count, plan.Issues.Count);
    }, CartWallText.SaveError);

    /// <summary>Appelé à 30 Hz par la fenêtre : lecture de l'instantané sans verrou, aucun effet sur le moteur audio.</summary>
    public void Refresh()
    {
        bool mixed = isMixed?.Invoke() == true;
        var routing = players.Routing;
        foreach (var lane in Lanes)
            lane.Refresh(routing, mixed, players[lane.Player].Snapshot);
        IsOnline = canPlay();
        foreach (var button in Buttons)
        {
            button.Apply(CartButtonState.Resolve(button.Slot is not null, button.Display, LaneSnapshot(button), button.IsLoop));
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
            ApplyLock();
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
