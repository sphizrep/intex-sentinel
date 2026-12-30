using System.Windows.Input;

namespace IntExt.App;

/// <summary>Una scorciatoia da tastiera: identificativo, cosa fa, tasti predefiniti. <paramref name="Fixed"/> = di Windows, non si cambia.</summary>
public sealed record ShortcutAction(string Id, string Label, string Default, bool Fixed = false);

/// <summary>
/// Scorciatoie da tastiera dell'app. Si cambiano in Impostazioni › Scorciatoie (UiSettings.Shortcuts: id → tasti,
/// stringa vuota = nessuna scorciatoia) e valgono subito. I tasti si scrivono come "Ctrl+Shift+E" (nomi di
/// System.Windows.Input.Key), e si mostrano in italiano ("Ctrl+Maiusc+E").
/// </summary>
public static class Shortcuts
{
    public static readonly IReadOnlyList<ShortcutAction> Actions =
    [
        new("menu", L.T("shortcuts.right-click-menu-for-active-item"), "Shift+F10", Fixed: true),
        new("areas", L.T("shortcuts.move-between-sections-tabs-and-page"), "F6"),
        new("preferences", L.T("shortcuts.open-settings"), "Ctrl+OemComma"),
        new("search", L.T("shortcuts.search-table-on-page"), "Ctrl+F"),
        new("edit", L.T("shortcuts.customise-open-page"), "Ctrl+E"),
        new("zoom.in", L.T("shortcuts.larger-text"), "Ctrl+OemPlus"),
        new("zoom.out", L.T("shortcuts.smaller-text"), "Ctrl+OemMinus"),
        new("zoom.reset", L.T("shortcuts.text-at-100"), "Ctrl+D0"),
        // I numeri seguono l'ordine della barra in alto (fino alla 1.3.0 erano Rete, Sistema, Strumenti, Rete di casa,
        // La mia pagina). Gli identificativi restano quelli di sempre, così chi ha scelto altri tasti li ritrova.
        new("section.5", L.T("shortcuts.go-to-my-page"), "Ctrl+D1"),
        new("section.1", L.T("shortcuts.go-to-network"), "Ctrl+D2"),
        new("section.4", L.T("shortcuts.go-to-home-network"), "Ctrl+D3"),
        new("section.2", L.T("shortcuts.go-to-system"), "Ctrl+D4"),
        new("section.3", L.T("shortcuts.go-to-tools"), "Ctrl+D5"),
        new("alerts", L.T("shortcuts.open-alert-centre"), "Ctrl+D6"),
        .. Enumerable.Range(1, 9).Select(n => new ShortcutAction($"tab.{n}", L.T("shortcuts.go-to-tab-section", n), $"Alt+D{n}")),
        new("deselect", L.T("shortcuts.close-search-or-clear-table-selection"), "Escape", Fixed: true),
    ];

    /// <summary>Tasti assegnati adesso all'azione ("" = nessuno).</summary>
    public static string GestureOf(UiSettings settings, ShortcutAction action) =>
        !action.Fixed && settings.Shortcuts.TryGetValue(action.Id, out var g) ? g : action.Default;

    /// <summary>
    /// Azione (modificabile) con questi tasti, se c'è. Se due azioni hanno gli stessi tasti, perché un predefinito è
    /// cambiato dopo che l'utente ne aveva scelto uno uguale per un'altra azione, vince quella scelta a mano.
    /// </summary>
    public static ShortcutAction? Find(UiSettings settings, string gesture)
    {
        if (gesture.Length == 0) return null;
        var matches = Actions.Where(a => !a.Fixed && Same(GestureOf(settings, a), gesture)).ToList();
        return matches.FirstOrDefault(a => settings.Shortcuts.ContainsKey(a.Id)) ?? matches.FirstOrDefault();
    }

    /// <summary>Assegna i tasti a un'azione (null = torna ai predefiniti, "" = nessuna) e salva.</summary>
    public static void Set(UiSettings settings, ShortcutAction action, string? gesture)
    {
        if (gesture is null || gesture == action.Default) settings.Shortcuts.Remove(action.Id);
        else settings.Shortcuts[action.Id] = gesture;
        settings.Save();
    }

    public static bool Same(string a, string b) =>
        Parse(a) is { } x && Parse(b) is { } y && x.Modifiers == y.Modifiers && x.Key == y.Key;

