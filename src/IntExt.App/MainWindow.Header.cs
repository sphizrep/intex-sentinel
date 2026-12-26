using System.Windows;
using System.Windows.Controls;

namespace IntExt.App;

/// <summary>
/// L'intestazione in una finestra stretta (o con il testo ingrandito): quando nome, sezioni e pulsanti non ci stanno tutti si
/// accorcia un passo alla volta, dalle scritte che servono meno, invece di tagliare i pulsanti. Restano sempre tutti i
/// pulsanti, con l'icona e il suggerimento; tornando larga la finestra tornano le scritte.
/// </summary>
public partial class MainWindow
{
    private static readonly Thickness SectionBarMargin = new(36, 0, 0, 0);
    private static readonly Thickness SectionBarNarrow = new(12, 0, 0, 0);

    /// <summary>Scritte tolte finora: 0 = intestazione intera, <see cref="HeaderLevels"/> = solo icone.</summary>
    private int _headerLevel;
    private const int HeaderLevels = 7;

    /// <summary>Quanto spazio ha liberato ogni passo, per sapere quando si può tornare indietro senza provarci.</summary>
    private readonly double[] _headerSaved = new double[HeaderLevels];
    private bool _headerQueued;
    private int _headerFits;

    private void SetupHeader()
    {
        foreach (var part in new FrameworkElement[] { HeaderBar, SectionBar, AlertsButton, ServiceChip })
            part.SizeChanged += (_, e) => { if (e.WidthChanged) QueueHeader(); };
    }

    /// <summary>Un controllo solo per più cambi insieme, e mai dentro il giro di disposizione che li ha provocati.</summary>
    private void QueueHeader()
    {
        if (_headerQueued) return;
        _headerQueued = true;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () =>
        {
            _headerQueued = false;
            FitHeader();
        });
    }

    /// <summary>Icona e scritta di ogni sezione.</summary>
    private (UIElement Icon, UIElement Label)[] SectionParts() =>
        SectionBar.Children.OfType<RadioButton>().Select(b => ((Panel)b.Content).Children).Select(c => (c[0], c[1])).ToArray();

    /// <summary>Accorcia o allunga l'intestazione solo se serve: quando va già bene non tocca niente.</summary>
    private void FitHeader()
    {
        var available = HeaderBar.ActualWidth;
        if (available <= 0) return;
        _headerFits++;
        var width = HeaderWidth();
        if (width > available)
        {
            while (width > available && _headerLevel < HeaderLevels) width = ShortenHeader(width);
            return;
        }
        while (_headerLevel > 0 && width + _headerSaved[_headerLevel - 1] <= available - 1)
        {
            ShowHeader(_headerLevel - 1);
            width = HeaderWidth();
            if (width <= available) continue;
            ShortenHeader(width); // una scritta nel frattempo si è allungata: si resta come prima
            break;
        }
    }

    private double ShortenHeader(double width)
    {
        ShowHeader(_headerLevel + 1);
        var now = HeaderWidth();
        _headerSaved[_headerLevel - 1] = width - now;
        return now;
    }

    private void ShowHeader(int level)
    {
        static Visibility If(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;
        _headerLevel = level;
        BrandText.Visibility = If(level < 1);
        SettingsButtonText.Visibility = If(level < 2);
        SectionBar.Margin = level < 3 ? SectionBarMargin : SectionBarNarrow;
        AlertsButtonText.Visibility = If(level < 4);
        ServiceChipText.Visibility = If(level < 5);
        foreach (var (icon, label) in SectionParts())
        {
            icon.Visibility = If(level != 6); // prima via le icone; se non basta, le icone al posto dei nomi
            label.Visibility = If(level < 7);
        }
        // Una scritta che sparisce avvisa solo chi la contiene: senza un giro di disposizione la misura che segue sarebbe
        // ancora quella di prima, e l'intestazione si accorcerebbe e allungherebbe all'infinito.
        HeaderBar.UpdateLayout();
    }

    /// <summary>Larghezza che serve all'intestazione com'è adesso.</summary>
    private double HeaderWidth()
    {
        var width = 0d;
        foreach (UIElement part in HeaderBar.Children)
        {
            part.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            width += part.DesiredSize.Width; // comprende i margini
        }
        return width;
    }

    /// <summary>Per il collaudo: larghezza della finestra, che cosa è rimasto scritto e i pulsanti che escono dall'intestazione.</summary>
    internal string SelfTestHeader()
    {
        SelfTestSettle();
        var cut = HeaderBar.Children.OfType<FrameworkElement>().Where(p => p.IsVisible).Where(p =>
        {
            var left = p.TranslatePoint(new Point(), HeaderBar).X;
            return left < -0.5 || left + p.ActualWidth > HeaderBar.ActualWidth + 0.5 || LayoutInformationClipped(p);
        }).Select(p => p.Name is { Length: > 0 } name ? name : "logo").ToList();
        var sections = SectionParts();
        string Shown(UIElement e) => e.Visibility == Visibility.Visible ? "sì" : "no";
        return $"{ActualWidth:0} px: nome {Shown(BrandText)}, Impostazioni {Shown(SettingsButtonText)}, Avvisi {Shown(AlertsButtonText)}, " +
               $"protezione {Shown(ServiceChipText)}, icone delle sezioni {Shown(sections[0].Icon)}, nomi delle sezioni {Shown(sections[0].Label)} · controlli finora {_headerFits} · " +
               (cut.Count == 0 ? "niente di tagliato" : "TAGLIATI: " + string.Join(", ", cut));
    }

    private static bool LayoutInformationClipped(FrameworkElement part) =>
        System.Windows.Controls.Primitives.LayoutInformation.GetLayoutClip(part) is not null;
}
