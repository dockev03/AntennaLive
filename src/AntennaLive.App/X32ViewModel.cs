using System.Globalization;
using AntennaLive.Audio;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AntennaLive.App;

/// <summary>Ligne de l'écran d'affectation : un lecteur et sa tranche, 0 pour aucune.</summary>
public sealed partial class X32ChannelRow(string name) : ObservableObject
{
    public static IReadOnlyList<string> Choices { get; } =
        [X32Text.NoChannel, .. Enumerable.Range(1, X32ChannelMap.ChannelCount).Select(channel => string.Format(X32Text.Channel, channel))];

    public string Name => name;

    [ObservableProperty]
    private int channelIndex;
}

/// <summary>Tranche proposée comme micro (X32-04).</summary>
public sealed partial class X32MicrophoneChoice(int channel) : ObservableObject
{
    public int Channel => channel;
    public string Name => string.Format(X32Text.Channel, channel);

    [ObservableProperty]
    private bool isSelected;
}

/// <summary>Écran de configuration X32 : connexion (X32-01), faders (X32-02, X32-03) et micros (X32-04).</summary>
public sealed partial class X32ViewModel : ObservableObject
{
    private readonly X32Preferences preferences;
    private readonly X32Channels console;

    [ObservableProperty]
    private bool faderStart;

    [ObservableProperty]
    private bool enabled;

    [ObservableProperty]
    private string address = "";

    [ObservableProperty]
    private string threshold = "";

    [ObservableProperty]
    private string connectionNote = "";

    [ObservableProperty]
    private string channelsNote = "";

    public X32ViewModel(X32Preferences preferences, X32StatusViewModel status, X32Channels console)
    {
        this.preferences = preferences;
        this.console = console;
        console.Changed += ShowLinkWarning;
        Status = status;
        Rows = [.. X32ChannelMap.Players.Select(player => new X32ChannelRow(player switch
        {
            PlayerId.DeckA => string.Format(Strings.Deck, 'A'),
            PlayerId.DeckB => string.Format(Strings.Deck, 'B'),
            _ => string.Format(Strings.Cartridge, player - PlayerId.Cartridge1 + 1)
        }))];
        ShowConnection();
        ShowChannels();
    }

    public X32StatusViewModel Status { get; }
    public IReadOnlyList<X32ChannelRow> Rows { get; }

    public IReadOnlyList<X32MicrophoneChoice> Microphones { get; } =
        [.. Enumerable.Range(1, X32ChannelMap.ChannelCount).Select(channel => new X32MicrophoneChoice(channel))];

    /// <summary>Tranches ignorées parce qu'elles sont liées à celle d'un autre lecteur, ou texte vide.</summary>
    public string LinkWarning
    {
        get
        {
            int[] ignored = [.. preferences.Channels.ToArray().OfType<int>()
                .Where(channel => console.IgnoredFor(channel) is not null).Order()];
            return ignored.Length == 0 ? "" : string.Format(X32Text.LinkWarning, string.Join(", ", ignored));
        }
    }

    /// <summary>À la fermeture de l'écran : l'état des tranches vit plus longtemps que lui.</summary>
    public void Close() => console.Changed -= ShowLinkWarning;

    private void ShowLinkWarning() => OnPropertyChanged(nameof(LinkWarning)); // WPF ramène cette notification sur son thread.

    public async Task LoadAsync(CancellationToken token)
    {
        try
        {
            ConnectionNote = await preferences.LoadConnectionAsync(token) ? "" : X32Text.InvalidSetting;
            ChannelsNote = await preferences.LoadChannelsAsync(token) ? "" : X32Text.InvalidSetting;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            ConnectionNote = X32Text.LoadError;
        }
        ShowConnection();
        ShowChannels();
    }

    public async Task SaveConnectionAsync(CancellationToken token)
    {
        if (!X32Preferences.TryParseAddress(Address, out var parsed))
        {
            ConnectionNote = X32Text.InvalidAddress;
            return;
        }
        try
        {
            await preferences.SaveConnectionAsync(Enabled, parsed, token);
            ShowConnection();
            ConnectionNote = Strings.Saved;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            ConnectionNote = Strings.SaveError;
        }
    }

    public async Task SaveChannelsAsync(CancellationToken token)
    {
        if (!int.TryParse(Threshold, NumberStyles.None, CultureInfo.InvariantCulture, out int percent) ||
            percent is < X32Preferences.MinThreshold or > X32Preferences.MaxThreshold)
        {
            ChannelsNote = X32Text.InvalidThreshold;
            return;
        }
        int?[] channels = [.. Rows.Select(row => row.ChannelIndex > 0 ? row.ChannelIndex : (int?)null)];
        if (channels.OfType<int>().GroupBy(channel => channel).FirstOrDefault(group => group.Count() > 1) is { } duplicate)
        {
            ChannelsNote = string.Format(X32Text.DuplicateChannel, duplicate.Key);
            return;
        }
        int[] microphones = [.. Microphones.Where(choice => choice.IsSelected).Select(choice => choice.Channel)];
        if (microphones.FirstOrDefault(channel => channels.Contains(channel)) is > 0 and var conflict)
        {
            ChannelsNote = string.Format(X32Text.MicrophoneConflict, conflict);
            return;
        }
        try
        {
            await preferences.SaveChannelsAsync(new X32ChannelMap(channels), percent, FaderStart, microphones, token);
            ChannelsNote = Strings.Saved;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            ChannelsNote = Strings.SaveError;
        }
    }

    private void ShowConnection()
    {
        Enabled = preferences.Enabled;
        Address = preferences.Address?.ToString() ?? "";
    }

    private void ShowChannels()
    {
        int?[] channels = preferences.Channels.ToArray();
        for (int i = 0; i < Rows.Count; i++)
            Rows[i].ChannelIndex = channels[i] ?? 0;
        Threshold = preferences.ThresholdPercent.ToString(CultureInfo.InvariantCulture);
        FaderStart = preferences.FaderStart;
        foreach (var choice in Microphones)
            choice.IsSelected = preferences.Microphones.Contains(choice.Channel);
    }
}
