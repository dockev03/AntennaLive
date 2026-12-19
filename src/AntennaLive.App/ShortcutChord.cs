using System.Windows.Input;

namespace AntennaLive.App;

/// <summary>
/// Une touche avec ses modificateurs (PER-07). Texte stocké : <c>Ctrl+Alt+Shift+F5</c>, noms de <see cref="Key"/>.
/// Le Stream Deck envoie une combinaison de touches : c'est un clavier de plus (CW-08, ADR-52).
/// </summary>
internal readonly record struct ShortcutChord(Key Key, ModifierKeys Modifiers)
{
    private const ModifierKeys Allowed = ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Shift;

    /// <summary>Touches qui gardent leur rôle : plein écran (F11), annulation (Échap), fermeture (Alt+F4).</summary>
    public bool IsReserved => Key is Key.F11 or Key.Escape || (Key == Key.F4 && Modifiers.HasFlag(ModifierKeys.Alt));

    /// <summary>
    /// Vrai si la touche produit du texte : elle est alors ignorée pendant une saisie.
    /// Les touches de fonction et les combinaisons avec Ctrl ou Alt restent actives.
    /// </summary>
    public bool TypesText => (Modifiers & (ModifierKeys.Control | ModifierKeys.Alt)) == 0 && !IsFunctionKey(Key);

    private static bool IsFunctionKey(Key key) => key is >= Key.F1 and <= Key.F24;

    public override string ToString()
    {
        var parts = new List<string>(4);
        if (Modifiers.HasFlag(ModifierKeys.Control))
            parts.Add("Ctrl");
        if (Modifiers.HasFlag(ModifierKeys.Alt))
            parts.Add("Alt");
        if (Modifiers.HasFlag(ModifierKeys.Shift))
            parts.Add("Shift");
        parts.Add(Key.ToString());
        return string.Join('+', parts);
    }

    public static bool TryParse(string? text, out ShortcutChord chord)
    {
        chord = default;
        if (string.IsNullOrWhiteSpace(text))
            return false;
        var parts = text.Split('+');
        var modifiers = ModifierKeys.None;
        for (int i = 0; i < parts.Length - 1; i++)
        {
            modifiers |= parts[i] switch
            {
                "Ctrl" => ModifierKeys.Control,
                "Alt" => ModifierKeys.Alt,
                "Shift" => ModifierKeys.Shift,
                _ => ModifierKeys.Windows
            };
        }
        if (modifiers.HasFlag(ModifierKeys.Windows) ||
            !Enum.TryParse(parts[^1], false, out Key key) || !IsBindable(key) || !Enum.IsDefined(key))
            return false;
        chord = new ShortcutChord(key, modifiers);
        return chord.ToString() == text;
    }

    /// <summary>Touche réelle de l'événement : Alt envoie <see cref="Key.System"/>, l'IME et les accents mortes sont ignorés.</summary>
    public static ShortcutChord? From(KeyEventArgs e, ModifierKeys modifiers)
    {
        var key = e.Key switch
        {
            Key.System => e.SystemKey,
            Key.ImeProcessed => e.ImeProcessedKey,
            Key.DeadCharProcessed => e.DeadCharProcessedKey,
            _ => e.Key
        };
        return IsBindable(key) ? new ShortcutChord(key, modifiers & Allowed) : null;
    }

    /// <summary>Les modificateurs seuls, les touches Windows et les touches spéciales du clavier ne se lient pas.</summary>
    public static bool IsBindable(Key key) => key is not (Key.None or Key.System or Key.ImeProcessed or Key.DeadCharProcessed
        or Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift
        or Key.LWin or Key.RWin or Key.Apps or Key.CapsLock or Key.NumLock or Key.Scroll or Key.Sleep
        or Key.Cancel or Key.OemClear or Key.DbeNoRoman);
}
