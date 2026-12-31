using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace IntExt.App;

/// <summary>Le misure che hanno un colore proprio nei grafici.</summary>
public enum Metric { Cpu, Memory, Disk, Download, Upload, Gpu }

/// <summary>Una palette: colori di fondo dell'app e un colore per ogni misura.</summary>
public sealed record AppTheme(
    string Id, string Name, bool Dark,
    Color Page, Color Card, Color Stroke, Color Selected, Color Grid,
    Color Cpu, Color Memory, Color Disk, Color Download, Color Upload, double Nebula = 0.2)
{
    public Color Of(Metric m) => m switch
    {
        Metric.Cpu => Cpu,
        Metric.Memory => Memory,
        Metric.Disk => Disk,
        Metric.Download => Download,
        // Scheda video: un viola che si distingue dagli altri colori in tutti i temi (personalizzabile come gli altri).
        Metric.Gpu => Dark ? Color.FromRgb(0xB3, 0x88, 0xFF) : Color.FromRgb(0x7C, 0x4D, 0xFF),
        _ => Upload,
    };
}

/// <summary>
/// Tema dell'app: palette pronte (quella predefinita più alcune note) e colori delle singole misure
/// personalizzabili. La scelta è salvata nelle preferenze e applicata subito, senza riavviare.
/// </summary>
public static class ThemeManager
{
    private static Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    private static AppTheme T(string id, string name, bool dark, string page, string card, string stroke, string selected,
        string grid, string cpu, string memory, string disk, string download, string upload) =>
        new(id, name, dark, C(page), C(card), C(stroke), C(selected), C(grid), C(cpu), C(memory), C(disk), C(download), C(upload));

    /// <summary>
    /// Tema scuro "Costellazione" da pochi colori: fondo e cinque colori delle misure; schede, selezione e griglia sono
    /// tinte del fondo. <paramref name="nebula"/> = quanto sono accesi gli aloni dello sfondo (0,2 = come Grafite).
    /// </summary>
    private static AppTheme D(string id, string name, string page, string cpu, string memory, string disk, string download, string upload,
        double nebula)
    {
        var p = C(page);
        Color Lift(double t) => Mix(p, Colors.White, t);
        return new AppTheme(id, name, true, p, Lift(0.05), C("#14FFFFFF"), Lift(0.14), Lift(0.11),
            C(cpu), C(memory), C(disk), C(download), C(upload), nebula);
    }

    /// <summary>
    /// Palette: Grafite (predefinita), i temi scuri "Costellazione" approvati il 10/12 e Chiara. Un tema salvato che non
    /// esiste più (Nord, Dracula…) torna a Grafite.
    /// </summary>
    public static readonly IReadOnlyList<AppTheme> Themes =
    [
        T("graphite", L.T("theme.graphite-default"), true, "#0D0F13", "#15171C", "#14FFFFFF", "#2A2E38", "#262A32",
            "#3987E5", "#9085E9", "#C98500", "#199E70", "#3987E5"),
        D("midnight", L.T("theme.midnight"), "#060A14", "#4DA3FF", "#9D7BFF", "#FFB547", "#2EE6A8", "#FF6FB1", 0.24),
        D("obsidian", L.T("theme.obsidian"), "#050506", "#00D1FF", "#B18CFF", "#FFC24B", "#3DFFA2", "#FF5E8A", 0.14),
        D("abyss", L.T("theme.abyss"), "#02090D", "#19D3C5", "#5B8CFF", "#F7B500", "#00E68A", "#FF6B4A", 0.22),
        D("amethyst", L.T("theme.amethyst"), "#0B0614", "#C77DFF", "#7B9CFF", "#FFB86B", "#4DF2C2", "#FF5DA2", 0.24),
        D("aurora", L.T("theme.northern-lights"), "#03100D", "#3CF0B4", "#7AA8FF", "#E8D44D", "#5CE1E6", "#B98BFF", 0.22),
        D("ember", L.T("theme.ember"), "#0E0806", "#FF7A2F", "#C792EA", "#FFD166", "#5FD3A7", "#FF4F6D", 0.2),
        D("crimson", L.T("theme.crimson"), "#0D0507", "#FF4D6A", "#FF9F6B", "#FFD36B", "#57E3B0", "#7FA8FF", 0.2),
        D("steel", L.T("theme.steel"), "#0A0C10", "#7DD3FC", "#A5B4FC", "#FCD34D", "#6EE7B7", "#F9A8D4", 0.12),
        T("light", L.T("theme.light"), false, "#F2F3F6", "#FFFFFF", "#1A0D0F13", "#FFFFFF", "#E6E8EE",
            "#257DE0", "#6A4CE2", "#D99A00", "#00A383", "#257DE0"),
    ];

