using System.Windows;
using AntennaLive.Data;

namespace AntennaLive.App;

/// <summary>File d'attente d'une cartouche (CAR-07) : voir, ajouter, réordonner, retirer.</summary>
public partial class CartridgeQueueDialog : Window
{
    private readonly CartridgeViewModel model;
    private readonly CartridgeSlotViewModel slot;
    private readonly Func<CartridgePickerViewModel> createPicker;

    public CartridgeQueueDialog(CartridgeViewModel model, CartridgeSlotViewModel slot, Func<CartridgePickerViewModel> createPicker)
    {
        InitializeComponent();
        this.model = model;
        this.slot = slot;
        this.createPicker = createPicker;
        Title = string.Format(CartridgeText.QueueTitle, slot.Number);
        Loaded += async (_, _) => await ReloadAsync();
    }

    private async Task ReloadAsync(long? select = null)
    {
        CurrentText.Text = string.Format(CartridgeText.QueueNowPlaying, slot.Title);
        var entries = await model.QueueOfAsync(slot);
        QueueList.ItemsSource = entries;
        QueueList.SelectedItem = entries.FirstOrDefault(entry => entry.Id == select);
        NoteText.Text = model.Status;
    }

    private async void AddClick(object sender, RoutedEventArgs e)
    {
        var dialog = new CartridgePickerDialog(createPicker(), slot.Number) { Owner = this };
        if (dialog.ShowDialog() == true && dialog.ChosenMediaId is long mediaId)
        {
            await model.QueueAddAsync(slot, mediaId);
            await ReloadAsync();
        }
    }

    private async void UpClick(object sender, RoutedEventArgs e) => await MoveAsync(-1);

    private async void DownClick(object sender, RoutedEventArgs e) => await MoveAsync(1);

    private async Task MoveAsync(int delta)
    {
        if (QueueList.SelectedItem is not CartridgeQueueEntry entry)
            return;
        await model.QueueMoveAsync(slot, entry.Id, delta);
        await ReloadAsync(entry.Id);
    }

    private async void RemoveClick(object sender, RoutedEventArgs e)
    {
        if (QueueList.SelectedItem is not CartridgeQueueEntry entry)
            return;
        await model.QueueRemoveAsync(slot, entry.Id);
        await ReloadAsync();
    }
}
