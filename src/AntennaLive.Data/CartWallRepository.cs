using AntennaLive.Core;
using Dapper;

namespace AntennaLive.Data;

public sealed record CartPage(long Id, int Position, string Name, int Columns, int Rows);

public sealed record CartSlot(int Row, int Column, long MediaId, string Path, string Title, string? Artist,
    TimeSpan Duration, string? CategoryColor, CartButtonMode Mode = CartButtonMode.OneShot)
{
    /// <summary>Voie de lecture de la case (CW-07).</summary>
    public CartLane Lane { get; init; }

    /// <summary>Groupe exclusif de la case, 0 = aucun (CW-12).</summary>
    public int ExclusiveGroup { get; init; }

    /// <summary>Mesures pour la normalisation à la lecture (MED-10).</summary>
    public MediaLoudness Loudness { get; init; }
}

public sealed class CartWallRepository(StudioDatabase database)
{
    public const int MaxNameLength = 40;

    private const string PageSelect = """
        SELECT id AS Id, position AS Position, name AS Name,
               grid_columns AS GridColumns, grid_rows AS GridRows
        FROM cart_page
        """;

    private sealed class PageRow
    {
        public long Id { get; set; }
        public long Position { get; set; }
        public string Name { get; set; } = "";
        public long GridColumns { get; set; }
        public long GridRows { get; set; }

        public CartPage ToPage() => new(Id, (int)Position, Name, (int)GridColumns, (int)GridRows);
    }

    private sealed class SlotRow
    {
        public long GridRow { get; set; }
        public long GridColumn { get; set; }
        public long MediaId { get; set; }
        public string Path { get; set; } = "";
        public string Title { get; set; } = "";
        public string? Artist { get; set; }
        public long DurationTicks { get; set; }
        public string? CategoryColor { get; set; }
        public double? LoudnessLufs { get; set; }
        public double? PeakDbfs { get; set; }
        public long ButtonMode { get; set; }
        public long Lane { get; set; }
        public long ExclusiveGroup { get; set; }

        public CartSlot ToSlot() => new((int)GridRow, (int)GridColumn, MediaId, Path, Title, Artist,
            TimeSpan.FromTicks(DurationTicks), CategoryColor, (CartButtonMode)ButtonMode)
        { Loudness = new(LoudnessLufs, PeakDbfs), Lane = (CartLane)Lane, ExclusiveGroup = (int)ExclusiveGroup };
    }

    public Task<List<CartPage>> ListPagesAsync(CancellationToken token) =>
        database.RunAsync(connection => connection.Query<PageRow>(PageSelect + " ORDER BY position, id")
            .Select(row => row.ToPage()).AsList(), token);

    public Task<CartPage> AddPageAsync(string name, CancellationToken token) =>
        database.RunAsync(connection =>
        {
            string checkedName = CheckName(name);
            var row = connection.QuerySingle<PageRow>("""
                INSERT INTO cart_page(position, name)
                VALUES ((SELECT COALESCE(MAX(position), -1) + 1 FROM cart_page), @checkedName)
                RETURNING id AS Id, position AS Position, name AS Name,
                          grid_columns AS GridColumns, grid_rows AS GridRows
                """, new { checkedName });
            return row.ToPage();
        }, token);

    public Task<bool> RenamePageAsync(long id, string name, CancellationToken token) =>
        database.RunAsync(connection =>
        {
            string checkedName = CheckName(name);
            return connection.Execute("UPDATE cart_page SET name = @checkedName WHERE id = @id",
                new { checkedName, id }) == 1;
        }, token);

    public Task<bool> ResizePageAsync(long id, int columns, int rows, CancellationToken token) =>
        database.RunAsync(connection =>
        {
            var layout = new CartGridLayout(columns, rows);
            return connection.Execute(
                "UPDATE cart_page SET grid_columns = @Columns, grid_rows = @Rows WHERE id = @id",
                new { layout.Columns, layout.Rows, id }) == 1;
        }, token);

    /// <summary>Supprime la page et ses affectations. La dernière page ne peut pas être supprimée.</summary>
    public Task<bool> DeletePageAsync(long id, CancellationToken token) =>
        database.RunAsync(connection =>
        {
            using var transaction = connection.BeginTransaction();
            if (connection.ExecuteScalar<long>("SELECT COUNT(*) FROM cart_page", transaction: transaction) <= 1)
                throw new InvalidOperationException("The last page cannot be deleted.");
            int deleted = connection.Execute("DELETE FROM cart_page WHERE id = @id", new { id }, transaction);
            token.ThrowIfCancellationRequested();
            transaction.Commit();
            return deleted == 1;
        }, token);

