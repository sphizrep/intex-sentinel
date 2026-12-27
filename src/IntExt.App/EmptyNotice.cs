using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace IntExt.App;

/// <summary>
/// Lo stato vuoto delle tabelle (<see cref="TableEmptyState"/>) per una zona che non è una tabella: la stessa piccola
/// costellazione, un titolo e le righe sotto, al centro. Serve a RiR, BGP e DNS, che prima della prima ricerca mostrava
/// una riga di testo al posto del disegno usato dalle tabelle vuote (revisione della 1.3.0).
/// </summary>
internal sealed class EmptyNotice : StackPanel
{
    private readonly TextBlock? _first;

    /// <summary>La prima riga sotto il titolo, quando il motivo può cambiare (il servizio non risponde, manca il driver).</summary>
    public string Detail
    {
        set { if (_first is not null && _first.Text != value) _first.Text = value; }
    }

    /// <summary>
    /// Senza il disegno e in alto a sinistra, come la prima riga di un elenco: per le zone che hanno già un disegno dietro
    /// (il logo in filigrana delle Panoramiche), dove la costellazione al centro gli finirebbe sopra.
    /// </summary>
    public bool Plain
    {
        init
        {
            if (!value) return;
            Children.RemoveAt(0);
            HorizontalAlignment = HorizontalAlignment.Left;
            VerticalAlignment = VerticalAlignment.Top;
            Margin = new Thickness(0, 4, 0, 0);
            foreach (var line in Children.OfType<TextBlock>())
            {
                line.HorizontalAlignment = HorizontalAlignment.Left;
                line.TextAlignment = TextAlignment.Left;
            }
        }
    }

    public EmptyNotice(string title, params string[] details)
    {
        HorizontalAlignment = HorizontalAlignment.Center;
        Margin = new Thickness(0, 30, 0, 30);
        Children.Add(new Sky());
        var head = new TextBlock { Text = title, FontSize = 14, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 4) };
        head.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
        Children.Add(head);
        foreach (var detail in details)
        {
            var line = UiParts.Caption(detail, wrap: true);
            line.HorizontalAlignment = HorizontalAlignment.Center;
            line.TextAlignment = TextAlignment.Center;
            line.MaxWidth = 640;
            line.Margin = new Thickness(0, 0, 0, 3);
            Children.Add(line);
            _first ??= line;
        }
    }

    /// <summary>La costellazione delle tabelle vuote, nel colore del tema.</summary>
    private sealed class Sky : FrameworkElement
    {
        public Sky()
        {
            Width = 150;
            Height = 58;
            HorizontalAlignment = HorizontalAlignment.Center;
            IsHitTestVisible = false;
            ThemeManager.Changed += InvalidateVisual;
        }

        protected override void OnRender(DrawingContext dc) =>
            TableEmptyState.DrawConstellation(dc, new Point(ActualWidth / 2 - 3, 26), ThemeManager.ColorOf(Metric.Cpu));
    }
}
