namespace AntennaLive.Remote;

/// <summary>Titre en cours. <see cref="RemainingMs"/> est nul si rien n'est en lecture.</summary>
public sealed record RemoteTrack(string Title, string? Artist, long DurationMs, long? RemainingMs = null, bool Paused = false);

/// <summary>Ligne à venir du conducteur : ni note, ni commentaire, ni chemin de fichier.</summary>
public sealed record RemoteRow(string Badge, string Title, string? Artist, string Duration, string Estimate);

public sealed record RemoteCell(int Row, int Column, long MediaId, string Title, string? Artist, string Color, long DurationMs,
    bool Playing, long RemainingMs, double Progress);

public sealed record RemotePage(string Name, int Columns, int Rows, IReadOnlyList<RemoteCell> Cells);

/// <summary>Instantané immuable publié par l'interface du studio. Le serveur ne lit rien d'autre.</summary>
public sealed record RemoteSnapshot(string Station, string Clock, bool Live, bool? MicrophoneOpen, bool Rehearsal,
    RemoteTrack? Current, RemoteTrack? Next, IReadOnlyList<RemoteRow> Upcoming, IReadOnlyDictionary<long, RemotePage> Pages)
{
    public static RemoteSnapshot Empty { get; } = new("", "", false, null, false, null, null, [], new Dictionary<long, RemotePage>());
}

public enum RemoteResult
{
    Done,
    /// <summary>La case ne porte plus le son affiché sur la tablette.</summary>
    Changed,
    /// <summary>Le studio n'a pas traité la commande à temps : elle est abandonnée, jamais jouée en retard.</summary>
    Late,
    Panic,
    Refused
}

/// <summary>Seules commandes que la télécommande peut donner (ANI-10, ADR-76).</summary>
public interface IRemoteStudio
{
    RemoteSnapshot Snapshot { get; }
    Task<RemoteResult> PressAsync(long pageId, int row, int column, long mediaId, CancellationToken token);
    /// <summary>Arrête la case si c'est bien elle qui joue ; les autres sons ne sont jamais touchés.</summary>
    Task<RemoteResult> StopAsync(long pageId, int row, int column, long mediaId, CancellationToken token);
}
