using AntennaLive.Audio;
using AntennaLive.Core;
using AntennaLive.Data;
using AntennaLive.Remote;

namespace AntennaLive.App;

/// <summary>
/// Pages du cart wall ouvertes aux tablettes (ANI-10). Les appuis passent par le même <see cref="CartWallViewModel"/> que
/// l'écran : mêmes voies, modes, groupes et fondus. Réservé au thread de l'interface.
/// </summary>
/// <param name="shown">Cart wall affiché, nul si sa fenêtre est fermée.</param>
internal sealed class RemoteCartWall(CartWallRepository repository, StudioPlayers players, CartWallViewModel wall,
    Func<CartWallViewModel?> shown)
{
    private sealed record OpenPage(CartPage Page, Dictionary<(int Row, int Column), CartButtonViewModel> Buttons);

    private Dictionary<long, OpenPage> pages = [];

    /// <summary>Relit en base les pages des tablettes ; une page supprimée disparaît.</summary>
    public async Task RefreshAsync(IReadOnlyCollection<long> pageIds, CancellationToken token)
    {
        if (pageIds.Count == 0)
        {
            pages = [];
            return;
        }
        var updated = new Dictionary<long, OpenPage>();
        foreach (var page in await repository.ListPagesAsync(token))
        {
            if (!pageIds.Contains(page.Id))
                continue;
            var buttons = new Dictionary<(int, int), CartButtonViewModel>();
            var layout = new CartGridLayout(page.Columns, page.Rows);
            foreach (var slot in await repository.ListButtonsAsync(page.Id, token))
            {
                if (slot.Row >= page.Rows || slot.Column >= page.Columns)
                    continue;
                var key = (slot.Row, slot.Column);
                // La case inchangée garde son instance : c'est elle qui reconnaît le son qu'elle a lancé.
                if (pages.TryGetValue(page.Id, out var before) && before.Buttons.TryGetValue(key, out var known) && known.Slot == slot)
                {
                    buttons[key] = known;
                    continue;
                }
                var button = new CartButtonViewModel(layout.Number(slot.Row, slot.Column), slot.Row, slot.Column);
                button.Assign(slot);
                buttons[key] = button;
            }
            updated[page.Id] = new OpenPage(page, buttons);
        }
        pages = updated;
    }

    public IReadOnlyDictionary<long, RemotePage> Snapshot() => pages.ToDictionary(p => p.Key, p => new RemotePage(
        p.Value.Page.Name, p.Value.Page.Columns, p.Value.Page.Rows,
        [.. p.Value.Buttons.Keys.Order().Select(key => Find(p.Key, key.Row, key.Column)).OfType<CartButtonViewModel>()
            .Where(button => button.Slot is not null).Select(Describe)]));

    public async Task<RemoteResult> ExecuteAsync(RemoteCommand command, CancellationToken token)
    {
        if (Find(command.PageId, command.Row, command.Column) is not { } button || button.MediaId != command.MediaId)
            return RemoteResult.Changed;
        if (!command.Start)
            return !State(button).IsPlaying || wall.TryStopLane(button.Lane) ? RemoteResult.Done : RemoteResult.Refused;
        bool accepted = await wall.PressAsync(button, token);
        return accepted ? RemoteResult.Done : token.IsCancellationRequested ? RemoteResult.Late : RemoteResult.Refused;
    }

    /// <summary>
    /// Case affichée à l'écran si le cart wall montre cette page (les deux s'allument alors ensemble), sinon celle d'ici. Un
    /// son lancé avant l'ouverture de la page à l'écran reste tenu par la case qui l'a lancé.
    /// </summary>
    private CartButtonViewModel? Find(long pageId, int row, int column)
    {
        if (!pages.TryGetValue(pageId, out var page))
            return null;
        var own = page.Buttons.GetValueOrDefault((row, column));
        if (shown() is not { } screen || screen.SelectedPage?.Id != pageId ||
            screen.Buttons.FirstOrDefault(b => b.Row == row && b.Column == column) is not { } visible)
            return own;
        return own is not null && own.MediaId == visible.MediaId && State(own).IsPlaying ? own : visible;
    }

    private CartButtonState State(CartButtonViewModel button) => CartButtonState.Resolve(button.Slot is not null, button.Display,
        players[CartLanes.Player(button.Lane)].Snapshot, button.IsLoop);

    private RemoteCell Describe(CartButtonViewModel button)
    {
        var state = State(button);
        return new RemoteCell(button.Row, button.Column, button.Slot!.MediaId, button.Title, button.Artist == "" ? null : button.Artist,
            button.Color, (long)button.Slot.Duration.TotalMilliseconds, state.IsPlaying, (long)state.Remaining.TotalMilliseconds,
            state.Progress);
    }
}
