using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace IntExt.App;

/// <summary>Scelte di accessibilità (UiSettings.Accessibility): valgono subito e restano salvate.</summary>
public sealed class AccessibilitySettings
{
    /// <summary>Dimensione di testo e interfaccia: 0,9 – 1,5 (1 = 100 %).</summary>
    public double TextScale { get; set; } = 1;

    /// <summary>"normal", "high" (alto contrasto) o "windows" (alto contrasto solo se acceso in Windows).</summary>
    public string Contrast { get; set; } = "windows";

    /// <summary>"windows" (segue "Effetti animazione" di Windows), "full", "reduced" o "none".</summary>
    public string Motion { get; set; } = "windows";

    /// <summary>Colori degli stati: "standard", "redgreen" (deuteranopia/protanopia), "blueyellow" (tritanopia), "mono".</summary>
    public string Palette { get; set; } = "standard";

    /// <summary>Forme accanto ai colori degli stati: ● sicuro, ▲ attenzione, ■ pericolo.</summary>
    public bool Shapes { get; set; }

    /// <summary>Bordo marcato attorno all'elemento attivo da tastiera.</summary>
    public bool StrongFocus { get; set; } = true;

    /// <summary>Altezza delle righe delle tabelle: "comfy", "normal" o "tight".</summary>
    public string RowSpacing { get; set; } = "normal";
}

/// <summary>
/// Applica le scelte di accessibilità a tutta l'app: zoom di testo e interfaccia su ogni finestra, alto contrasto,
/// animazioni ridotte, colori degli stati per chi non distingue bene i colori, forme, evidenza del fuoco, righe.
/// </summary>
public static class Accessibility
{
    public const double MinScale = 0.9, MaxScale = 1.5;

    private static UiSettings? _settings;
    private static readonly List<WeakReference<DataGrid>> Grids = new();

    /// <summary>Scatta dopo ogni cambio (scene, tabelle e pagine si adeguano).</summary>
    private static readonly ScopedEvent<Action> ChangedEvent = new();
    public static event Action? Changed { add => ChangedEvent.Add(value); remove => ChangedEvent.Remove(value); }

    public static AccessibilitySettings Options => _settings?.Accessibility ?? new AccessibilitySettings();

    /// <summary>Animazioni ridotte: scene ferme, numeri senza scorrimento.</summary>
    public static bool ReducedMotion => Options.Motion switch
    {
        "reduced" or "none" => true,
        "full" => false,
        _ => !SystemParameters.ClientAreaAnimation,
    };

    /// <summary>
    /// A batteria le scene si fermano (portatili), salvo Animazioni «Complete»: chi le sceglie le vuole sempre (1.1.0).
    /// «Ridotte» e «Nessuna» le tengono già ferme.
    /// </summary>
    public static bool PausesOnBattery => Options.Motion != "full";

    public static bool HighContrast => Options.Contrast switch
    {
        "high" => true,
        "normal" => false,
        _ => SystemParameters.HighContrast,
    };

