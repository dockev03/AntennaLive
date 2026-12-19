using AntennaLive.Core;
using Dapper;

namespace AntennaLive.Data;

public sealed record CartridgeSlot(int Slot, long MediaId, string Path, string Title, string? Artist,
    TimeSpan Duration, string? CategoryColor)
{
    /// <summary>Mesures pour la normalisation à la lecture (MED-10).</summary>
    public MediaLoudness Loudness { get; init; }

    /// <summary>Éléments en attente derrière le titre courant (CAR-07).</summary>
    public int QueueLength { get; init; }
}

/// <summary>Un élément de la file d'attente d'une cartouche (CAR-07).</summary>
public sealed record CartridgeQueueEntry(long Id, long MediaId, string Title, string? Artist, TimeSpan Duration);

/// <summary>Réglages d'une cartouche : boucle (CAR-09) et chargement automatique du suivant (CAR-08).</summary>
public readonly record struct CartridgeOptions(bool Loop, bool AutoNext);

public sealed class CartridgeRepository(StudioDatabase database)
{
    public const int MaxSlots = 8;

    /// <summary>Éléments au plus derrière le titre courant d'une cartouche.</summary>
    public const int MaxQueue = 10;

    private sealed class SlotRow
    {
        public long Slot { get; set; }
        public long MediaId { get; set; }
        public string Path { get; set; } = "";
        public string Title { get; set; } = "";
        public string? Artist { get; set; }
        public long DurationTicks { get; set; }
        public string? CategoryColor { get; set; }
        public double? LoudnessLufs { get; set; }
        public double? PeakDbfs { get; set; }
        public long QueueLength { get; set; }

        public CartridgeSlot ToSlot() => new((int)Slot, MediaId, Path, Title, Artist,
            TimeSpan.FromTicks(DurationTicks), CategoryColor)
        { Loudness = new(LoudnessLufs, PeakDbfs), QueueLength = (int)QueueLength };
    }

    private sealed class QueueRow
    {
        public long Id { get; set; }
        public long MediaId { get; set; }
        public string Title { get; set; } = "";
        public string? Artist { get; set; }
        public long DurationTicks { get; set; }
    }

    private const string SlotSelect = """
        SELECT s.slot AS Slot, m.id AS MediaId, m.path AS Path, m.title AS Title, m.artist AS Artist,
               m.duration_ticks AS DurationTicks, m.loudness_lufs AS LoudnessLufs, m.peak_dbfs AS PeakDbfs, c.color AS CategoryColor,
               (SELECT count(*) FROM cartridge_queue q WHERE q.slot = s.slot) AS QueueLength
        FROM cartridge_slot s
        JOIN media m ON m.id = s.media_id
        LEFT JOIN category c ON c.id = m.category_id
        """;

    /// <summary>Les cartouches affectées. Une cartouche dont le média a été supprimé n'apparaît plus.</summary>
    public Task<List<CartridgeSlot>> ListAsync(CancellationToken token) =>
        database.RunAsync(connection => connection.Query<SlotRow>(SlotSelect + " ORDER BY s.slot")
            .Select(row => row.ToSlot()).AsList(), token);

    public Task AssignAsync(int slot, long mediaId, CancellationToken token) =>
        database.RunAsync(connection =>
        {
            CheckSlot(slot);
            using var transaction = connection.BeginTransaction();
            connection.Execute("""
                INSERT INTO cartridge_slot(slot, media_id) VALUES (@slot, @mediaId)
                ON CONFLICT(slot) DO UPDATE SET media_id = excluded.media_id
                """, new { slot, mediaId }, transaction);
            transaction.Commit();
            return true;
        }, token);

    /// <summary>Vide la cartouche et sa file. Faux si elle était déjà vide.</summary>
    public Task<bool> ClearAsync(int slot, CancellationToken token) =>
        database.RunAsync(connection =>
        {
            CheckSlot(slot);
            using var transaction = connection.BeginTransaction();
            connection.Execute("DELETE FROM cartridge_queue WHERE slot = @slot", new { slot }, transaction);
            bool cleared = connection.Execute("DELETE FROM cartridge_slot WHERE slot = @slot", new { slot }, transaction) == 1;
            transaction.Commit();
            return cleared;
        }, token);

    /// <summary>Les éléments en attente, dans l'ordre de lecture.</summary>
    public Task<List<CartridgeQueueEntry>> ListQueueAsync(int slot, CancellationToken token) =>
        database.RunAsync(connection =>
        {
            CheckSlot(slot);
            return connection.Query<QueueRow>("""
                SELECT q.id AS Id, m.id AS MediaId, m.title AS Title, m.artist AS Artist, m.duration_ticks AS DurationTicks
                FROM cartridge_queue q JOIN media m ON m.id = q.media_id
                WHERE q.slot = @slot ORDER BY q.position, q.id
                """, new { slot })
                .Select(row => new CartridgeQueueEntry(row.Id, row.MediaId, row.Title, row.Artist, TimeSpan.FromTicks(row.DurationTicks)))
                .AsList();
        }, token);