    /// <summary>Toutes les affectations de la page, y compris celles hors de la grille courante.</summary>
    public Task<List<CartSlot>> ListButtonsAsync(long pageId, CancellationToken token) =>
        database.RunAsync(connection => connection.Query<SlotRow>("""
            SELECT b.grid_row AS GridRow, b.grid_column AS GridColumn, m.id AS MediaId, m.path AS Path,
                   m.title AS Title, m.artist AS Artist, m.duration_ticks AS DurationTicks,
                   m.loudness_lufs AS LoudnessLufs, m.peak_dbfs AS PeakDbfs, c.color AS CategoryColor, b.button_mode AS ButtonMode,
                   b.lane AS Lane, b.exclusive_group AS ExclusiveGroup
            FROM cart_button b
            JOIN media m ON m.id = b.media_id
            LEFT JOIN category c ON c.id = m.category_id
            WHERE b.page_id = @pageId
            ORDER BY b.grid_row, b.grid_column
            """, new { pageId }).Select(row => row.ToSlot()).AsList(), token);

    public Task AssignAsync(long pageId, int row, int column, long mediaId, CancellationToken token) =>
        database.RunAsync(connection =>
        {
            var page = connection.QuerySingleOrDefault<PageRow>(PageSelect + " WHERE id = @pageId", new { pageId })
                ?? throw new ArgumentException("Unknown page.", nameof(pageId));
            if (!new CartGridLayout((int)page.GridColumns, (int)page.GridRows).Contains(row, column))
                throw new ArgumentOutOfRangeException(nameof(row), "Button outside the page grid.");
            connection.Execute("""
                INSERT INTO cart_button(page_id, grid_row, grid_column, media_id)
                VALUES (@pageId, @row, @column, @mediaId)
                ON CONFLICT(page_id, grid_row, grid_column) DO UPDATE SET media_id = excluded.media_id
                """, new { pageId, row, column, mediaId });
            return true;
        }, token);

    /// <summary>Change le mode d'une case déjà affectée. Faux si la case est vide.</summary>
    public Task<bool> SetModeAsync(long pageId, int row, int column, CartButtonMode mode, CancellationToken token) =>
        database.RunAsync(connection =>
        {
            if (!Enum.IsDefined(mode))
                throw new ArgumentOutOfRangeException(nameof(mode), "Unknown button mode.");
            return connection.Execute("""
                UPDATE cart_button SET button_mode = @mode
                WHERE page_id = @pageId AND grid_row = @row AND grid_column = @column
                """, new { mode = (int)mode, pageId, row, column }) == 1;
        }, token);

    /// <summary>Change la voie d'une case déjà affectée (CW-07). Faux si la case est vide.</summary>
    public Task<bool> SetLaneAsync(long pageId, int row, int column, CartLane lane, CancellationToken token) =>
        database.RunAsync(connection =>
        {
            if (!Enum.IsDefined(lane))
                throw new ArgumentOutOfRangeException(nameof(lane), "Unknown lane.");
            return connection.Execute("""
                UPDATE cart_button SET lane = @lane
                WHERE page_id = @pageId AND grid_row = @row AND grid_column = @column
                """, new { lane = (int)lane, pageId, row, column }) == 1;
        }, token);

    /// <summary>Change le groupe exclusif d'une case déjà affectée (CW-12, 0 = aucun). Faux si la case est vide.</summary>
    public Task<bool> SetExclusiveGroupAsync(long pageId, int row, int column, int group, CancellationToken token) =>
        database.RunAsync(connection =>
        {
            if (!CartExclusiveGroup.IsValid(group))
                throw new ArgumentOutOfRangeException(nameof(group), "Unknown exclusive group.");
            return connection.Execute("""
                UPDATE cart_button SET exclusive_group = @group
                WHERE page_id = @pageId AND grid_row = @row AND grid_column = @column
                """, new { group, pageId, row, column }) == 1;
        }, token);

    /// <summary>Vide la case : l'affectation, le mode, la voie et le groupe sont supprimés. Faux si elle était déjà vide.</summary>
    public Task<bool> ClearAsync(long pageId, int row, int column, CancellationToken token) =>
        database.RunAsync(connection => connection.Execute("""
            DELETE FROM cart_button WHERE page_id = @pageId AND grid_row = @row AND grid_column = @column
            """, new { pageId, row, column }) == 1, token);

    private static string CheckName(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        name = name.Trim();
        if (name.Length > MaxNameLength)
            throw new ArgumentException("Name too long.", nameof(name));
        return name;
    }
}
