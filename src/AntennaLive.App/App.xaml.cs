using System.IO;
using System.Windows;
using AntennaLive.Audio;
using AntennaLive.Core;
using AntennaLive.Data;
using AntennaLive.Integrations.AzuraCast;
using AntennaLive.Integrations.OnAirDesk;
using AntennaLive.Integrations.Portal;
using AntennaLive.Integrations.X32;
using AntennaLive.Library;
using AntennaLive.Remote;
using AntennaLive.Supervisor;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Serilog;

namespace AntennaLive.App;

public partial class App : Application
{
    private IHost? host;
    private Mutex? studioInstance;
    private sealed class LocalClock : IClock
    {
        public DateTimeOffset Now => DateTimeOffset.Now;
        public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
    }

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        try
        {
            if (!e.Args.Contains(StudioProcessContract.SupervisedArgument, StringComparer.Ordinal))
            {
                StudioStartup.LaunchSupervisor();
                Shutdown();
                return;
            }

            studioInstance = StudioInstance.TryAcquire();
            if (studioInstance is null)
            {
                MessageBox.Show(IntegrationText.AlreadyRunning, Strings.Title, MessageBoxButton.OK, MessageBoxImage.Information);
                Shutdown();
                return;
            }
            var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "AntennaLive");
            if (!await Task.Run(() => StudioRestore.ApplyPending(directory)))
                MessageBox.Show(MaintenanceText.RestoreRolledBack, Strings.Title, MessageBoxButton.OK, MessageBoxImage.Warning);
            var charter = await StationCharter.LoadAsync(directory, Strings.Title, CancellationToken.None);
            host = BuildHost(Path.Combine(directory, "logs"), Path.Combine(directory, StudioBackup.DatabaseName),
                charter.Identity, directory);
            foreach (var field in charter.Ignored)
                Log.Warning("Charte de la station : champ {Field} ignoré", field);
            await host.Services.GetRequiredService<StudioDatabase>().InitializeAsync(CancellationToken.None);
            // Avant toute fenêtre : les ressources statiques se figent au chargement. L'apparence vient de la base (PER-04).
            var appearance = new AppearancePreferences(host.Services.GetRequiredService<SettingRepository>());
            if (!await appearance.LoadAsync(CancellationToken.None))
                Log.Warning("Réglage d'apparence illisible : thème sombre, police à 100 %");
            ThemeApplier.Apply(Resources, charter.Identity, appearance.Current);
            // Langue et mode simplifié, lus au même endroit : les textes et le marquage se figent au chargement des fenêtres (PER-09, PER-10).
            var language = new LanguagePreferences(host.Services.GetRequiredService<SettingRepository>());
            if (!await language.LoadAsync(CancellationToken.None))
                Log.Warning("Réglage de langue illisible : interface en français");
            UiLanguages.Apply(language.Current);
            var simplified = new SimplifiedPreferences(host.Services.GetRequiredService<SettingRepository>());
            if (!await simplified.LoadAsync(CancellationToken.None))
                Log.Warning("Réglage du mode simplifié illisible : mode complet");
            SimplifiedView.Enabled = simplified.Enabled;
            // Qui ouvre le studio (PER-08) : avant toute fenêtre d'antenne. Fermer ce dialogue ne doit pas arrêter l'application.
            var access = host.Services.GetRequiredService<AccessService>();
            await access.LoadAsync(CancellationToken.None);
            await access.ApplyResetFlagAsync(directory, CancellationToken.None);
            AccessService.Current = access;
            var wallPreferences = new CartWallPreferences(host.Services.GetRequiredService<SettingRepository>());
            await wallPreferences.LoadAsync(CancellationToken.None);
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            if (!await access.OpenSessionAsync(null, allowCancel: false, wallPreferences, CancellationToken.None))
            {
                Shutdown();
                return;
            }
            ShutdownMode = ShutdownMode.OnLastWindowClose;
            host.Services.GetRequiredService<StudioPlayers>().SetMediaValidity(
                await host.Services.GetRequiredService<MediaRepository>().ListValidityAsync(CancellationToken.None));
            // Chroniques périmées ou retirées : non lançables dès le démarrage, même hors ligne (POR-08).
            host.Services.GetRequiredService<StudioPlayers>().SetPortalSounds(
                await host.Services.GetRequiredService<PortalLibraryRepository>().ListGatesAsync(CancellationToken.None));
            var integrations = host.Services.GetRequiredService<IntegrationPreferences>();
            await integrations.LoadAsync(CancellationToken.None);
            await host.Services.GetRequiredService<AzuraCastLibraryPreferences>().LoadAsync(CancellationToken.None);
            await host.Services.GetRequiredService<PortalPreferences>().LoadAsync(CancellationToken.None);
            var webhookPreferences = host.Services.GetRequiredService<WebhookPreferences>();
            await webhookPreferences.LoadAsync(CancellationToken.None);
            if (!await host.Services.GetRequiredService<H24ReturnPreferences>().LoadAsync(CancellationToken.None))
                Log.Warning("Réglage du retour H24 illisible : retour coupé");
            await host.Services.GetRequiredService<RemotePreferences>().LoadAsync(CancellationToken.None);
            await host.Services.GetRequiredService<HealthPreferences>().LoadAsync(CancellationToken.None);
            // Avant l'analyse de fond, qui lit le seuil de silence (MED-09), et avant le premier fichier ouvert (MED-10).
            if (!await host.Services.GetRequiredService<LoudnessPreferences>().LoadAsync(CancellationToken.None))
                Log.Warning("Réglages de loudness illisibles : valeurs par défaut appliquées");
            // Avant le premier fichier ouvert : le traitement par catégorie (AUD-14) se décide à l'ouverture.
            if (!await host.Services.GetRequiredService<ProcessingPreferences>().LoadAsync(CancellationToken.None))
                Log.Warning("Réglages de traitement audio illisibles : valeurs par défaut appliquées");
            MediaDecorations.Shared = host.Services.GetRequiredService<MediaDecorations>();
            host.Services.GetRequiredService<MicIntroLoop>();
            try
            {
                await host.Services.GetRequiredService<WatchedFolderService>().LoadAsync(CancellationToken.None);
            }
            catch (System.Text.Json.JsonException)
            {
                Log.Warning("Réglages des dossiers surveillés illisibles");
            }
            // Avant le premier état envoyé au portail (POR-16).
            await host.Services.GetRequiredService<PortalService>().Air.LoadAsync(CancellationToken.None);
            await host.StartAsync(CancellationToken.None);
            var window = host.Services.GetRequiredService<MainWindow>();
            window.InitializeIntegrations(integrations, host.Services.GetRequiredService<OnAirDeskSync>(),
                webhookPreferences, host.Services.GetRequiredService<WebhookService>(),
                host.Services.GetRequiredService<AzuraCastMonitor>(), host.Services.GetRequiredService<LiveMetadataSender>(),
                host.Services.GetRequiredService<StudioAir>(), host.Services.GetRequiredService<OnAirDeskCatalogSync>());
            window.InitializeOnAirDeskRundown(host.Services.GetRequiredService<IOnAirDeskRundownTransport>(),
                host.Services.GetRequiredService<OnAirDeskPlaySync>());
            window.InitializeOnAirDeskRegie(host.Services.GetRequiredService<OnAirDeskRegieSync>());
            window.InitializeRecorder(host.Services.GetRequiredService<RecorderViewModel>());
            var airBuffer = host.Services.GetRequiredService<AirBufferViewModel>();
            window.InitializeAirBuffer(airBuffer);
            window.InitializeAirReplay(host.Services.GetRequiredService<AirReplayViewModel>);
            window.InitializePortal(host.Services.GetRequiredService<PortalService>(),
                host.Services.GetRequiredService<PortalPreferences>(), host.Services.GetRequiredService<PortalReporter>(),
                host.Services.GetRequiredService<PortalInboxService>(), host.Services.GetRequiredService<PortalMarkers>());
            window.InitializePortalLibrary(host.Services.GetRequiredService<PortalLibraryRepository>(),
                host.Services.GetRequiredService<MediaRepository>());
            window.InitializeH24Return(host.Services.GetRequiredService<H24ReturnService>(),
                host.Services.GetRequiredService<H24ReturnPreferences>(), host.Services.GetRequiredService<X32Preferences>());
            window.InitializeAccess(access, wallPreferences);
            window.InitializeRemote(host.Services.GetRequiredService<RemoteControlService>(),
                host.Services.GetRequiredService<RemoteStudioBridge>(), host.Services.GetRequiredService<RemotePreferences>(),
                host.Services.GetRequiredService<RemoteAccess>());
            window.InitializeHealth(host.Services.GetRequiredService<HealthService>(),
                host.Services.GetRequiredService<HealthPreferences>(), host.Services.GetRequiredService<HealthBoard>(),
                host.Services.GetRequiredService<X32StatusViewModel>(), host.Services.GetRequiredService<AzuraCastMonitor>());
            window.SupportArchive = host.Services.GetRequiredService<SupportArchive>();
            window.InitializeMaintenance(host.Services.GetRequiredService<StudioBackup>());
            await window.LoadSettingsAsync(CancellationToken.None);
            MainWindow = window;
            window.Show();
            await window.StartStudioAsync();
            await airBuffer.LoadAsync();
        }
        catch (Exception ex)
        {
            Log.Error("Échec du démarrage : {ErrorType}", ex.GetType().Name);
            MessageBox.Show(Strings.StartError, Strings.Title, MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(StudioProcessContract.StartupFailed);
        }
    }

    internal static IHost BuildHost(string directory, string databasePath, StationIdentity? station = null,
        string? maintenanceDirectory = null)
    {
        Directory.CreateDirectory(directory);
        var builder = Host.CreateEmptyApplicationBuilder(null);
        builder.Logging.ClearProviders();
        builder.Services.AddSerilog(config => config
            .WriteTo.File(Path.Combine(directory, "studio-.log"), rollingInterval: RollingInterval.Day,
                fileSizeLimitBytes: 10_000_000, rollOnFileSizeLimit: true, retainedFileCountLimit: 14,
                shared: true));
        builder.Services.AddSingleton(station ?? StationIdentity.Default(Strings.Title));
        builder.Services.AddSingleton<SecretProtector>();
        builder.Services.AddSingleton(new SupportArchive(directory));
        builder.Services.AddSingleton(new StudioDatabase(databasePath));
        builder.Services.AddSingleton<SettingRepository>();
        builder.Services.AddSingleton<CategoryRepository>();
        builder.Services.AddSingleton<MediaRepository>();
        builder.Services.AddSingleton<MediaNoteRepository>();
        builder.Services.AddSingleton<IncidentNoteRepository>();
        builder.Services.AddSingleton<MediaVersionRepository>();
        builder.Services.AddTransient<DuplicatesViewModel>();
        builder.Services.AddTransient<DuplicatesWindow>();
        builder.Services.AddSingleton<Func<DuplicatesWindow>>(services => services.GetRequiredService<DuplicatesWindow>);
        builder.Services.AddSingleton<MediaDecorations>();
        builder.Services.AddSingleton<AccessRepository>();
        builder.Services.AddSingleton<AccessService>();
        builder.Services.AddSingleton<CartWallRepository>();
        builder.Services.AddSingleton<CartridgeRepository>();
        builder.Services.AddSingleton<RundownRepository>();
        builder.Services.AddSingleton<ClockRepository>();
        builder.Services.AddSingleton<AsRunRepository>();
        builder.Services.AddSingleton<PortalPlayRepository>();
        builder.Services.AddSingleton(services =>
        {
            var journal = ActivatorUtilities.CreateInstance<AsRunService>(services);
            var portalPreferences = services.GetRequiredService<PortalPreferences>();
            journal.PortalAddress = () => portalPreferences.Current is { IsPaired: true, Address: { } address } ? address.AbsoluteUri : null;
            return journal;
        });
        builder.Services.AddHostedService(services => services.GetRequiredService<AsRunService>());
        builder.Services.AddSingleton<RundownStore>();
        builder.Services.AddTransient<CartridgePickerViewModel>();
        builder.Services.AddSingleton<Func<CartridgePickerViewModel>>(services => services.GetRequiredService<CartridgePickerViewModel>);
        builder.Services.AddSingleton<MediaImporter>();
        // Enregistreur rapide (CAR-10) : les fichiers restent à côté de la base.
        var recordings = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(databasePath))!, "recordings");
        builder.Services.AddSingleton<QuickRecorder>();
        builder.Services.AddSingleton(services => new RecorderViewModel(services.GetRequiredService<QuickRecorder>(),
            services.GetRequiredService<SettingRepository>(), services.GetRequiredService<CategoryRepository>(),
            services.GetRequiredService<MediaImporter>(), services.GetRequiredService<MediaRepository>(),
            services.GetRequiredService<IClock>(), recordings));
        // Tampon antenne (ANI-12) : heure du poste, jamais l'horloge décalée de la répétition.
        var airFolder = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(databasePath))!, "airbuffer");
        builder.Services.AddSingleton(_ => new AirBuffer(airFolder, new LocalClock()));
        builder.Services.AddSingleton<AirBufferViewModel>();
        // Réécoute antenne (ANI-13) : la source est remplaçable (archive du portail, ANI-14).
        builder.Services.AddSingleton<IAirSource>(_ => new LocalAirSource(airFolder));
        // Archive du portail (ANI-14) : proposée seulement à un studio associé.
        builder.Services.AddSingleton(services => new PortalAirSource(services.GetRequiredService<PortalPreferences>(),
            services.GetRequiredService<PortalClient>(), Path.Combine(airFolder, "portal")));
        builder.Services.AddTransient(services =>
        {
            var archive = services.GetRequiredService<PortalAirSource>();
            return new AirReplayViewModel(services.GetRequiredService<IAirSource>(),
                services.GetRequiredService<CategoryRepository>(), services.GetRequiredService<MediaImporter>(),
                services.GetRequiredService<MediaRepository>(), recordings, Path.Combine(airFolder, "preview"),
                new LocalClock(), archive.IsAvailable ? archive : null);
        });
        builder.Services.AddSingleton<ExplorerMediaDrop>();
        builder.Services.AddSingleton<PlaylistLoader>();
        builder.Services.AddSingleton<MediaCsvService>();
        builder.Services.AddSingleton<WatchedFolderService>();
        builder.Services.AddHostedService<WatchedFolderWorker>();
        builder.Services.AddSingleton(TimeProvider.System);
        // Horloge du studio décalable pour la répétition (CON-26) ; les tâches de fond gardent l'heure du poste.
        var studioClock = new RehearsalClock(new LocalClock());
        builder.Services.AddSingleton(studioClock);
        builder.Services.AddSingleton<IClock>(studioClock);
        if (maintenanceDirectory is not null)
        {
            builder.Services.AddSingleton(services =>
                new StudioBackup(maintenanceDirectory, services.GetRequiredService<StudioDatabase>()));
            builder.Services.AddHostedService(services => new StudioBackupSchedule(maintenanceDirectory,
                services.GetRequiredService<StudioBackup>(), new LocalClock(),
                services.GetRequiredService<TimeProvider>()));
        }
        builder.Services.AddHostedService<MediaAnalysisWorker>();
        builder.Services.AddTransient<LibraryViewModel>();
        builder.Services.AddTransient<LibraryWindow>();
        builder.Services.AddSingleton<Func<LibraryWindow>>(services => services.GetRequiredService<LibraryWindow>);
        builder.Services.AddSingleton<StudioPlayers>();
        builder.Services.AddSingleton<StudioOutput>();
        builder.Services.AddSingleton<RoutingSettings>();
        builder.Services.AddSingleton<FadePreferences>();
        builder.Services.AddSingleton<LoudnessPreferences>();
        builder.Services.AddSingleton<ProcessingPreferences>();
        builder.Services.AddSingleton<IX32Console, X32Client>();
        builder.Services.AddSingleton<X32Preferences>();
        builder.Services.AddSingleton<IntegrationPreferences>();
        builder.Services.AddSingleton<IOnAirDeskTransport, OnAirDeskHttpTransport>();
        builder.Services.AddSingleton<IOnAirDeskRundownTransport, OnAirDeskHttpTransport>();
        builder.Services.AddSingleton<IOnAirDeskCatalogTransport, OnAirDeskHttpTransport>();
        builder.Services.AddSingleton<IOnAirDeskRegieTransport, OnAirDeskHttpTransport>();
        // Liaison AzuraPortail (POR-01 à POR-03) : connecteur distinct d'OnAir-Desk, plan et copies à côté de la base.
        var portal = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(databasePath))!, "portal");
        builder.Services.AddSingleton<PortalPreferences>();
        builder.Services.AddSingleton(_ => new PortalClient());
        builder.Services.AddSingleton(new PortalPlanStore(portal));
        builder.Services.AddSingleton(new PortalMediaCache(Path.Combine(portal, "media")));
        builder.Services.AddSingleton<PortalLibraryRepository>();
        builder.Services.AddSingleton(new PortalRundownStore(portal));
        builder.Services.AddSingleton<PortalService>();
        builder.Services.AddHostedService(services => services.GetRequiredService<PortalService>());
        builder.Services.AddSingleton<PortalReporter>();
        builder.Services.AddHostedService(services => services.GetRequiredService<PortalReporter>());
        builder.Services.AddSingleton<PortalNoticeRepository>();
        builder.Services.AddSingleton(new PortalInboxStore(portal));
        builder.Services.AddSingleton<PortalInboxService>();
        builder.Services.AddHostedService(services => services.GetRequiredService<PortalInboxService>());
        builder.Services.AddSingleton<PortalMarkers>();
        builder.Services.AddSingleton<WebhookPreferences>();
        builder.Services.AddSingleton<WebhookService>();
        builder.Services.AddSingleton<OnAirDeskSync>();
        builder.Services.AddHostedService(services => services.GetRequiredService<OnAirDeskSync>());
        builder.Services.AddSingleton<OnAirDeskPlaySync>();
        builder.Services.AddHostedService(services => services.GetRequiredService<OnAirDeskPlaySync>());
        builder.Services.AddSingleton<OnAirDeskCatalogSync>();
        builder.Services.AddHostedService(services => services.GetRequiredService<OnAirDeskCatalogSync>());
        builder.Services.AddSingleton<OnAirDeskRegieSync>();
        builder.Services.AddHostedService(services => services.GetRequiredService<OnAirDeskRegieSync>());
        builder.Services.AddSingleton<IAzuraCastClient, AzuraCastHttpClient>();
        builder.Services.AddSingleton<AzuraCastMonitor>();
        builder.Services.AddHostedService(services => services.GetRequiredService<AzuraCastMonitor>());
        builder.Services.AddSingleton<RemoteDeviceRepository>();
        builder.Services.AddSingleton<RemoteAccess>();
        builder.Services.AddSingleton<RemotePreferences>();
        builder.Services.AddSingleton<RemoteStudioBridge>();
        builder.Services.AddSingleton<RemoteControlService>();
        builder.Services.AddHostedService(services => services.GetRequiredService<RemoteControlService>());
        builder.Services.AddSingleton<HealthPreferences>();
        builder.Services.AddSingleton<HealthBoard>();
        builder.Services.AddSingleton<HealthService>();
        builder.Services.AddHostedService(services => services.GetRequiredService<HealthService>());
        builder.Services.AddSingleton<StudioAir>();
        builder.Services.AddSingleton<AzuraCastMediaRepository>();
        builder.Services.AddSingleton<AzuraCastLibraryPreferences>();
        builder.Services.AddSingleton<AzuraCastLibrarySync>();
        builder.Services.AddHostedService(services => services.GetRequiredService<AzuraCastLibrarySync>());
        builder.Services.AddTransient<AzuraCastLibraryViewModel>();
        builder.Services.AddTransient<AzuraCastLibraryWindow>();
        builder.Services.AddSingleton<Func<AzuraCastLibraryWindow>>(services => services.GetRequiredService<AzuraCastLibraryWindow>);
        builder.Services.AddTransient<AzuraCastSendViewModel>();
        builder.Services.AddTransient<AzuraCastSendWindow>();
        builder.Services.AddSingleton<Func<AzuraCastSendWindow>>(services => services.GetRequiredService<AzuraCastSendWindow>);
        builder.Services.AddSingleton<IIcecastMetadataClient, IcecastMetadataClient>();
        builder.Services.AddSingleton<LiveMetadataSender>();
        builder.Services.AddHostedService(services => services.GetRequiredService<LiveMetadataSender>());
        builder.Services.AddSingleton<X32StatusViewModel>();
        builder.Services.AddSingleton<X32Channels>();
        builder.Services.AddSingleton<MicOnAir>();
        builder.Services.AddSingleton<MicIntroLoop>();
        builder.Services.AddSingleton<FaderStartService>();
        // Avant X32Service : les tranches doivent être écoutées dès la première connexion.
        builder.Services.AddHostedService(services => services.GetRequiredService<FaderStartService>());
        builder.Services.AddTransient<X32ViewModel>();
        builder.Services.AddTransient<X32Window>();
        builder.Services.AddSingleton<Func<X32Window>>(services => services.GetRequiredService<X32Window>);
        builder.Services.AddHostedService<X32Service>();
        builder.Services.AddSingleton<H24ReturnPreferences>();
        builder.Services.AddSingleton<StreamDecoderFactory>(MediaFoundationStreamDecoder.Open);
        builder.Services.AddSingleton<H24ReturnService>();
        builder.Services.AddHostedService(services => services.GetRequiredService<H24ReturnService>());
        builder.Services.AddSingleton<IBackupSource, BackupPlaylistSource>();
        builder.Services.AddSingleton<IMonitorProvider, Win32MonitorProvider>();
        builder.Services.AddSingleton<LayoutPreferences>();
        builder.Services.AddSingleton<ScreenLayoutService>();
        builder.Services.AddSingleton<MainWindow>();
        return builder.Build();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try
        {
            if (host is { } running)
            {
                Task.Run(async () =>
                {
                    try
                    {
                        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                        try
                        {
                            await running.Services.GetRequiredService<StudioOutput>().StopAsync(timeout.Token).ConfigureAwait(false);
                        }
                        finally
                        {
                            await running.StopAsync(timeout.Token).ConfigureAwait(false);
                            // Tout est arrêté et écrit : les derniers passages, puis l'antenne rendue (POR-18).
                            await running.Services.GetRequiredService<PortalReporter>().FinishAsync(timeout.Token)
                                .ConfigureAwait(false);
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        Log.Warning("Délai dépassé à l'arrêt du studio");
                    }
                    finally
                    {
                        if (running is IAsyncDisposable asyncHost)
                            await asyncHost.DisposeAsync().ConfigureAwait(false);
                        else
                            running.Dispose();
                    }
                }).GetAwaiter().GetResult();
            }
        }
        catch (Exception ex)
        {
            Log.Warning("Échec à l'arrêt du studio : {ErrorType}", ex.GetType().Name);
        }
        finally
        {
            studioInstance?.Dispose();
            base.OnExit(e);
        }
    }
}