    /// <summary>Ajoute en fin de file. Faux si la cartouche est vide ou si la file est pleine.</summary>
    public Task<bool> EnqueueAsync(int slot, long mediaId, CancellationToken token) =>
        database.RunAsync(connection =>
        {
            CheckSlot(slot);
            using var transaction = connection.BeginTransaction();
            bool added = connection.Execute("""
                INSERT INTO cartridge_queue(slot, position, media_id)
                SELECT @slot, COALESCE((SELECT max(position) + 1 FROM cartridge_queue WHERE slot = @slot), 0), @mediaId
                WHERE EXISTS (SELECT 1 FROM cartridge_slot WHERE slot = @slot AND media_id IS NOT NULL)
                  AND (SELECT count(*) FROM cartridge_queue WHERE slot = @slot) < @max
                """, new { slot, mediaId, max = MaxQueue }, transaction) == 1;
            transaction.Commit();
            return added;
        }, token);

    public Task<bool> RemoveFromQueueAsync(int slot, long entryId, CancellationToken token) =>
        database.RunAsync(connection =>
        {
            CheckSlot(slot);
            return connection.Execute("DELETE FROM cartridge_queue WHERE id = @entryId AND slot = @slot", new { entryId, slot }) == 1;
        }, token);

    /// <summary>Décale un élément d'un cran vers le début (delta -1) ou la fin (delta +1) de la file.</summary>
    public Task<bool> MoveInQueueAsync(int slot, long entryId, int delta, CancellationToken token) =>
        database.RunAsync(connection =>
        {
            CheckSlot(slot);
            using var transaction = connection.BeginTransaction();
            var order = connection.Query<long>("SELECT id FROM cartridge_queue WHERE slot = @slot ORDER BY position, id",
                new { slot }, transaction).AsList();
            int from = order.IndexOf(entryId);
            int to = from + Math.Sign(delta);
            if (from < 0 || to < 0 || to >= order.Count)
                return false;
            (order[from], order[to]) = (order[to], order[from]);
            for (int position = 0; position < order.Count; position++)
                connection.Execute("UPDATE cartridge_queue SET position = @position WHERE id = @id",
                    new { position, id = order[position] }, transaction);
            transaction.Commit();
            return true;
        }, token);

    /// <summary>
    /// Fin du titre courant (CAR-08) : le premier élément de la file prend sa place ; sans suivant, la cartouche est éjectée.
    /// Retourne la cartouche telle qu'elle est maintenant, ou null si elle est vide.
    /// </summary>
    public Task<CartridgeSlot?> AdvanceAsync(int slot, CancellationToken token) =>
        database.RunAsync(connection =>
        {
            CheckSlot(slot);
            using var transaction = connection.BeginTransaction();
            var next = connection.QueryFirstOrDefault<QueueRow>("""
                SELECT id AS Id, media_id AS MediaId FROM cartridge_queue WHERE slot = @slot ORDER BY position, id LIMIT 1
                """, new { slot }, transaction);
            if (next is not null)
            {
                connection.Execute("UPDATE cartridge_slot SET media_id = @MediaId WHERE slot = @slot", new { next.MediaId, slot }, transaction);
                connection.Execute("DELETE FROM cartridge_queue WHERE id = @Id", new { next.Id }, transaction);
            }
            else
                connection.Execute("DELETE FROM cartridge_slot WHERE slot = @slot", new { slot }, transaction);
            transaction.Commit();
            return connection.Query<SlotRow>(SlotSelect + " WHERE s.slot = @slot", new { slot }).FirstOrDefault()?.ToSlot();
        }, token);

    public Task<Dictionary<int, CartridgeOptions>> ListOptionsAsync(CancellationToken token) =>
        database.RunAsync(connection => connection
            .Query<(long Slot, long Looping, long AutoNext)>("SELECT slot, looping, auto_next FROM cartridge_option")
            .ToDictionary(row => (int)row.Slot, row => new CartridgeOptions(row.Looping == 1, row.AutoNext == 1)), token);

    public Task SetOptionsAsync(int slot, CartridgeOptions options, CancellationToken token) =>
        database.RunAsync(connection =>
        {
            CheckSlot(slot);
            connection.Execute("""
                INSERT INTO cartridge_option(slot, looping, auto_next) VALUES (@slot, @looping, @autoNext)
                ON CONFLICT(slot) DO UPDATE SET looping = excluded.looping, auto_next = excluded.auto_next
                """, new { slot, looping = options.Loop ? 1 : 0, autoNext = options.AutoNext ? 1 : 0 });
            return true;
        }, token);

    private static void CheckSlot(int slot)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(slot, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(slot, MaxSlots);
    }
}
