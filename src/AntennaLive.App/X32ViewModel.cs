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

/// <summary>Écran de configuration X32 : connexion (X32-01), tranches et seuil des faders (X32-03).</summary>
public sealed partial class X32ViewModel : ObservableObject
{
    private readonly X32Preferences preferences;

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

    public X32ViewModel(X32Preferences preferences, X32StatusViewModel status)
    {
        this.preferences = preferences;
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
        try
        {
            await preferences.SaveChannelsAsync(new X32ChannelMap(channels), percent, token);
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
    }
}