    private static UiSettings? _settings;

    public static AppTheme Current { get; private set; } = Themes[0];

    /// <summary>Scatta dopo ogni cambio di palette o di colore: i grafici si ridisegnano.</summary>
    private static readonly ScopedEvent<Action> ChangedEvent = new();
    public static event Action? Changed { add => ChangedEvent.Add(value); remove => ChangedEvent.Remove(value); }

    public static void Initialize(UiSettings settings)
    {
        _settings = settings;
        Current = Themes.FirstOrDefault(t => t.Id == settings.Theme) ?? Themes[0];
        Apply();
    }

    /// <summary>Rimette le risorse della palette attuale (per esempio quando si spegne l'alto contrasto).</summary>
    public static void Reapply()
    {
        Apply();
        ChangedEvent.Handlers?.Invoke();
    }

    public static void Select(AppTheme theme)
    {
        Current = theme;
        if (_settings is not null)
        {
            _settings.Theme = theme.Id;
            _settings.Save();
        }
        Apply();
    }

    /// <summary>Colore di una misura: quello scelto a mano, altrimenti quello della palette.</summary>
    public static Color ColorOf(Metric metric)
    {
        if (_settings is not null && _settings.MetricColors.TryGetValue(metric.ToString(), out var hex) && TryParse(hex, out var custom))
            return custom;
        return Current.Of(metric);
    }

    public static bool IsCustom(Metric metric) => _settings?.MetricColors.ContainsKey(metric.ToString()) == true;

    /// <summary>Imposta (o con null toglie) il colore personalizzato di una misura.</summary>
    public static void SetColor(Metric metric, Color? color)
    {
        if (_settings is null) return;
        if (color is { } c) _settings.MetricColors[metric.ToString()] = $"#{c.R:X2}{c.G:X2}{c.B:X2}";
        else _settings.MetricColors.Remove(metric.ToString());
        _settings.Save();
        ChangedEvent.Handlers?.Invoke();
    }

    public static void ResetColors()
    {
        if (_settings is null) return;
        _settings.MetricColors.Clear();
        _settings.Save();
        ChangedEvent.Handlers?.Invoke();
    }

    /// <summary>Colori per serie generiche (es. i programmi più attivi): le misure della palette, in ordine fisso.</summary>
    public static Color[] Series =>
    [
        ColorOf(Metric.Cpu), ColorOf(Metric.Disk), ColorOf(Metric.Download), ColorOf(Metric.Memory),
        Current.Dark ? C("#E24D8B") : C("#C2327A"), Current.Dark ? C("#EB6263") : C("#D63B3C"),
    ];

