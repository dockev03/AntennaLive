using AntennaLive.Core;
using Dapper;

namespace AntennaLive.Data;

public sealed record CartridgeSlot(int Slot, long MediaId, string Path, string Title, string? Artist,
    TimeSpan Duration, string? CategoryColor)
{
    /// <summary>Mesures pour la normalisation à la lecture (MED-10).</summary>
    public MediaLoudness Loudness { get; init; }
}

public sealed class CartridgeRepository(StudioDatabase database)
{
    public const int MaxSlots = 8;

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

        public CartridgeSlot ToSlot() => new((int)Slot, MediaId, Path, Title, Artist,
            TimeSpan.FromTicks(DurationTicks), CategoryColor)
        { Loudness = new(LoudnessLufs, PeakDbfs) };
    }

    /// <summary>Les cartouches affectées. Une cartouche dont le média a été supprimé n'apparaît plus.</summary>
    public Task<List<CartridgeSlot>> ListAsync(CancellationToken token) =>
        database.RunAsync(connection => connection.Query<SlotRow>("""
            SELECT s.slot AS Slot, m.id AS MediaId, m.path AS Path, m.title AS Title, m.artist AS Artist,
                   m.duration_ticks AS DurationTicks, m.loudness_lufs AS LoudnessLufs, m.peak_dbfs AS PeakDbfs, c.color AS CategoryColor
            FROM cartridge_slot s
            JOIN media m ON m.id = s.media_id
            LEFT JOIN category c ON c.id = m.category_id
            ORDER BY s.slot
            """).Select(row => row.ToSlot()).AsList(), token);

    public Task AssignAsync(int slot, long mediaId, CancellationToken token) =>
        database.RunAsync(connection =>
        {
            CheckSlot(slot);
            connection.Execute("""
                INSERT INTO cartridge_slot(slot, media_id) VALUES (@slot, @mediaId)
                ON CONFLICT(slot) DO UPDATE SET media_id = excluded.media_id
                """, new { slot, mediaId });
            return true;
        }, token);

    /// <summary>Vide la cartouche. Faux si elle était déjà vide.</summary>
    public Task<bool> ClearAsync(int slot, CancellationToken token) =>
        database.RunAsync(connection =>
        {
            CheckSlot(slot);
            return connection.Execute("DELETE FROM cartridge_slot WHERE slot = @slot", new { slot }) == 1;
        }, token);

    private static void CheckSlot(int slot)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(slot, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(slot, MaxSlots);
    }
}
