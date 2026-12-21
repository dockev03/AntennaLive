using AntennaLive.Core;
using Dapper;

namespace AntennaLive.Data;

public sealed record CartPage(long Id, int Position, string Name, int Columns, int Rows);

/// <summary>Profil animateur du cart wall (CW-09) : un nom qui regroupe des pages, sans compte ni droit.</summary>
public sealed record CartPresenter(long Id, int Position, string Name);

public sealed record CartSlot(int Row, int Column, long MediaId, string Path, string Title, string? Artist,
    TimeSpan Duration, string? CategoryColor, CartButtonMode Mode = CartButtonMode.OneShot)
{
    /// <summary>Voie de lecture de la case (CW-07).</summary>
    public CartLane Lane { get; init; }

    /// <summary>Groupe exclusif de la case, 0 = aucun (CW-12).</summary>
    public int ExclusiveGroup { get; init; }

    /// <summary>Mesures pour la normalisation à la lecture (MED-10).</summary>
    public MediaLoudness Loudness { get; init; }

    /// <summary>Gain de la case en dB, appliqué après la normalisation (CW-11).</summary>
    public double GainDb { get; init; }

    /// <summary>Couleur choisie pour la case, <c>null</c> = couleur de la catégorie (CW-11).</summary>
    public string? Color { get; init; }

    /// <summary>La case baisse les lecteurs A/B et les cartouches tant qu'elle joue (CW-13).</summary>
    public bool Ducks { get; init; }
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

    private sealed class PresenterRow
    {
        public long Id { get; set; }
        public long Position { get; set; }
        public string Name { get; set; } = "";

        public CartPresenter ToPresenter() => new(Id, (int)Position, Name);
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
        public double GainDb { get; set; }
        public string? Color { get; set; }
        public long Ducks { get; set; }

        public CartSlot ToSlot() => new((int)GridRow, (int)GridColumn, MediaId, Path, Title, Artist,
            TimeSpan.FromTicks(DurationTicks), CategoryColor, (CartButtonMode)ButtonMode)
        {
            Loudness = new(LoudnessLufs, PeakDbfs),
            Lane = (CartLane)Lane,
            ExclusiveGroup = (int)ExclusiveGroup,
            GainDb = GainDb,
            Color = Color,
            Ducks = Ducks != 0
        };
    }

    // ---- Profils animateur (CW-09) ----

    public Task<List<CartPresenter>> ListPresentersAsync(CancellationToken token) =>
        database.RunAsync(connection => connection.Query<PresenterRow>("""
            SELECT id AS Id, position AS Position, name AS Name FROM presenter ORDER BY position, id
            """).Select(row => row.ToPresenter()).AsList(), token);

    /// <summary>Crée le profil avec une première page, dans la même transaction : un profil sans page ne s'afficherait pas.</summary>
    public Task<CartPresenter> AddPresenterAsync(string name, string firstPageName, CancellationToken token) =>
        database.RunAsync(connection =>
        {
            string checkedName = CheckName(name);
            string checkedPage = CheckName(firstPageName);
            using var transaction = connection.BeginTransaction();
            PresenterRow row;
            try
            {
                row = connection.QuerySingle<PresenterRow>("""
                    INSERT INTO presenter(position, name)
                    VALUES ((SELECT COALESCE(MAX(position), -1) + 1 FROM presenter), @checkedName)
                    RETURNING id AS Id, position AS Position, name AS Name
                    """, new { checkedName }, transaction);
            }
            catch (Microsoft.Data.Sqlite.SqliteException exception) when (IsUniqueViolation(exception))
            {
                throw new ArgumentException("Presenter name already used.", nameof(name), exception);
            }
            connection.Execute("INSERT INTO cart_page(position, name, presenter_id) VALUES (0, @checkedPage, @Id)",
                new { checkedPage, row.Id }, transaction);
            token.ThrowIfCancellationRequested();
            transaction.Commit();
            return row.ToPresenter();
        }, token);

    public Task<bool> RenamePresenterAsync(long id, string name, CancellationToken token) =>
        database.RunAsync(connection =>
        {
            string checkedName = CheckName(name);
            try
            {
                return connection.Execute("UPDATE presenter SET name = @checkedName WHERE id = @id",
                    new { checkedName, id }) == 1;
            }
            catch (Microsoft.Data.Sqlite.SqliteException exception) when (IsUniqueViolation(exception))
            {
                throw new ArgumentException("Presenter name already used.", nameof(name), exception);
            }
        }, token);

    /// <summary>Supprime le profil et ses pages. Le dernier profil ne peut pas être supprimé.</summary>
    public Task<bool> DeletePresenterAsync(long id, CancellationToken token) =>
        database.RunAsync(connection =>
        {
            using var transaction = connection.BeginTransaction();
            if (connection.ExecuteScalar<long>("SELECT COUNT(*) FROM presenter", transaction: transaction) <= 1)
                throw new InvalidOperationException("The last presenter cannot be deleted.");
            int deleted = connection.Execute("DELETE FROM presenter WHERE id = @id", new { id }, transaction);
            token.ThrowIfCancellationRequested();
            transaction.Commit();
            return deleted == 1;
        }, token);

    // ---- Pages ----

    /// <summary>Pages du premier profil (celui d'avant CW-09) : l'appli passe par la surcharge avec profil.</summary>
    public Task<List<CartPage>> ListPagesAsync(CancellationToken token) =>
        database.RunAsync(connection => connection.Query<PageRow>(
            PageSelect + " WHERE presenter_id = (SELECT id FROM presenter ORDER BY position, id LIMIT 1) ORDER BY position, id")
            .Select(row => row.ToPage()).AsList(), token);

    public Task<List<CartPage>> ListPagesAsync(long presenterId, CancellationToken token) =>
        database.RunAsync(connection => connection.Query<PageRow>(
            PageSelect + " WHERE presenter_id = @presenterId ORDER BY position, id", new { presenterId })
            .Select(row => row.ToPage()).AsList(), token);

    /// <summary>Ajoute une page au premier profil.</summary>
    public Task<CartPage> AddPageAsync(string name, CancellationToken token) =>
        database.RunAsync(connection => AddPage(connection,
            connection.ExecuteScalar<long>("SELECT id FROM presenter ORDER BY position, id LIMIT 1"), name), token);

    public Task<CartPage> AddPageAsync(long presenterId, string name, CancellationToken token) =>
        database.RunAsync(connection => AddPage(connection, presenterId, name), token);

    private static CartPage AddPage(Microsoft.Data.Sqlite.SqliteConnection connection, long presenterId, string name)
    {
        string checkedName = CheckName(name);
        if (connection.ExecuteScalar<long>("SELECT COUNT(*) FROM presenter WHERE id = @presenterId", new { presenterId }) != 1)
            throw new ArgumentException("Unknown presenter.", nameof(presenterId));
        var row = connection.QuerySingle<PageRow>("""
            INSERT INTO cart_page(position, name, presenter_id)
            VALUES ((SELECT COALESCE(MAX(position), -1) + 1 FROM cart_page WHERE presenter_id = @presenterId),
                    @checkedName, @presenterId)
            RETURNING id AS Id, position AS Position, name AS Name,
                      grid_columns AS GridColumns, grid_rows AS GridRows
            """, new { checkedName, presenterId });
        return row.ToPage();
    }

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

    /// <summary>Supprime la page et ses affectations. La dernière page de son profil ne peut pas être supprimée.</summary>
    public Task<bool> DeletePageAsync(long id, CancellationToken token) =>
        database.RunAsync(connection =>
        {
            using var transaction = connection.BeginTransaction();
            if (connection.ExecuteScalar<long>("""
                SELECT COUNT(*) FROM cart_page
                WHERE presenter_id = (SELECT presenter_id FROM cart_page WHERE id = @id)
                """, new { id }, transaction) <= 1)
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
                   b.lane AS Lane, b.exclusive_group AS ExclusiveGroup, b.gain_db AS GainDb, b.color AS Color,
                   b.ducks AS Ducks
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

    /// <summary>Change le gain d'une case déjà affectée (CW-11, de -24 à +6 dB). Faux si la case est vide.</summary>
    public Task<bool> SetGainAsync(long pageId, int row, int column, double gainDb, CancellationToken token) =>
        database.RunAsync(connection =>
        {
            if (!CartButtonGain.IsValid(gainDb))
                throw new ArgumentOutOfRangeException(nameof(gainDb), "Gain outside the allowed range.");
            return connection.Execute("""
                UPDATE cart_button SET gain_db = @gainDb
                WHERE page_id = @pageId AND grid_row = @row AND grid_column = @column
                """, new { gainDb, pageId, row, column }) == 1;
        }, token);

    /// <summary>La case atténue ou non les lecteurs A/B et les cartouches (CW-13). Faux si la case est vide.</summary>
    public Task<bool> SetDucksAsync(long pageId, int row, int column, bool ducks, CancellationToken token) =>
        database.RunAsync(connection => connection.Execute("""
            UPDATE cart_button SET ducks = @ducks
            WHERE page_id = @pageId AND grid_row = @row AND grid_column = @column
            """, new { ducks = ducks ? 1 : 0, pageId, row, column }) == 1, token);

    /// <summary>
    /// Change la couleur d'une case déjà affectée (CW-11) : une couleur de <see cref="CartPalette"/>, ou <c>null</c>
    /// pour reprendre celle de la catégorie. Faux si la case est vide.
    /// </summary>
    public Task<bool> SetColorAsync(long pageId, int row, int column, string? color, CancellationToken token) =>
        database.RunAsync(connection =>
        {
            string? stored = CartPalette.Normalize(color);
            return connection.Execute("""
                UPDATE cart_button SET color = @stored
                WHERE page_id = @pageId AND grid_row = @row AND grid_column = @column
                """, new { stored, pageId, row, column }) == 1;
        }, token);

    /// <summary>Vide la case : l'affectation, le mode, la voie, le groupe, le gain, la couleur et l'atténuation sont supprimés. Faux si elle était déjà vide.</summary>
    public Task<bool> ClearAsync(long pageId, int row, int column, CancellationToken token) =>
        database.RunAsync(connection => connection.Execute("""
            DELETE FROM cart_button WHERE page_id = @pageId AND grid_row = @row AND grid_column = @column
            """, new { pageId, row, column }) == 1, token);

    // ---- Import / export d'une page (CW-14) ----

    private sealed class ExportRow
    {
        public long GridRow { get; set; }
        public long GridColumn { get; set; }
        public string Title { get; set; } = "";
        public string? Artist { get; set; }
        public long DurationTicks { get; set; }
        public string? Isrc { get; set; }
        public string Path { get; set; } = "";
        public long ButtonMode { get; set; }
        public long Lane { get; set; }
        public long ExclusiveGroup { get; set; }
        public double GainDb { get; set; }
        public string? Color { get; set; }
        public long Ducks { get; set; }
    }

    private sealed class CandidateRow
    {
        public long Id { get; set; }
        public string Path { get; set; } = "";
        public string Title { get; set; } = "";
        public string? Artist { get; set; }
        public long DurationTicks { get; set; }
        public string? Isrc { get; set; }
    }

    /// <summary>La page et toutes ses affectations sous forme portable, ou <c>null</c> si elle n'existe pas.</summary>
    public Task<CartPageFile?> ExportPageAsync(long pageId, CancellationToken token) =>
        database.RunAsync(connection =>
        {
            var page = connection.QuerySingleOrDefault<PageRow>(PageSelect + " WHERE id = @pageId", new { pageId });
            if (page is null)
                return null;
            var cells = connection.Query<ExportRow>("""
                SELECT b.grid_row AS GridRow, b.grid_column AS GridColumn, m.title AS Title, m.artist AS Artist,
                       m.duration_ticks AS DurationTicks, m.isrc AS Isrc, m.path AS Path, b.button_mode AS ButtonMode,
                       b.lane AS Lane, b.exclusive_group AS ExclusiveGroup, b.gain_db AS GainDb, b.color AS Color,
                       b.ducks AS Ducks
                FROM cart_button b
                JOIN media m ON m.id = b.media_id
                WHERE b.page_id = @pageId
                ORDER BY b.grid_row, b.grid_column
                """, new { pageId }).Select(row => new CartPageCell((int)row.GridRow, (int)row.GridColumn,
                    new CartPageMedia(row.Title, row.Artist, row.DurationTicks, row.Isrc, row.Path),
                    (CartButtonMode)row.ButtonMode, (CartLane)row.Lane, (int)row.ExclusiveGroup, row.GainDb, row.Color,
                    row.Ducks != 0)).ToList();
            return new CartPageFile(page.Name, (int)page.GridColumns, (int)page.GridRows, cells);
        }, token);

    /// <summary>Tous les médias de la médiathèque, pour rapprocher les cases d'une page importée.</summary>
    public Task<List<CartMediaCandidate>> ListCandidatesAsync(CancellationToken token) =>
        database.RunAsync(connection => connection.Query<CandidateRow>("""
            SELECT id AS Id, path AS Path, title AS Title, artist AS Artist, duration_ticks AS DurationTicks, isrc AS Isrc
            FROM media
            """).Select(row => new CartMediaCandidate(row.Id, row.Path, row.Title, row.Artist, row.DurationTicks, row.Isrc))
            .AsList(), token);

    /// <summary>
    /// Crée une nouvelle page chez ce profil avec les affectations du plan, en une transaction. Un nom déjà pris
    /// devient « Nom (2) », « Nom (3) »... La page existante n'est jamais modifiée.
    /// </summary>
    public Task<CartPage> ImportPageAsync(long presenterId, CartPageImportPlan plan, CancellationToken token) =>
        database.RunAsync(connection =>
        {
            using var transaction = connection.BeginTransaction();
            if (connection.ExecuteScalar<long>("SELECT COUNT(*) FROM presenter WHERE id = @presenterId",
                new { presenterId }, transaction) != 1)
                throw new ArgumentException("Unknown presenter.", nameof(presenterId));
            var taken = connection.Query<string>("SELECT name FROM cart_page WHERE presenter_id = @presenterId",
                new { presenterId }, transaction).ToHashSet(StringComparer.OrdinalIgnoreCase);
            string name = UniqueName(CheckName(plan.Name), taken);
            var row = connection.QuerySingle<PageRow>("""
                INSERT INTO cart_page(position, name, presenter_id, grid_columns, grid_rows)
                VALUES ((SELECT COALESCE(MAX(position), -1) + 1 FROM cart_page WHERE presenter_id = @presenterId),
                        @name, @presenterId, @Columns, @Rows)
                RETURNING id AS Id, position AS Position, name AS Name,
                          grid_columns AS GridColumns, grid_rows AS GridRows
                """, new { name, presenterId, plan.Layout.Columns, plan.Layout.Rows }, transaction);
            foreach (var cell in plan.Assignments)
            {
                if (!plan.Layout.Contains(cell.Row, cell.Column) || !CartButtonGain.IsValid(cell.GainDb) ||
                    !CartExclusiveGroup.IsValid(cell.ExclusiveGroup) || !Enum.IsDefined(cell.Mode) || !Enum.IsDefined(cell.Lane))
                    throw new ArgumentException("Invalid assignment.", nameof(plan));
                connection.Execute("""
                    INSERT INTO cart_button(page_id, grid_row, grid_column, media_id, button_mode, lane, exclusive_group,
                                            gain_db, color, ducks)
                    VALUES (@pageId, @Row, @Column, @MediaId, @mode, @lane, @ExclusiveGroup, @GainDb, @stored, @ducks)
                    """, new
                {
                    pageId = row.Id,
                    cell.Row,
                    cell.Column,
                    cell.MediaId,
                    mode = (int)cell.Mode,
                    lane = (int)cell.Lane,
                    cell.ExclusiveGroup,
                    cell.GainDb,
                    stored = CartPalette.Normalize(cell.Color),
                    ducks = cell.Ducks ? 1 : 0
                }, transaction);
            }
            token.ThrowIfCancellationRequested();
            transaction.Commit();
            return row.ToPage();
        }, token);

    private static string UniqueName(string name, HashSet<string> taken)
    {
        if (!taken.Contains(name))
            return name;
        for (int n = 2; ; n++)
        {
            string suffix = $" ({n})";
            string candidate = (name.Length + suffix.Length > MaxNameLength ? name[..(MaxNameLength - suffix.Length)] : name) + suffix;
            if (!taken.Contains(candidate))
                return candidate;
        }
    }

    private const int SqliteConstraintUnique = 2067;

    private static bool IsUniqueViolation(Microsoft.Data.Sqlite.SqliteException exception) =>
        exception.SqliteExtendedErrorCode == SqliteConstraintUnique;

    private static string CheckName(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        name = name.Trim();
        if (name.Length > MaxNameLength)
            throw new ArgumentException("Name too long.", nameof(name));
        return name;
    }
}
