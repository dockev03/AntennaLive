using System.Resources;

namespace AntennaLive.App;

public static class IntegrationText
{
    private static readonly ResourceManager Resources = new("AntennaLive.App.IntegrationText", typeof(IntegrationText).Assembly);
    public static string Title => Get(nameof(Title));
    public static string EnableAzuraCast => Get(nameof(EnableAzuraCast));
    public static string EnableOnAirDesk => Get(nameof(EnableOnAirDesk));
    public static string Address => Get(nameof(Address));
    public static string Token => Get(nameof(Token));
    public static string TokenSaved => Get(nameof(TokenSaved));
    public static string InvalidInput => Get(nameof(InvalidInput));
    public static string LoadError => Get(nameof(LoadError));
    public static string InvalidSettings => Get(nameof(InvalidSettings));
    public static string Standalone => Get(nameof(Standalone));
    public static string StandaloneDetail => Get(nameof(StandaloneDetail));
    public static string Disabled => Get(nameof(Disabled));
    public static string DisabledDetail => Get(nameof(DisabledDetail));
    public static string Pending => Get(nameof(Pending));
    public static string OnAirDeskPending => Get(nameof(OnAirDeskPending));
    public static string Connecting => Get(nameof(Connecting));
    public static string ConnectingDetail => Get(nameof(ConnectingDetail));
    public static string Connected => Get(nameof(Connected));
    public static string ConnectedDetail => Get(nameof(ConnectedDetail));
    public static string Offline => Get(nameof(Offline));
    public static string OfflineDetail => Get(nameof(OfflineDetail));
    public static string AlreadyRunning => Get(nameof(AlreadyRunning));
    public static string PublishCatalog => Get(nameof(PublishCatalog));
    public static string ShareNotes => Get(nameof(ShareNotes));
    public static string ShareNotesHint => Get(nameof(ShareNotesHint));
    public static string CatalogWithoutNotes => Get(nameof(CatalogWithoutNotes));
    public static string CatalogPending => Get(nameof(CatalogPending));
    public static string CatalogPublished => Get(nameof(CatalogPublished));
    public static string CatalogOffline => Get(nameof(CatalogOffline));
    public static string CatalogUnsupported => Get(nameof(CatalogUnsupported));
    public static string CatalogRefused => Get(nameof(CatalogRefused));
    public static string CatalogOutOfBounds => Get(nameof(CatalogOutOfBounds));

    private static string Get(string name) => Resources.GetString(name)!;
}
