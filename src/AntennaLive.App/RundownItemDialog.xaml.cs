using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using AntennaLive.Core;
using AntennaLive.Data;

namespace AntennaLive.App;

/// <summary>Texte et durée prévue d'une ligne spéciale du conducteur (CON-13).</summary>
public partial class RundownItemDialog : Window
{
    private readonly RundownItemKind kind;

    public RundownItemDialog(RundownItemKind kind, string text, TimeSpan duration)
    {
        InitializeComponent();
        this.kind = kind;
        Title = kind switch
        {
            RundownItemKind.Stop => RundownText.ItemStop,
            RundownItemKind.Microphone => RundownText.ItemMicrophone,
            RundownItemKind.Note => RundownText.ItemNote,
            _ => RundownText.ItemComment
        };
        ItemTextLabel.Text = NeedsText ? RundownText.ItemText : RundownText.ItemTextOptional;
        AutomationProperties.SetName(ItemText, ItemTextLabel.Text);
        ItemText.MaxLength = RundownRepository.MaxTextLength;
        ItemText.Text = text;
        ItemDuration.Text = RundownRow.FormatDuration(duration);
        DurationEditor.Visibility = kind == RundownItemKind.Microphone ? Visibility.Visible : Visibility.Collapsed;
        Loaded += (_, _) => ItemText.Focus();
    }

    public string Text => ItemText.Text.Trim();
    public TimeSpan Duration { get; private set; }

    private bool NeedsText => kind is RundownItemKind.Note or RundownItemKind.Comment;

    /// <summary>Accepte « 1:30 » ou « 01:30 », de 0:01 à 59:59.</summary>
    internal static bool TryParseDuration(string text, out TimeSpan duration) =>
        TimeSpan.TryParseExact(text.Trim(), [@"m\:ss", @"mm\:ss"], CultureInfo.InvariantCulture, out duration) &&
        duration > TimeSpan.Zero;

    private void SaveClick(object sender, RoutedEventArgs e)
    {
        if (NeedsText && Text.Length == 0)
        {
            Error.Text = RundownText.ItemTextMissing;
            return;
        }
        if (kind == RundownItemKind.Microphone)
        {
            if (!TryParseDuration(ItemDuration.Text, out var duration))
            {
                Error.Text = RundownText.ItemDurationInvalid;
                return;
            }
            Duration = duration;
        }
        DialogResult = true;
    }
}
