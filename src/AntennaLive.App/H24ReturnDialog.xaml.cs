using System.Globalization;
using System.Windows;
using AntennaLive.Audio;

namespace AntennaLive.App;

/// <summary>Réglage du retour H24 (AZC-12) : flux public, tranche X32 d'écoute studio et sa paire X-USB.</summary>
public partial class H24ReturnDialog : Window
{
    private readonly H24ReturnPreferences preferences;
    private readonly X32Preferences x32;
    private readonly StudioPlayers players;

    internal sealed record PairChoice(int Left, string Text);

    public H24ReturnDialog(H24ReturnPreferences preferences, X32Preferences x32, StudioPlayers players)
    {
        InitializeComponent();
        this.preferences = preferences;
        this.x32 = x32;
        this.players = players;
        var current = preferences.Current;
        StreamBox.Text = current.Stream?.AbsoluteUri ?? "";
        ChannelBox.Text = current.Channel?.ToString(CultureInfo.InvariantCulture) ?? "";
        PairBox.ItemsSource = Enumerable.Range(0, RoutingMatrix.ChannelCount / 2)
            .Select(i => new PairChoice(2 * i + 1, string.Format(CultureInfo.InvariantCulture, H24ReturnText.PairItem, 2 * i + 1, 2 * i + 2)))
            .ToList();
        PairBox.SelectedValue = current.Pair;
    }

    /// <summary>Lit la saisie. Nul si l'adresse ou la tranche est illisible.</summary>
    internal static H24ReturnSettings? TryRead(string stream, string channel, int pair)
    {
        stream = stream.Trim();
        channel = channel.Trim();
        Uri? source = null;
        if (stream.Length > 0 && (!Uri.TryCreate(stream, UriKind.Absolute, out source) || !H24ReturnSettings.IsStream(source)))
            return null;
        int? number = null;
        if (channel.Length > 0)
        {
            if (!int.TryParse(channel, NumberStyles.None, CultureInfo.InvariantCulture, out int parsed))
                return null;
            number = parsed;
        }
        var value = new H24ReturnSettings(source, number, pair);
        return value.IsValid ? value : null;
    }

    internal static string? Describe(H24ReturnConflict conflict) => conflict switch
    {
        H24ReturnConflict.None => null,
        H24ReturnConflict.PlayerChannel => H24ReturnText.PlayerChannel,
        H24ReturnConflict.MicrophoneChannel => H24ReturnText.MicrophoneChannel,
        H24ReturnConflict.PlayerPair => H24ReturnText.PlayerPair,
        _ => H24ReturnText.Invalid
    };

    private async void SaveClick(object sender, RoutedEventArgs e)
    {
        Message.Foreground = (System.Windows.Media.Brush)FindResource("ErrorTextBrush");
        if (PairBox.SelectedValue is not int pair || TryRead(StreamBox.Text, ChannelBox.Text, pair) is not { } value)
        {
            Message.Text = H24ReturnText.Invalid;
            return;
        }
        if (Describe(H24ReturnRules.Check(value, x32.Channels, x32.Microphones, players.Routing)) is { } problem)
        {
            Message.Text = problem;
            return;
        }
        SaveButton.IsEnabled = false;
        try
        {
            await preferences.SaveAsync(value, CancellationToken.None);
            Message.Foreground = (System.Windows.Media.Brush)FindResource("MutedBrush");
            Message.Text = H24ReturnText.Saved;
        }
        catch (Exception)
        {
            Message.Text = H24ReturnText.SaveError;
        }
        finally
        {
            SaveButton.IsEnabled = true;
        }
    }
}
