using System.Windows;
using AntennaLive.Core;
using AntennaLive.Data;

namespace AntennaLive.App;

/// <summary>Un emplacement d'une horloge d'émission (CON-21).</summary>
public partial class ClockSlotDialog : Window
{
    private sealed record KindChoice(ClockSlotKind Kind, string Name);
    private sealed record CategoryChoice(long? Id, string Name);

    internal ClockSlotDialog(IReadOnlyList<Category> categories, ClockSlot? slot)
    {
        InitializeComponent();
        SlotKindBox.ItemsSource = Enum.GetValues<ClockSlotKind>()
            .Select(kind => new KindChoice(kind, ClockTemplatesViewModel.KindName(kind))).ToList();
        SlotKindBox.SelectedValue = slot?.Kind ?? ClockSlotKind.Track;
        SlotCategoryBox.ItemsSource = new[] { new CategoryChoice(null, ClockText.NoCategory) }
            .Concat(categories.Select(category => new CategoryChoice(category.Id, category.Name))).ToList();
        SlotCategoryBox.SelectedValue = slot?.CategoryId;
        if (SlotCategoryBox.SelectedIndex < 0)
            SlotCategoryBox.SelectedIndex = 0;
        SlotLabelBox.Text = slot?.Label ?? "";
        SlotDurationBox.Text = slot is { } existing && existing.Duration > TimeSpan.Zero ? RundownRow.FormatDuration(existing.Duration) : "";
        Loaded += (_, _) => SlotLabelBox.Focus();
    }

    internal ClockSlot Result { get; private set; } = new(ClockSlotKind.Note, "", TimeSpan.Zero);

    private void SaveClick(object sender, RoutedEventArgs e)
    {
        string label = SlotLabelBox.Text.Trim();
        if (label.Length == 0)
        {
            Error.Text = ClockText.LabelMissing;
            return;
        }
        if (!ClockTemplatesViewModel.TryParseDuration(SlotDurationBox.Text, out var duration) ||
            ((ClockSlotKind)SlotKindBox.SelectedValue == ClockSlotKind.Chronicle && duration == TimeSpan.Zero))
        {
            Error.Text = ClockText.DurationInvalid;
            return;
        }
        Result = new((ClockSlotKind)SlotKindBox.SelectedValue, label, duration, SlotCategoryBox.SelectedValue as long?);
        DialogResult = true;
    }
}
