using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Serilog;

namespace AntennaLive.App;

/// <summary>
/// Déclenche les actions liées aux raccourcis (PER-07, CW-08). Branché sur les fenêtres d'antenne : la touche n'agit que
/// si l'une d'elles a le focus (pas de touche globale, ADR-52). Rien ne passe par le fil audio ; chaque action reprend la
/// commande de l'interface. La panique garde son appui long : la touche tenue alimente le même <see cref="PanicHold"/>.
/// </summary>
internal sealed class ShortcutService(ShortcutMap map, PanicHold hold)
{
    private readonly Dictionary<string, Action> handlers = [];
    private Key? heldKey;

    public void Register(string id, Action handler) => handlers[id] = handler;

    public void Attach(Window window)
    {
        window.PreviewKeyDown += (_, e) =>
        {
            if (ShortcutChord.From(e, Keyboard.Modifiers) is { } chord &&
                OnKeyDown(chord, e.IsRepeat, Keyboard.FocusedElement is TextBoxBase or PasswordBox))
                e.Handled = true;
        };
        window.PreviewKeyUp += (_, e) =>
        {
            if (ShortcutChord.From(e, ModifierKeys.None) is { } chord)
                OnKeyUp(chord.Key);
        };
        window.Deactivated += (_, _) => ReleaseHold();
    }

    /// <summary>Vrai si la touche est prise (même un autorepeat), pour qu'elle n'atteigne pas le contrôle qui a le focus.</summary>
    internal bool OnKeyDown(ShortcutChord chord, bool isRepeat, bool typing)
    {
        if (map.ActionOf(chord) is not { } id || ShortcutCatalog.Find(id) is not { } action)
            return false;
        if (typing && chord.TypesText)
            return false;
        if (action.Kind == ShortcutKind.Hold)
        {
            if (!isRepeat)
            {
                heldKey = chord.Key;
                hold.Press();
            }
            return true;
        }
        if (isRepeat || !handlers.TryGetValue(id, out var handler))
            return true;
        try
        {
            handler();
        }
        catch (Exception exception)
        {
            // Une action de raccourci ne doit jamais faire tomber l'application en direct.
            Log.Warning(exception, "Raccourci {Action} : échec", id);
        }
        return true;
    }

    internal void OnKeyUp(Key key)
    {
        if (heldKey == key)
            ReleaseHold();
    }

    internal void ReleaseHold()
    {
        if (heldKey is null)
            return;
        heldKey = null;
        hold.Release();
    }
}
