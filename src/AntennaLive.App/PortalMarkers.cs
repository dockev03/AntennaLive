using AntennaLive.Data;

namespace AntennaLive.App;

/// <summary>Marqueur noté, dont le libellé n'est pas encore validé. <paramref name="Written"/> : écriture sur disque.</summary>
internal sealed record MarkerDraft(Guid Id, DateTimeOffset At, Task Written);

/// <summary>
/// Marqueurs (POR-15, ADR-90) : l'instant et l'identifiant sont figés au clic et écrits aussitôt sur disque, le libellé
/// vient après. <see cref="PortalReporter"/> les envoie.
/// </summary>
internal sealed class PortalMarkers(PortalNoticeRepository notices, PortalPreferences preferences, AsRunService journal,
    TimeProvider time)
{
    /// <summary>Nul sans portail associé. N'attend pas la base.</summary>
    public MarkerDraft? Place()
    {
        if (preferences.Current is not { IsPaired: true, Address: { } address })
            return null;
        var id = Guid.NewGuid();
        // À la milliseconde : le corps renvoyé après un redémarrage est identique.
        var at = DateTimeOffset.FromUnixTimeMilliseconds(time.GetUtcNow().ToUnixTimeMilliseconds());
        return new(id, at, notices.AddMarkerAsync(id, address.AbsoluteUri, journal.Session, at, CancellationToken.None));
    }

    /// <summary>Libellé validé, ou abandonné (<paramref name="label"/> nul ou vide) : le marqueur peut partir.</summary>
    public async Task ReleaseAsync(MarkerDraft draft, string? label, CancellationToken token)
    {
        await draft.Written.ConfigureAwait(false);
        await notices.ReleaseMarkerAsync(draft.Id, Clip(label), token).ConfigureAwait(false);
    }

    internal static string? Clip(string? label)
    {
        label = label?.Trim();
        if (string.IsNullOrEmpty(label))
            return null;
        if (label.Length <= PortalNoticeRepository.MaxLabel)
            return label;
        int end = PortalNoticeRepository.MaxLabel;
        if (char.IsHighSurrogate(label[end - 1]))
            end--;
        return label[..end];
    }
}