    /// <summary>Al primo avvio dell'interfaccia: colori degli stati, zoom per ogni finestra, contrasto e fuoco.</summary>
    public static void Initialize(UiSettings settings)
    {
        _settings = settings;
        ApplyPalette();
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((s, _) =>
        {
            if (s is Window w) ApplyScale(w);
        }));
        ThemeManager.Changed += () => { if (HighContrast) ApplyContrast(); };
        SystemParameters.StaticPropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(SystemParameters.HighContrast) or nameof(SystemParameters.ClientAreaAnimation)) Refresh();
        };
        ApplyContrast();
        ApplyFocus();
    }

    /// <summary>Cambia una scelta, salva e applica subito.</summary>
    public static void Change(Action<AccessibilitySettings> change)
    {
        if (_settings is null) return;
        change(_settings.Accessibility);
        _settings.Accessibility.TextScale = Math.Round(Math.Clamp(_settings.Accessibility.TextScale, MinScale, MaxScale), 2);
        _settings.Save();
        Refresh();
    }

    /// <summary>Testo più grande o più piccolo di un passo (Ctrl+più, Ctrl+meno); 0 = torna al 100 %.</summary>
    public static void Zoom(int step) => Change(o => o.TextScale = step == 0 ? 1 : o.TextScale + step * 0.1);

    private static void Refresh()
    {
        ApplyPalette();
        if (Application.Current is { } app) foreach (Window w in app.Windows) ApplyScale(w);
        ApplyContrast();
        ApplyFocus();
        ApplyRows();
        ChangedEvent.Handlers?.Invoke();
    }

    // ---------------- Zoom ----------------

    private static void ApplyScale(Window window)
    {
        if (window.Content is not FrameworkElement root) return;
        var s = Options.TextScale;
        root.LayoutTransform = Math.Abs(s - 1) < 0.01 ? Transform.Identity : new ScaleTransform(s, s);
    }

    // ---------------- Contrasto ----------------

    private static bool _contrastApplied;

    private static void ApplyContrast()
    {
        var app = Application.Current;
        if (app is null) return;
        if (!HighContrast)
        {
            if (!_contrastApplied) return;
            _contrastApplied = false;
            ThemeManager.Reapply();
            return;
        }
        _contrastApplied = true;
        void Set(string key, Color c)
        {
            var b = new SolidColorBrush(c);
            b.Freeze();
            app.Resources[key] = b;
        }
        Set("AppPageBrush", Colors.Black);
        Set("AppCardBrush", Colors.Black);
        Set("AppCardFillBrush", Colors.Black);
        Set("AppInsetBrush", Colors.Black);
        Set("AppSelectedBrush", Color.FromRgb(0x33, 0x33, 0x33));
        foreach (var line in new[] { "AppCardStrokeBrush", "AppCardEdgeBrush", "AppGridBrush", "AppRowLineBrush", "AppHairlineBrush", "AppHairlineVBrush", "AppSectionLineBrush" })
            Set(line, Color.FromRgb(0xC8, 0xC8, 0xC8));
        Set("AppAccentBrush", Color.FromRgb(0xFF, 0xFF, 0x00));
        Set("AppActiveFillBrush", Color.FromArgb(0x55, 0xFF, 0xFF, 0x00));
        Set("AppActiveEdgeBrush", Color.FromRgb(0xFF, 0xFF, 0x00));
        Set("AppRowSelectedBrush", Color.FromArgb(0x66, 0xFF, 0xFF, 0x00));
        Set("AppRowHoverBrush", Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF));
        Set("TextFillColorPrimaryBrush", Colors.White);
        Set("TextFillColorSecondaryBrush", Colors.White);
        Set("TextFillColorTertiaryBrush", Color.FromRgb(0xE0, 0xE0, 0xE0));
    }

    // ---------------- Fuoco ----------------

    private static void ApplyFocus()
    {
        var app = Application.Current;
        if (app is null) return;
        if (!Options.StrongFocus)
        {
            app.Resources.Remove(SystemParameters.FocusVisualStyleKey);
            return;
        }
        var rect = new FrameworkElementFactory(typeof(Rectangle));
        rect.SetValue(Shape.StrokeThicknessProperty, 2.5);
        rect.SetValue(Rectangle.RadiusXProperty, 4.0);
        rect.SetValue(Rectangle.RadiusYProperty, 4.0);
        rect.SetValue(FrameworkElement.MarginProperty, new Thickness(-3));
        rect.SetValue(UIElement.SnapsToDevicePixelsProperty, true);
        rect.SetResourceReference(Shape.StrokeProperty, "AppAccentBrush");
        var style = new Style(typeof(Control));
        style.Setters.Add(new Setter(Control.TemplateProperty, new ControlTemplate(typeof(Control)) { VisualTree = rect }));
        style.Seal();
        app.Resources[SystemParameters.FocusVisualStyleKey] = style;
    }

    // ---------------- Righe delle tabelle ----------------

    public static double RowHeight => Options.RowSpacing switch
    {
        "comfy" => 46,
        "tight" => 28,
        _ => 36,
    };

    /// <summary>Tabella che segue lo spazio tra le righe scelto (la registra TableSetup).</summary>
    public static void Track(DataGrid grid)
    {
        grid.MinRowHeight = RowHeight;
        Grids.RemoveAll(w => !w.TryGetTarget(out _));
        Grids.Add(new WeakReference<DataGrid>(grid));
    }

    private static void ApplyRows()
    {
        foreach (var w in Grids)
            if (w.TryGetTarget(out var grid))
            {
                grid.MinRowHeight = RowHeight;
                WholeRows.Later(grid); // righe più alte o più basse: cambia quante ne stanno intere
            }
    }

    // ---------------- Colori degli stati ----------------

    /// <summary>Colori sicuro, attenzione, pericolo per ogni palette (provati per le diverse forme di daltonismo).</summary>
    private static (Color Good, Color Warn, Color Alert) PaletteColors(string id) => id switch
    {
        "redgreen" => (Color.FromRgb(0x56, 0xB4, 0xE9), Color.FromRgb(0xF0, 0xE4, 0x42), Color.FromRgb(0xD5, 0x5E, 0x00)),
        "blueyellow" => (Color.FromRgb(0x2E, 0xD3, 0xB7), Color.FromRgb(0xFF, 0x8F, 0xD1), Color.FromRgb(0xFF, 0x3B, 0x30)),
        "mono" => (Color.FromRgb(0xF2, 0xF2, 0xF2), Color.FromRgb(0xA8, 0xA8, 0xA8), Color.FromRgb(0x6E, 0x6E, 0x6E)),
        _ => (Color.FromRgb(0x10, 0xB9, 0x81), Color.FromRgb(0xF5, 0x9E, 0x0B), Color.FromRgb(0xE0, 0x3E, 0x3E)),
    };

    private static void ApplyPalette()
    {
        var (good, warn, alert) = PaletteColors(Options.Palette);
        UiParts.SetStatusColors(good, warn, alert);
    }

    /// <summary>Forma da mettere davanti a un testo di stato del colore dato ("" se le forme sono spente o il colore non è uno stato).</summary>
    public static string ShapeFor(Color tone)
    {
        if (!Options.Shapes) return "";
        if (tone == UiParts.GoodColor) return "● ";
        if (tone == UiParts.WarnColor) return "▲ ";
        if (tone == UiParts.AlertColor) return "■ ";
        return "";
    }
}
