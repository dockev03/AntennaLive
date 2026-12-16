using System.Collections.ObjectModel;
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
/// Cart wall de l'étape 04a : une seule voix (WallA), départ en one-shot, états de bouton en lecture seule.
/// Le lecteur n'est jamais touché hors des commandes publiques du <see cref="Player"/>.
/// </summary>
public sealed class CartWallViewModel(CartWallRepository wall, StudioPlayers players, Func<bool> canPlay)
    : ObservableObject
{
    private const PlayerId Lane = PlayerId.WallA;
    private readonly CancellationTokenSource lifetime = new();
    private int pageVersion;
    private int pressVersion;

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

    /// <summary>Provisoire (04a) : un appui sélectionne la case au lieu de la lancer. Remplacé par le glisser-déposer en 04b.</summary>
    public bool IsAssigning
    {
        get;
        set
        {
            if (SetProperty(ref field, value) && !value)
                SelectedButton = null;
        }
    }

    public CartButtonViewModel? SelectedButton
    {
        get;
        private set
        {
            var previous = field;
            if (SetProperty(ref field, value))
            {
                if (previous is not null)
                    previous.IsSelected = false;
                if (value is not null)
                    value.IsSelected = true;
            }
        }
    }

    public void Close() => lifetime.Cancel();

    public Task LoadAsync() => GuardAsync(async token =>
    {
        var pages = await wall.ListPagesAsync(token);
        SelectedPage = null;
        Pages.Clear();
        foreach (var page in pages)
            Pages.Add(new CartPageItem(page));
        SelectedPage = Pages.FirstOrDefault();
        await PageTask;
    }, CartWallText.LoadError);

    public async Task PressAsync(CartButtonViewModel button)
    {
        if (IsAssigning)
        {
            SelectedButton = button;
            return;
        }
        if (button.Slot is not { } slot)
            return;
        if (!canPlay())
        {
            Status = CartWallText.Offline;
            return;
        }

        int mine = ++pressVersion;
        var player = players[Lane];
        try
        {
            await player.LoadAsync(slot.Path, lifetime.Token, display: button.Display);
            // Un appui plus récent, ou un Stop, a pris la main pendant le chargement.
            if (mine != pressVersion)
                return;
            Status = player.TryPlay() ? "" : CartWallText.Busy;
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception) { Status = CartWallText.FileError; }
    }

    public void Stop()
    {
        pressVersion++;
        Status = players[Lane].TryStop() ? "" : CartWallText.Busy;
    }

    public Task AssignAsync(long mediaId) => GuardAsync(async token =>
    {
        if (SelectedPage is not { } page || SelectedButton is not { } button)
        {
            Status = CartWallText.SelectCell;
            return;
        }
        await wall.AssignAsync(page.Id, button.Row, button.Column, mediaId, token);
        var slots = await wall.ListButtonsAsync(page.Id, token);
        button.Assign(slots.FirstOrDefault(s => s.Row == button.Row && s.Column == button.Column));
        Status = string.Format(CartWallText.Assigned, button.Title, button.Number);
        Refresh();
    }, CartWallText.SaveError);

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
        IsOnline = canPlay();
        var snapshot = players[Lane].Snapshot;
        foreach (var button in Buttons)
            button.Apply(CartButtonState.Resolve(button.Slot is not null, button.Display, snapshot));
    }

    private async Task ShowPageAsync()
    {
        int mine = ++pageVersion;
        var page = SelectedPage;
        SelectedButton = null;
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