    private static void Apply()
    {
        var app = Application.Current;
        if (app is null) return;
        app.ThemeMode = Current.Dark ? ThemeMode.Dark : ThemeMode.Light;
        Set(app, "AppPageBrush", Current.Page);
        Set(app, "AppCardBrush", Current.Card);
        Set(app, "AppCardStrokeBrush", Current.Stroke);
        Set(app, "AppSelectedBrush", Current.Selected);
        Set(app, "AppGridBrush", Current.Grid);
        // Tabelle: riga selezionata accesa da una luce del colore principale che parte da sinistra e sfuma,
        // riga nuova in verde tenue.
        var accent = Current.Cpu;
        var dark = Current.Dark;
        var ink = dark ? Colors.White : Colors.Black;
        app.Resources["AppRowSelectedBrush"] = Frozen(new LinearGradientBrush(new GradientStopCollection
        {
            new(WithAlpha(accent, (byte)(dark ? 0x40 : 0x38)), 0), new(WithAlpha(accent, 0x14), 0.7), new(WithAlpha(accent, 0x06), 1),
        }, 0));
        // Scritte di una riga con perdite (traceroute): gli stessi giallo e arancione della barretta, più scuri sul chiaro.
        Set(app, "AppLossLowTextBrush", dark ? Color.FromRgb(0xFA, 0xCC, 0x15) : Color.FromRgb(0x8A, 0x65, 0x00));
        Set(app, "AppLossHighTextBrush", dark ? Color.FromRgb(0xF9, 0x73, 0x16) : Color.FromRgb(0xC2, 0x41, 0x0C));
        Set(app, "AppRowNewBrush", WithAlpha(UiParts.GoodColor, (byte)(Current.Dark ? 0x26 : 0x2E)));
        Set(app, "AppRowMarkBrush", WithAlpha(UiParts.WarnColor, (byte)(Current.Dark ? 0x38 : 0x40)));

        // Stile "Costellazione": luce del colore principale per voci attive, righe e pulsanti.
        Set(app, "AppAccentBrush", dark ? Mix(accent, Colors.White, 0.15) : accent);
        app.Resources["AppActiveFillBrush"] = Frozen(new LinearGradientBrush(
            WithAlpha(accent, (byte)(dark ? 0x52 : 0x30)), WithAlpha(accent, (byte)(dark ? 0x1C : 0x14)), 90));
        app.Resources["AppActiveEdgeBrush"] = Frozen(new LinearGradientBrush(
            WithAlpha(Mix(accent, Colors.White, 0.5), (byte)(dark ? 0x80 : 0x60)), WithAlpha(accent, (byte)(dark ? 0x30 : 0x40)), 90));
        Set(app, "AppRowHoverBrush", WithAlpha(ink, (byte)(dark ? 0x0B : 0x08)));
        app.Resources["AppRowLineBrush"] = Hairline(ink, (byte)(dark ? 0x1A : 0x1C));
        app.Resources["AppHairlineBrush"] = Hairline(dark ? Mix(accent, Colors.White, 0.4) : accent, (byte)(dark ? 0x40 : 0x38));
        app.Resources["AppHairlineVBrush"] = Hairline(dark ? Mix(accent, Colors.White, 0.4) : accent, (byte)(dark ? 0x30 : 0x2C), 90);
        // Linea che chiude ogni sezione (le "schede" non hanno più riquadro): più tenue delle altre.
        app.Resources["AppSectionLineBrush"] = Hairline(dark ? Mix(accent, Colors.White, 0.4) : accent, (byte)(dark ? 0x22 : 0x24));

        // Testi: bianco appena freddo e grigio azzurrato (come nel mockup), invece dei grigi neutri di Fluent.
        if (dark)
        {
            Set(app, "TextFillColorPrimaryBrush", Mix(Color.FromRgb(0xEE, 0xF2, 0xF8), accent, 0.04));
            Set(app, "TextFillColorSecondaryBrush", Mix(Mix(Colors.White, Current.Page, 0.44), accent, 0.12));
            Set(app, "TextFillColorTertiaryBrush", Mix(Mix(Colors.White, Current.Page, 0.6), accent, 0.1));
        }
        else
        {
            app.Resources.Remove("TextFillColorPrimaryBrush");
            app.Resources.Remove("TextFillColorSecondaryBrush");
            app.Resources.Remove("TextFillColorTertiaryBrush");
        }

        // Pulsanti (le risorse che legge lo stile Fluent): vetro scuro con il bordo più chiaro in alto; quelli
        // principali sono una sfumatura luminosa del colore principale.
        app.Resources["ControlCornerRadius"] = new CornerRadius(10);
        Set(app, "ButtonBackground", WithAlpha(ink, (byte)(dark ? 0x0D : 0x0A)));
        Set(app, "ButtonBackgroundPointerOver", WithAlpha(ink, (byte)(dark ? 0x1A : 0x12)));
        Set(app, "ButtonBackgroundPressed", WithAlpha(ink, (byte)(dark ? 0x08 : 0x16)));
        app.Resources["ButtonBorderBrush"] = Frozen(new LinearGradientBrush(
            WithAlpha(Mix(accent, ink, 0.55), (byte)(dark ? 0x50 : 0x40)), WithAlpha(ink, (byte)(dark ? 0x12 : 0x18)), 90));
        app.Resources["ButtonBorderBrushPointerOver"] = Frozen(new LinearGradientBrush(
            WithAlpha(Mix(accent, ink, 0.4), (byte)(dark ? 0x90 : 0x70)), WithAlpha(accent, 0x30), 90));
        var lit = Mix(accent, Colors.White, 0.22);
        var deep = Mix(accent, Colors.Black, 0.28);
        app.Resources["AccentButtonBackground"] = Frozen(new LinearGradientBrush(lit, deep, 90));
        app.Resources["AccentButtonBackgroundPointerOver"] = Frozen(new LinearGradientBrush(Mix(accent, Colors.White, 0.35), Mix(accent, Colors.Black, 0.12), 90));
        app.Resources["AccentButtonBackgroundPressed"] = Frozen(new LinearGradientBrush(deep, Mix(accent, Colors.Black, 0.4), 90));
        app.Resources["AccentButtonBorderBrush"] = Frozen(new LinearGradientBrush(WithAlpha(Colors.White, 0x66), WithAlpha(deep, 0xFF), 90));
        app.Resources["AccentButtonBorderBrushPointerOver"] = app.Resources["AccentButtonBorderBrush"];
        Set(app, "AccentButtonForeground", Colors.White);
        Set(app, "AccentButtonForegroundPointerOver", Colors.White);

        // Pulsante "pericoloso" (Blocca, Elimina…): come quello principale ma rosso. È lo stile Fluent dei pulsanti
        // principali con i suoi colori sostituiti nelle risorse dello stile stesso.
        if (app.TryFindResource("AccentButtonStyle") is Style accentStyle)
        {
            var red = UiParts.AlertColor;
            var danger = new Style(typeof(Button), accentStyle);
            danger.Resources["AccentButtonBackground"] = Frozen(new LinearGradientBrush(Mix(red, Colors.White, 0.18), Mix(red, Colors.Black, 0.25), 90));
            danger.Resources["AccentButtonBackgroundPointerOver"] = Frozen(new LinearGradientBrush(Mix(red, Colors.White, 0.32), Mix(red, Colors.Black, 0.1), 90));
            danger.Resources["AccentButtonBackgroundPressed"] = Frozen(new LinearGradientBrush(Mix(red, Colors.Black, 0.25), Mix(red, Colors.Black, 0.4), 90));
            danger.Resources["AccentButtonBorderBrush"] = Frozen(new LinearGradientBrush(WithAlpha(Colors.White, 0x60), Mix(red, Colors.Black, 0.25), 90));
            danger.Resources["AccentButtonBorderBrushPointerOver"] = danger.Resources["AccentButtonBorderBrush"];
            app.Resources["DangerButtonStyle"] = danger;
        }

        // Intestazioni delle tabelle: nessun riquadro né separatori, solo la linea sottile sotto.
        Set(app, "DataGridColumnHeaderBackground", Colors.Transparent);
        Set(app, "DataGridHeaderBackgroundPointerOver", WithAlpha(ink, (byte)(dark ? 0x0B : 0x08)));
        Set(app, "DataGridHeaderBackgroundPressed", WithAlpha(ink, (byte)(dark ? 0x06 : 0x0C)));
        Set(app, "DataGridHeaderSeparatorBrush", Colors.Transparent);
        // (Ogni intestazione ha il suo bordo: una tinta unita, perché una sfumatura si ripeterebbe colonna per colonna.)
        Set(app, "DataGridHeaderBorderBrush", WithAlpha(dark ? Mix(accent, Colors.White, 0.4) : accent, (byte)(dark ? 0x38 : 0x30)));
        Set(app, "DataGridHeaderBorderBrushPointerOver", WithAlpha(accent, 0x90));
        Set(app, "DataGridHeaderBorderBrushPressed", WithAlpha(accent, 0xB0));

        // Caselle di testo (tutte, anche quelle numeriche delle soglie): fondo "incassato" e bordo ben visibile,
        // perché si capisca che ci si può scrivere; bordo del colore principale quando la casella è attiva.
        // Sono le risorse che lo stile Fluent delle caselle legge: definirle qui le cambia in tutta l'app.
        var inkColor = ink;
        Set(app, "TextControlBackground", Current.Dark ? WithAlpha(Colors.Black, 0x59) : Colors.White);
        Set(app, "TextControlBackgroundPointerOver", Current.Dark ? WithAlpha(Colors.Black, 0x40) : Colors.White);
        Set(app, "TextControlBackgroundFocused", Current.Dark ? WithAlpha(Colors.Black, 0x73) : Colors.White);
        Set(app, "TextControlElevationBorderBrush", WithAlpha(inkColor, (byte)(Current.Dark ? 0x5C : 0x66)));
        Set(app, "TextControlBorderBrushPointerOver", WithAlpha(inkColor, (byte)(Current.Dark ? 0x99 : 0xA0)));
        Set(app, "TextControlBorderBrushFocused", Current.Cpu);

        // Schede con un po' di profondità: sfumatura dall'alto, appena trasparenti (lo sfondo punteggiato si intravede)
        // e bordo più chiaro in alto che in basso, come una superficie in rilievo.
        // Nei temi scuri (stile "Costellazione") le schede sono vetro quasi trasparente: lo sfondo a puntini e gli aloni
        // passano attraverso, il bordo è luce in alto che sparisce verso il basso, così non si vede un riquadro netto.
        if (dark)
        {
            var glassTop = Mix(Current.Card, Colors.White, 0.07);
            app.Resources["AppCardFillBrush"] = Frozen(new LinearGradientBrush(WithAlpha(glassTop, 0x8C), WithAlpha(Current.Card, 0x4D), 90));
            app.Resources["AppCardEdgeBrush"] = Frozen(new LinearGradientBrush(new GradientStopCollection
            {
                new(WithAlpha(Mix(accent, Colors.White, 0.6), 0x38), 0), new(WithAlpha(Colors.White, 0x0E), 0.45), new(WithAlpha(Colors.White, 0x00), 1),
            }, 90));
        }
        else
        {
            const byte alpha = 0xE6; // 90%
            app.Resources["AppCardFillBrush"] = Frozen(new LinearGradientBrush(WithAlpha(Current.Card, alpha), WithAlpha(Current.Card, alpha), 90));
            app.Resources["AppCardEdgeBrush"] = Frozen(new LinearGradientBrush(WithAlpha(ink, 0x24), WithAlpha(ink, 0x14), 90));
        }
        Set(app, "AppInsetBrush", WithAlpha(Colors.Black, (byte)(Current.Dark ? 0x4D : 0x12)));

        // Menu del tasto destro, sottomenu e suggerimenti in vetro scuro con un alone del colore principale sul bordo;
        // barre di scorrimento del colore principale (migliorie 4 e 5 approvate il 10/12). Solo nei temi scuri.
        string[] glass = ["ContextMenuBackground", "FlyoutBackground", "ToolTipBackgroundBrush"];
        string[] glassEdge = ["ContextMenuBorderBrush", "FlyoutBorderBrush", "ToolTipBorderBrush"];
        if (dark)
        {
            var top = Mix(Current.Page, Colors.White, 0.09);
            var fill = Frozen(new LinearGradientBrush(WithAlpha(Mix(top, accent, 0.08), 0xF2), WithAlpha(Mix(Current.Page, Colors.White, 0.03), 0xF5), 90));
            var edge = Frozen(new LinearGradientBrush(WithAlpha(Mix(accent, Colors.White, 0.35), 0x90), WithAlpha(accent, 0x28), 90));
            foreach (var key in glass) app.Resources[key] = fill;
            foreach (var key in glassEdge) app.Resources[key] = edge;
            Set(app, "ScrollBarThumbFill", WithAlpha(Mix(accent, Colors.White, 0.25), 0xA0));
        }
        else
        {
            foreach (var key in glass.Concat(glassEdge).Append("ScrollBarThumbFill")) app.Resources.Remove(key);
        }
        ChangedEvent.Handlers?.Invoke();
    }

    private static Brush Frozen(Brush brush)
    {
        brush.Freeze();
        return brush;
    }

    /// <summary>Linea sottile che si accende al centro e sfuma a zero ai due lati.</summary>
    private static Brush Hairline(Color c, byte alpha, double angle = 0) => Frozen(new LinearGradientBrush(new GradientStopCollection
    {
        new(WithAlpha(c, 0), 0), new(WithAlpha(c, alpha), 0.18), new(WithAlpha(c, alpha), 0.82), new(WithAlpha(c, 0), 1),
    }, angle));

    private static Color WithAlpha(Color c, byte alpha) => Color.FromArgb(alpha, c.R, c.G, c.B);

    private static Color Mix(Color a, Color b, double amount) => Color.FromRgb(
        (byte)(a.R + (b.R - a.R) * amount), (byte)(a.G + (b.G - a.G) * amount), (byte)(a.B + (b.B - a.B) * amount));

    private static void Set(Application app, string key, Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        app.Resources[key] = brush;
    }

    private static bool TryParse(string hex, out Color color)
    {
        color = default;
        if (hex.Length != 7 || hex[0] != '#' ||
            !int.TryParse(hex.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb))
            return false;
        color = Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
        return true;
    }
}
