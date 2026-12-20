using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using AntennaLive.Core;
using AntennaLive.Data;

namespace AntennaLive.App;

/// <summary>Profil ou Admin choisi à l'ouverture. <see cref="PresenterId"/> est nul pour l'Admin.</summary>
internal sealed record AccessChoice(long? PresenterId, string Name);

/// <summary>
/// Ouverture du studio et mode administrateur (PER-08) : choix du profil puis code à 6 chiffres au pavé tactile ou au clavier.
/// Un profil sans code s'ouvre avec OK. Sans profils, la fenêtre ne demande que le code Admin.
/// </summary>
public partial class AccessDialog : Window
{
    private sealed record Item(long? PresenterId, string Name, bool HasCode)
    {
        public string Text => PresenterId is null
            ? AccessText.AdminEntry
            : $"{Name}  ({(HasCode ? AccessText.Protected : AccessText.Open)})";
    }

    private readonly AccessService access;
    private readonly DispatcherTimer lockTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly CancellationTokenSource lifetime = new();
    private string code = "";
    private bool busy;

    internal AccessChoice? Choice { get; private set; }

    /// <param name="profiles">Profils proposés ; nul pour demander seulement le code Admin.</param>
    /// <param name="allowCancel">Faux à l'ouverture de l'application : on choisit un profil ou on quitte.</param>
    internal AccessDialog(AccessService access, IReadOnlyList<AccessProfile>? profiles, bool allowCancel, bool explain = false)
    {
        InitializeComponent();
        this.access = access;
        CancelButton.IsCancel = allowCancel;
        CancelButton.Visibility = allowCancel ? Visibility.Visible : Visibility.Collapsed;
        QuitButton.Visibility = allowCancel ? Visibility.Collapsed : Visibility.Visible;
        if (profiles is null)
        {
            ChoicesPanel.Visibility = Visibility.Collapsed;
            ChoicesColumn.Width = new GridLength(0);
            Title = AccessText.AdminTitle;
            Prompt.Text = AccessText.AdminPrompt;
            Reason.Text = AccessText.Required;
            Reason.Visibility = explain ? Visibility.Visible : Visibility.Collapsed;
        }
        else
        {
            var items = profiles.Select(p => new Item(p.Id, p.Name, p.HasCode)).Append(new Item(null, "", access.AdminCodeSet)).ToList();
            Choices.ItemsSource = items;
            Choices.SelectedIndex = 0;
        }
        lockTimer.Tick += (_, _) => ShowLock();
        Closed += (_, _) =>
        {
            lockTimer.Stop();
            lifetime.Cancel();
        };
        ShowCode();
    }

    private Item? Selected => Choices.SelectedItem as Item;

    private bool NeedsCode => Choices.ItemsSource is null ? access.AdminCodeSet : Selected is { PresenterId: null } ? access.AdminCodeSet : Selected?.HasCode == true;

    private void ChoiceChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        code = "";
        Message.Text = "";
        if (Selected is { } item)
            Prompt.Text = item.PresenterId is null ? AccessText.AdminPrompt : item.Name;
        ShowCode();
    }

    private void ShowCode()
    {
        if (!NeedsCode)
        {
            Display.Text = AccessText.NoCodeEntry;
            Display.FontSize = 14;
            return;
        }
        Display.FontSize = (double)FindResource("FontSizeDigits");
        Display.Text = string.Join(' ', Enumerable.Range(0, AccessCode.Length).Select(i => i < code.Length ? "●" : "○"));
    }

    private void DigitClick(object sender, RoutedEventArgs e) => Append(((System.Windows.Controls.Button)sender).Content.ToString()!);

    private void EraseClick(object sender, RoutedEventArgs e)
    {
        if (code.Length > 0)
            code = code[..^1];
        ShowCode();
    }

    private void OkClick(object sender, RoutedEventArgs e) => _ = SubmitAsync();

    private void QuitClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Application.Current.Shutdown();
    }

    private void KeyPressed(object sender, KeyEventArgs e)
    {
        string? digit = e.Key switch
        {
            >= Key.D0 and <= Key.D9 when Keyboard.Modifiers == ModifierKeys.None => ((int)e.Key - (int)Key.D0).ToString(CultureInfo.InvariantCulture),
            >= Key.NumPad0 and <= Key.NumPad9 => ((int)e.Key - (int)Key.NumPad0).ToString(CultureInfo.InvariantCulture),
            _ => null
        };
        if (digit is not null)
        {
            Append(digit);
            e.Handled = true;
        }
        else if (e.Key == Key.Back)
        {
            EraseClick(this, e);
            e.Handled = true;
        }
        else if (e.Key == Key.Enter)
        {
            _ = SubmitAsync();
            e.Handled = true;
        }
    }

    private void Append(string digit)
    {
        if (!NeedsCode || busy || code.Length >= AccessCode.Length)
            return;
        code += digit;
        ShowCode();
        if (code.Length == AccessCode.Length)
            _ = SubmitAsync();
    }

    private void ShowLock()
    {
        var left = access.LockRemaining;
        if (left <= TimeSpan.Zero)
        {
            lockTimer.Stop();
            Message.Text = "";
            return;
        }
        Message.Text = string.Format(CultureInfo.CurrentCulture, AccessText.Locked, Math.Ceiling(left.TotalSeconds));
    }

    private async Task SubmitAsync()
    {
        if (busy)
            return;
        busy = true;
        try
        {
            var item = Selected;
            AccessAttempt result;
            if (Choices.ItemsSource is not null && item is { PresenterId: { } id })
                result = await access.VerifyPresenterAsync(id, code, lifetime.Token);
            else
                result = await access.VerifyAdminAsync(code, lifetime.Token);
            code = "";
            ShowCode();
            switch (result)
            {
                case AccessAttempt.Granted:
                    Choice = item is null ? null : new AccessChoice(item.PresenterId, item.Name);
                    DialogResult = true;
                    break;
                case AccessAttempt.Wrong:
                    Message.Text = AccessText.Wrong;
                    if (access.LockRemaining > TimeSpan.Zero)
                    {
                        ShowLock();
                        lockTimer.Start();
                    }
                    break;
                default:
                    ShowLock();
                    lockTimer.Start();
                    break;
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            busy = false;
        }
    }
}
