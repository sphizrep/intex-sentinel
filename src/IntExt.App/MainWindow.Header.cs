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

    private bool _fittingHeader;

    private void SetupHeader()
    {
        foreach (var part in new FrameworkElement[] { HeaderBar, SectionBar, AlertsButton, ServiceChip })
            part.SizeChanged += (_, e) => { if (e.WidthChanged) FitHeader(); };
    }

    /// <summary>Icona e scritta di ogni sezione.</summary>
    private (UIElement Icon, UIElement Label)[] SectionParts() =>
        SectionBar.Children.OfType<RadioButton>().Select(b => ((Panel)b.Content).Children).Select(c => (c[0], c[1])).ToArray();

    private void FitHeader()
    {
        if (_fittingHeader || HeaderBar.ActualWidth <= 0) return;
        _fittingHeader = true;
        try
        {
            var sections = SectionParts();
            void Sections(bool icons, bool labels)
            {
                foreach (var (icon, label) in sections)
                {
                    icon.Visibility = icons ? Visibility.Visible : Visibility.Collapsed;
                    label.Visibility = labels ? Visibility.Visible : Visibility.Collapsed;
                }
            }

            BrandText.Visibility = SettingsButtonText.Visibility = AlertsButtonText.Visibility = ServiceChipText.Visibility = Visibility.Visible;
            SectionBar.Margin = SectionBarMargin;
            Sections(icons: true, labels: true);
            Action[] steps =
            [
                () => BrandText.Visibility = Visibility.Collapsed,
                () => SettingsButtonText.Visibility = Visibility.Collapsed,
                () => SectionBar.Margin = SectionBarNarrow,
                () => AlertsButtonText.Visibility = Visibility.Collapsed,
                () => ServiceChipText.Visibility = Visibility.Collapsed,
                () => Sections(icons: false, labels: true),
                () => Sections(icons: true, labels: false),
            ];
            foreach (var step in steps)
            {
                if (HeaderWidth() <= HeaderBar.ActualWidth) break;
                step();
            }
            HeaderBar.InvalidateMeasure(); // le misure prese qui erano senza limiti di larghezza
        }
        finally { _fittingHeader = false; }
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
               $"protezione {Shown(ServiceChipText)}, icone delle sezioni {Shown(sections[0].Icon)}, nomi delle sezioni {Shown(sections[0].Label)} · " +
               (cut.Count == 0 ? "niente di tagliato" : "TAGLIATI: " + string.Join(", ", cut));
    }

    private static bool LayoutInformationClipped(FrameworkElement part) =>
        System.Windows.Controls.Primitives.LayoutInformation.GetLayoutClip(part) is not null;
}