    /// <summary>
    /// Combinazioni di Windows (chiudi la finestra, menu della finestra, passa a un'altra app, menu Start): non si assegnano,
    /// altrimenti nell'app smetterebbero di fare il loro mestiere.
    /// </summary>
    public static bool IsReserved(string gesture) =>
        Parse(gesture) is { } g &&
        (g.Modifiers.HasFlag(ModifierKeys.Windows) ||
         g is { Modifiers: ModifierKeys.Alt, Key: Key.F4 or Key.Space or Key.Tab or Key.Escape } ||
         g is { Modifiers: ModifierKeys.Control, Key: Key.Escape });

    /// <summary>Tasti premuti in un evento della tastiera, nella forma salvata; null per i soli tasti modificatori.</summary>
    public static string? FromEvent(KeyEventArgs e)
    {
        var key = e.Key switch
        {
            Key.System => e.SystemKey,
            Key.ImeProcessed => e.ImeProcessedKey,
            _ => e.Key,
        };
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt
            or Key.LWin or Key.RWin or Key.None or Key.DeadCharProcessed) return null;
        return Format(Keyboard.Modifiers, key);
    }

    public static string Format(ModifierKeys modifiers, Key key)
    {
        // Il tastierino numerico vale come i tasti in alto (Ctrl+più del tastierino = Ctrl+più).
        key = key switch
        {
            Key.Add => Key.OemPlus,
            Key.Subtract => Key.OemMinus,
            >= Key.NumPad0 and <= Key.NumPad9 => Key.D0 + (key - Key.NumPad0),
            _ => key,
        };
        var parts = new List<string>();
        if (modifiers.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (modifiers.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        if (modifiers.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (modifiers.HasFlag(ModifierKeys.Windows)) parts.Add("Win");
        parts.Add(key.ToString());
        return string.Join("+", parts);
    }

    public static (ModifierKeys Modifiers, Key Key)? Parse(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var modifiers = ModifierKeys.None;
        var parts = text.Split('+', StringSplitOptions.TrimEntries);
        // "Ctrl++" non si usa: il più si scrive OemPlus.
        for (var i = 0; i < parts.Length - 1; i++)
            modifiers |= parts[i].ToLowerInvariant() switch
            {
                "ctrl" => ModifierKeys.Control,
                "shift" or "maiusc" => ModifierKeys.Shift,
                "alt" => ModifierKeys.Alt,
                "win" => ModifierKeys.Windows,
                _ => ModifierKeys.None,
            };
        return Enum.TryParse<Key>(parts[^1], ignoreCase: true, out var key) ? (modifiers, key) : null;
    }

    /// <summary>Tasti scritti per chi legge: "Ctrl+Maiusc+E", "Ctrl+,", "Alt+1"; "nessuna" se vuoto.</summary>
    public static string Display(string gesture)
    {
        if (Parse(gesture) is not { } g) return L.T("shortcuts.none");
        var parts = new List<string>();
        if (g.Modifiers.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (g.Modifiers.HasFlag(ModifierKeys.Shift)) parts.Add(L.T("shortcuts.shift"));
        if (g.Modifiers.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (g.Modifiers.HasFlag(ModifierKeys.Windows)) parts.Add("Win");
        parts.Add(g.Key switch
        {
            >= Key.D0 and <= Key.D9 => ((int)(g.Key - Key.D0)).ToString(),
            Key.OemPlus => L.T("shortcuts.plus"),
            Key.OemMinus => L.T("shortcuts.minus"),
            Key.OemComma => ",",
            Key.OemPeriod => ".",
            Key.Escape => "Esc",
            Key.Return => L.T("shortcuts.enter"),
            Key.Space => L.T("shortcuts.space"),
            Key.Delete => L.T("shortcuts.delete"),
            Key.Back => "Backspace",
            Key.Apps => "Menu",
            Key.PageUp => L.T("shortcuts.pgup"),
            Key.PageDown => L.T("shortcuts.pgdn"),
            _ => g.Key.ToString(),
        });
        return string.Join("+", parts);
    }

    /// <summary>Testo da mettere a destra di una voce di menu (vuoto se l'azione non ha tasti).</summary>
    public static string MenuText(string id) =>
        UiSettings.Current is { } s && Actions.FirstOrDefault(a => a.Id == id) is { } a && GestureOf(s, a) is { Length: > 0 } g
            ? Display(g)
            : "";
}
