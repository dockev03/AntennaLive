using System.Windows;
using System.Windows.Automation;
using AntennaLive.Core;

namespace AntennaLive.App;

/// <summary>Accès unique aux réglages (PER-15) : bouton Réglages, signal d'un réglage illisible, écrans ouverts depuis les rubriques.</summary>
public partial class MainWindow
{
    internal SettingsWindow Settings => settingsWindow;

    private void InitializeSettings()
    {
        settingsWindow.SilenceApplied += ApplySilence;
        settingsWindow.WarningsChanged += ShowSettingsWarning;
        settingsWindow.RoutingSaved += () =>
        {
            diagnostics?.UpdatePair();
            Connect.IsEnabled = true;
            if (Error.Text == Strings.InvalidRouting)
                Error.Text = "";
        };
        settingsWindow.CanRestore = () =>
            studioAir?.IsOnAir != true && micOnAir.State != MicState.Open && panic.Phase == PanicPhase.Idle;
        settingsWindow.Restarting = () =>
        {
            if (layout is not null)
                layout.ShuttingDown = true;
        };

        settingsWindow.X32Button.Click += X32Click;
        settingsWindow.IntegrationsButton.Click += IntegrationSettingsClick;
        settingsWindow.RemoteButton.Click += RemoteClick;
        settingsWindow.AppearanceButton.Click += AppearanceClick;
        settingsWindow.LayoutEditorButton.Click += LayoutEditorClick;
        settingsWindow.ShortcutsButton.Click += ShortcutsClick;
        settingsWindow.AccessCodesButton.Click += AccessCodesClick;
        settingsWindow.HealthButton.Click += HealthClick;
        settingsWindow.DiagnosticsButton.Click += DiagnosticsClick;
    }

    internal void InitializeMaintenance(StudioBackup backup) => settingsWindow.InitializeMaintenance(backup);

    private void ShowSettingsWarning()
    {
        // Mode simplifié : la rubrique en cause est masquée, le signal ne mènerait nulle part.
        bool warned = settingsWindow.HasWarning && !SimplifiedView.Enabled;
        SettingsButton.Content = warned ? SettingsText.TitleWarning : SettingsText.Title;
        SettingsButton.ToolTip = warned ? SettingsText.WarningHelp : null;
        AutomationProperties.SetHelpText(SettingsButton, warned ? SettingsText.WarningHelp : "");
    }

    private void SettingsClick(object sender, RoutedEventArgs e) => settingsWindow.Open(this);
}
