using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace IntExt.App;

/// <summary>Pezzi ricorrenti delle pagine costruite da codice: schede, titoli, valori grandi, riquadri di riepilogo.</summary>
internal static class UiParts
{
    public static readonly Brush AlertBrush = ChartShapes.Solid(Color.FromRgb(0xE0, 0x3E, 0x3E));
    public static readonly Brush WarnBrush = ChartShapes.Solid(Color.FromRgb(0xF5, 0x9E, 0x0B));
    public static readonly Brush GoodBrush = ChartShapes.Solid(Color.FromRgb(0x10, 0xB9, 0x81));

    /// <summary>Perdite di pacchetti nel percorso: giallo sotto la metà, arancione dalla metà in su, mai rosso (il rosso è delle blacklist).</summary>
    public static readonly Brush LossLowBrush = ChartShapes.Solid(Color.FromRgb(0xFA, 0xCC, 0x15));
    public static readonly Brush LossHighBrush = ChartShapes.Solid(Color.FromRgb(0xF9, 0x73, 0x16));

    /// <summary>Gli stessi due colori come sfondo di una riga intera.</summary>
    public static readonly Brush LossLowRowBrush = ChartShapes.Solid(Color.FromArgb(0x48, 0xFA, 0xCC, 0x15));
    public static readonly Brush LossHighRowBrush = ChartShapes.Solid(Color.FromArgb(0x58, 0xF9, 0x73, 0x16));

    /// <summary>Barretta di un router intermedio che non risponde: grigia, non è un problema.</summary>
    public static readonly Brush LossQuietBrush = ChartShapes.Solid(Color.FromArgb(0x70, 0x94, 0xA3, 0xB8));

    public static Border Card(UIElement child)
    {
        var card = new Border { Child = child };
        card.SetResourceReference(FrameworkElement.StyleProperty, "Card");
        return card;
    }

    public static TextBlock Title(string text)
    {
        var t = new TextBlock { Text = text };
        t.SetResourceReference(FrameworkElement.StyleProperty, "CardTitle");
        return t;
    }

    public static TextBlock Caption(string text, bool wrap = false)
    {
        var t = new TextBlock { Text = text, HorizontalAlignment = HorizontalAlignment.Left };
        t.SetResourceReference(FrameworkElement.StyleProperty, "Caption");
        if (wrap) t.TextWrapping = TextWrapping.Wrap;
        else t.TextTrimming = TextTrimming.CharacterEllipsis;
        return t;
    }

    public static TextBlock Big()
    {
        var t = new TextBlock { Text = "—", TextTrimming = TextTrimming.CharacterEllipsis };
        t.SetResourceReference(FrameworkElement.StyleProperty, "BigValue");
        return t;
    }

    /// <summary>
    /// Riepilogo senza riquadro (stile "Costellazione"): etichetta con un puntino luminoso del colore della misura, valore grande
    /// luminoso e una riga di dettaglio; le voci sono separate da una linea verticale sottile. Con <paramref name="click"/> è cliccabile.
    /// Il motivo geometrico delle vecchie schede è diventato il colore del puntino.
    /// </summary>
    public static Border Kpi(string label, TextBlock value, TextBlock? detail = null, bool last = false, Action? click = null, string? toolTip = null,
        MotifKind? motif = null, Color? motifColor = null, Metric? motifMetric = null)
    {
        var panel = new StackPanel();
        panel.Children.Add(motif is not null || motifColor is not null || motifMetric is not null
            ? WithBeacon(Caption(label), motifColor, motifMetric)
            : Caption(label));
        panel.Children.Add(Glowing(value));
        if (detail is not null) panel.Children.Add(detail);
        var cell = new Border { Child = panel };
        cell.SetResourceReference(FrameworkElement.StyleProperty, last ? "KpiCellLast" : "KpiCell");
        if (toolTip is not null) cell.ToolTip = toolTip;
        if (click is not null)
        {
            cell.Cursor = System.Windows.Input.Cursors.Hand;
            cell.MouseLeftButtonUp += (_, _) => click();
        }
        return cell;
    }

    /// <summary>
    /// Posto da lasciare a destra, dentro una zona che scorre, per la sua barra di scorrimento: la barra è larga 12 pixel
    /// e si disegna sopra il contenuto (misurato nella build di prova), quindi senza questo spazio copre la fine delle righe.
    /// </summary>
    public const double ScrollBarRoom = 14;

    /// <summary>
    /// La riga sotto il valore di un riepilogo su due righe, invece che tagliata con «…» dopo la prima (revisione della
    /// 1.3.0: sotto «Collegamento» si leggeva «… · questo PC 1…»). Il posto delle due righe è sempre tenuto: questi testi
    /// cambiano mentre si guarda la pagina e, passando da una riga a due, sposterebbero tutto quello che sta sotto.
    /// Va usata solo per i testi che di norma non stanno in una riga; oltre le due righe resta «…».
    /// </summary>
    public static TextBlock TwoLines(TextBlock detail)
    {
        detail.TextWrapping = TextWrapping.Wrap;
        detail.TextTrimming = TextTrimming.CharacterEllipsis;
        detail.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
        void Fit()
        {
            // Altezza di riga fissa (un terzo più del carattere, come quella naturale): le due righe misurano sempre uguale.
            var line = Math.Round(detail.FontSize * 4 / 3);
            detail.LineHeight = line;
            detail.MinHeight = detail.MaxHeight = line * 2;
        }
        Fit();
        detail.Loaded += (_, _) => Fit(); // la misura del carattere arriva con lo stile, quando la scritta entra nella pagina
        return detail;
    }

    /// <summary>
    /// Un valore scritto più piccolo degli altri della stessa fila (un indirizzo, che grande non ci starebbe) prende
    /// l'altezza di un valore grande e si appoggia sulla stessa linea di base: da solo stava più in alto e tirava su
    /// anche la riga sotto (revisione della 1.3.0, «Access point» in Collegamento). Lo spazio è un margine e non un
    /// bordo interno: l'alone dietro il valore (<see cref="Glowing"/>) segue il margine, il bordo interno no.
    /// </summary>
    public static void OnBigLine(TextBlock small, TextBlock big)
    {
        var top = Math.Round(big.FontFamily.Baseline * big.FontSize - small.FontFamily.Baseline * small.FontSize);
        var bottom = Math.Round(big.FontFamily.LineSpacing * big.FontSize - top - small.FontFamily.LineSpacing * small.FontSize);
        var margin = new Thickness(0, Math.Clamp(top, 0, 40), 0, Math.Clamp(bottom, 0, 40));
        if (small.Margin != margin) small.Margin = margin;
    }

    /// <summary>
    /// Mette il puntino colorato davanti all'etichetta di un riepilogo già costruito (es. definito nello XAML):
    /// la voce è un Border il cui figlio è uno StackPanel che comincia con l'etichetta. Se la forma è diversa non fa nulla.
    /// </summary>
    public static void AddBeacon(Border? cell, Color? color = null, Metric? metric = null)
    {
        if (cell?.Child is not Panel panel || panel.Children.Count == 0 || panel.Children[0] is not TextBlock caption) return;
        panel.Children.RemoveAt(0);
        panel.Children.Insert(0, WithBeacon(caption, color, metric));
    }

    /// <summary>La voce di riepilogo (Border) che contiene un elemento, risalendo i genitori; null se non c'è.</summary>
    public static Border? KpiCellOf(FrameworkElement element)
    {
        for (var e = element.Parent as FrameworkElement; e is not null; e = e.Parent as FrameworkElement)
            if (e is Border b) return b;
        return null;
    }

    private static DockPanel WithBeacon(UIElement caption, Color? color, Metric? metric)
    {
        var head = new DockPanel { LastChildFill = true };
        var dot = ColorBeacon(metric is { } m ? ThemeManager.ColorOf(m) : color ?? Color.FromRgb(0x7F, 0xC4, 0xFF));
        if (metric is { } metricKey)
        {
            // Iscrizione all'evento statico solo mentre il puntino è a schermo (niente perdite se la pagina viene ricreata).
            void Update() => Recolor(dot, ThemeManager.ColorOf(metricKey));
            dot.Loaded += (_, _) => { ThemeManager.Changed -= Update; ThemeManager.Changed += Update; Update(); };
            dot.Unloaded += (_, _) => ThemeManager.Changed -= Update;
        }
        DockPanel.SetDock(dot, Dock.Left);
        head.Children.Add(dot);
        head.Children.Add(caption);
        return head;
    }

    /// <summary>Puntino di un colore dato, con alone (si sfoca solo l'alone).</summary>
    private static Grid ColorBeacon(Color color)
    {
        var g = new Grid { Width = 12, Height = 12, Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
        g.Children.Add(new System.Windows.Shapes.Ellipse { Width = 12, Height = 12, Opacity = 0.65, Effect = new System.Windows.Media.Effects.BlurEffect { Radius = 5 } });
        g.Children.Add(new System.Windows.Shapes.Ellipse { Width = 6, Height = 6 });
        Recolor(g, color);
        return g;
    }

    private static void Recolor(Grid beacon, Color color)
    {
        var brush = ChartShapes.Solid(color);
        foreach (var e in beacon.Children.OfType<System.Windows.Shapes.Ellipse>()) e.Fill = brush;
    }

    /// <summary>
    /// Valore grande "luminoso", come i numeri sopra le scene delle Panoramiche: dietro al testo c'è una sua copia
    /// sfocata dello stesso colore. Si sfoca solo la copia, così il testo resta nitido.
    /// </summary>
    public static FrameworkElement Glowing(TextBlock value, double opacity = 0.55)
    {
        if (value.Parent is not null) return value;
        RollingNumber.Attach(value); // i valori grandi scorrono al nuovo numero invece di saltare
        var halo = new TextBlock { IsHitTestVisible = false, Opacity = opacity, Effect = new System.Windows.Media.Effects.BlurEffect { Radius = 14 } };
        foreach (var (target, source) in new (DependencyProperty, DependencyProperty)[]
                 {
                     (TextBlock.TextProperty, TextBlock.TextProperty), (TextBlock.ForegroundProperty, TextBlock.ForegroundProperty),
                     (TextBlock.FontSizeProperty, TextBlock.FontSizeProperty), (TextBlock.FontWeightProperty, TextBlock.FontWeightProperty),
                     (TextBlock.FontFamilyProperty, TextBlock.FontFamilyProperty), (FrameworkElement.MarginProperty, FrameworkElement.MarginProperty),
                     (FrameworkElement.HorizontalAlignmentProperty, FrameworkElement.HorizontalAlignmentProperty),
                     (UIElement.VisibilityProperty, UIElement.VisibilityProperty),
                 })
            halo.SetBinding(target, new System.Windows.Data.Binding { Source = value, Path = new PropertyPath(source) });
        var layers = new Grid();
        layers.Children.Add(halo);
        layers.Children.Add(value);
        return layers;
    }

    /// <summary>
    /// Riquadro con l'ombra, da tenere sopra una pagina. L'ombra sta su una sagoma vuota dietro al riquadro: un effetto messo
    /// sul riquadro stesso lo fa disegnare a WPF come un'immagine, e le scritte e i pulsanti dentro si sfocano. Posto, misura
    /// e visibilità passano a quello che torna: da lì in poi si mostra, si nasconde e si sposta quello, non il riquadro.
    /// </summary>
    public static Grid Shadowed(Border card, System.Windows.Media.Effects.DropShadowEffect shadow)
    {
        var shape = new Border { CornerRadius = card.CornerRadius, Effect = shadow, IsHitTestVisible = false };
        shape.SetResourceReference(Border.BackgroundProperty, "AppCardBrush");
        var layers = new Grid
        {
            Width = card.Width, Margin = card.Margin, HorizontalAlignment = card.HorizontalAlignment, VerticalAlignment = card.VerticalAlignment,
            Visibility = card.Visibility, UseLayoutRounding = true, // bordi su pixel interi
        };
        foreach (var moved in new[]
                 {
                     FrameworkElement.WidthProperty, FrameworkElement.MarginProperty, FrameworkElement.HorizontalAlignmentProperty,
                     FrameworkElement.VerticalAlignmentProperty, UIElement.VisibilityProperty,
                 })
            card.ClearValue(moved);
        layers.Children.Add(shape);
        layers.Children.Add(card);
        return layers;
    }

    /// <summary>Rende luminoso un valore già messo in un pannello (per esempio dallo XAML): lo avvolge al suo posto.</summary>
    public static void AddGlow(TextBlock value)
    {
        if (value.Parent is not Panel panel) return;
        var index = panel.Children.IndexOf(value);
        panel.Children.RemoveAt(index);
        panel.Children.Insert(index, Glowing(value));
    }

    /// <summary>
    /// Aggiunge a una scheda un motivo geometrico nell'angolo in alto a destra, dietro al contenuto.
    /// Il colore è fisso oppure quello di una misura del tema (segue palette e colori personalizzati).
    /// </summary>
    public static void Decorate(Border card, MotifKind kind, Color? color = null, Metric? metric = null)
    {
        // Stile "Costellazione" (mockup approvato): le sezioni non hanno più riquadro, quindi niente motivi geometrici
        // negli angoli; il colore della misura resta nel puntino accanto all'etichetta. Firma tenuta per chi la chiama.
        _ = (card, kind, color, metric);
    }

    // Colori degli stati: li sceglie la palette di Accessibilità (le parti già disegnate si aggiornano al prossimo avvio).
    public static Color AlertColor { get; private set; } = Color.FromRgb(0xE0, 0x3E, 0x3E);
    public static Color WarnColor { get; private set; } = Color.FromRgb(0xF5, 0x9E, 0x0B);
    public static Color GoodColor { get; private set; } = Color.FromRgb(0x10, 0xB9, 0x81);

    internal static void SetStatusColors(Color good, Color warn, Color alert) => (GoodColor, WarnColor, AlertColor) = (good, warn, alert);

    /// <summary>Selettore a segmenti con fondo "incassato".</summary>
    public static Border Inset(UIElement child)
    {
        var b = new Border { Child = child, CornerRadius = new CornerRadius(10), Padding = new Thickness(3), VerticalAlignment = VerticalAlignment.Center };
        b.SetResourceReference(Border.BackgroundProperty, "AppInsetBrush");
        return b;
    }

    /// <summary>Puntino del colore principale con un piccolo alone (si sfoca solo l'alone).</summary>
    public static FrameworkElement Beacon()
    {
        var halo = new System.Windows.Shapes.Ellipse { Width = 14, Height = 14, Opacity = 0.6, Effect = new System.Windows.Media.Effects.BlurEffect { Radius = 6 } };
        halo.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "AppAccentBrush");
        var dot = new System.Windows.Shapes.Ellipse { Width = 7, Height = 7 };
        dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "AppAccentBrush");
        var g = new Grid { Width = 14, Height = 14, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
        g.Children.Add(halo);
        g.Children.Add(dot);
        return g;
    }

    /// <summary>Riga di sotto-schede in stile "Tab" (testo con linea luminosa), su una linea sottile che sfuma ai lati.</summary>
    public static Grid TabRow(Panel tabs)
    {
        var row = new Grid();
        var line = new System.Windows.Shapes.Rectangle { Height = 1, VerticalAlignment = VerticalAlignment.Bottom };
        line.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "AppHairlineBrush");
        tabs.HorizontalAlignment = HorizontalAlignment.Left;
        row.Children.Add(line);
        row.Children.Add(tabs);
        return row;
    }

    /// <summary>Segna la riga del titolo di un riquadro: è lì che <see cref="Note"/> mette la spiegazione.</summary>
    private static readonly DependencyProperty TitleRowProperty =
        DependencyProperty.RegisterAttached("TitleRow", typeof(bool), typeof(UiParts), new PropertyMetadata(false));

    /// <summary>
    /// Spiegazione di un riquadro: compare passando sulla riga del titolo e mai sopra il contenuto, perché sopra un grafico
    /// ne coprirebbe una parte e si sovrapporrebbe ai valori sotto il puntatore. Sul titolo il puntatore diventa quello
    /// dell'aiuto, per far capire che lì c'è qualcosa da leggere. Un riquadro senza riga del titolo la mostra dappertutto.
    /// </summary>
    public static void Note(FrameworkElement card, string text)
    {
        if (TitleRow(card) is { } row) NoteOnRow(row, text);
        else card.ToolTip = text;
    }

    /// <summary>La spiegazione sulla riga del titolo: una sola per tutta la riga, col puntatore dell'aiuto sulle scritte.</summary>
    public static void NoteOnRow(Panel row, string? text)
    {
        row.ToolTip = string.IsNullOrEmpty(text) ? null : text;
        // Trasparente e non vuoto: così la riga risponde al puntatore anche negli spazi tra una scritta e l'altra.
        row.Background ??= Brushes.Transparent;
        foreach (var label in Labels(row)) label.Cursor = row.ToolTip is null ? null : Cursors.Help;
    }

    /// <summary>
    /// Il testo intero nel suggerimento, ma solo finché a schermo è tagliato con «…»: quando si legge tutto il
    /// suggerimento resta quello di chi sta sotto (per esempio la spiegazione della riga del titolo). Va richiamato
    /// quando cambia il testo o la larghezza della scritta.
    /// </summary>
    public static void TipIfTrimmed(TextBlock label)
    {
        var text = label.Text;
        if (string.IsNullOrEmpty(text) || label.ActualWidth <= 0)
        {
            label.ToolTip = null;
            return;
        }
        var whole = new FormattedText(text, System.Globalization.CultureInfo.CurrentUICulture, label.FlowDirection,
            new Typeface(label.FontFamily, label.FontStyle, label.FontWeight, label.FontStretch), label.FontSize, Brushes.Black,
            VisualTreeHelper.GetDpi(label).PixelsPerDip);
        label.ToolTip = whole.WidthIncludingTrailingWhitespace > label.ActualWidth + 0.5 ? text : null;
    }

    /// <summary>Le scritte di una riga del titolo, anche quelle dentro un pannello della riga (nome e modello, dettaglio).</summary>
    private static IEnumerable<TextBlock> Labels(Panel row)
    {
        foreach (var child in row.Children)
        {
            if (child is TextBlock label) yield return label;
            else if (child is Panel inner)
                foreach (var nested in Labels(inner)) yield return nested;
        }
    }

    private static Panel? TitleRow(DependencyObject card)
    {
        var queue = new Queue<DependencyObject>();
        queue.Enqueue(card);
        while (queue.Count > 0)
        {
            var node = queue.Dequeue();
            if (node is Panel panel && (bool)panel.GetValue(TitleRowProperty)) return panel;
            foreach (var child in LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>()) queue.Enqueue(child);
        }
        return null;
    }

    /// <summary>Il punto luminoso dei titoli, già agganciato a sinistra: per le intestazioni costruite a mano.</summary>
    public static FrameworkElement TitleDot()
    {
        var dot = Beacon();
        DockPanel.SetDock(dot, Dock.Left);
        return dot;
    }

    /// <summary>Intestazione di una scheda: titolo a sinistra, didascalia accanto, eventuale elemento a destra.</summary>
    public static DockPanel Header(string title, TextBlock? caption = null, UIElement? right = null)
    {
        var header = new HeaderRow(); // la casella «Cerca» a destra si accorcia prima che il titolo venga tagliato
        header.SetValue(TitleRowProperty, true);
        if (right is not null)
        {
            DockPanel.SetDock(right, Dock.Right);
            header.Children.Add(right);
        }
        if (title.Length > 0)
        {
            // Punto luminoso prima del titolo, come i segnali sulle scene delle Panoramiche.
            var dot = Beacon();
            DockPanel.SetDock(dot, Dock.Left);
            header.Children.Add(dot);
        }
        var t = Title(title);
        DockPanel.SetDock(t, Dock.Left);
        header.Children.Add(t);
        if (caption is not null)
        {
            caption.Margin = new Thickness(10, 0, 10, 0);
            header.Children.Add(caption);
        }
        return header;
    }

    /// <summary>Elementi uno accanto all'altro (per esempio filtri e ricerca a destra di un'intestazione), con 6 px tra l'uno e l'altro.</summary>
    public static StackPanel Inline(params FrameworkElement[] items)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        for (var i = 0; i < items.Length; i++)
        {
            if (i < items.Length - 1) items[i].Margin = new Thickness(0, 0, 6, 0);
            panel.Children.Add(items[i]);
        }
        return panel;
    }

    /// <summary>DockPanel con gli elementi "top" in alto e "fill" che riempie il resto.</summary>
    public static DockPanel Stack(UIElement fill, params UIElement[] top)
    {
        var panel = new DockPanel();
        foreach (var d in top)
        {
            DockPanel.SetDock(d, Dock.Top);
            panel.Children.Add(d);
        }
        panel.Children.Add(fill);
        return panel;
    }

    /// <summary>
    /// Barra in alto che va a capo, con un comando che resta sempre in fondo alla prima riga. Messo in coda agli altri,
    /// in una finestra stretta andava a capo da solo: sul portatile «Esporta CSV…» occupava una riga intera di
    /// Sistema › Storico. Il comando sta all'altezza del primo elemento della barra, come quando era in fila con loro.
    /// </summary>
    public static DockPanel BarWithEnd(Panel bar, FrameworkElement end)
    {
        var row = new DockPanel { Margin = bar.Margin };
        bar.Margin = new Thickness(0);
        var side = end.Margin;
        end.VerticalAlignment = VerticalAlignment.Top;
        void Level()
        {
            var first = bar.Children.OfType<FrameworkElement>().FirstOrDefault(c => c.IsVisible);
            var top = first is null ? 0 : Math.Max(0, Math.Round((first.ActualHeight - end.ActualHeight) / 2));
            if (Math.Abs(end.Margin.Top - top) > 0.5) end.Margin = new Thickness(side.Left, top, side.Right, 0);
        }
        bar.SizeChanged += (_, _) => Level();
        end.SizeChanged += (_, _) => Level();
        DockPanel.SetDock(end, Dock.Right);
        row.Children.Add(end);
        row.Children.Add(bar);
        return row;
    }

    /// <summary>
    /// Comandi che in una barra che va a capo restano sempre sulla stessa riga: «◀ periodo ▶ Oggi» andava a capo un pezzo
    /// alla volta e nelle finestre di dettaglio «Oggi» restava da solo sulla seconda riga. La distanza dal comando che
    /// precede (il margine sinistro del primo) passa al gruppo, così <see cref="FlowBar"/> la toglie a inizio riga.
    /// </summary>
    public static StackPanel Together(params FrameworkElement[] parts)
    {
        var group = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (parts.Length > 0)
        {
            var first = parts[0].Margin;
            group.Margin = new Thickness(first.Left, 0, 0, 0);
            parts[0].Margin = new Thickness(0, first.Top, first.Right, first.Bottom);
        }
        foreach (var part in parts) group.Children.Add(part);
        return group;
    }

    public static Button Button(string text, Action click, bool accent = false)
    {
        var b = new Button { Content = text, Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        if (accent) b.SetResourceReference(FrameworkElement.StyleProperty, "AccentButtonStyle");
        b.Click += (_, _) => click();
        return b;
    }

    public static T At<T>(T element, int row, int column) where T : UIElement
    {
        Grid.SetRow(element, row);
        Grid.SetColumn(element, column);
        return element;
    }

    /// <summary>Pallino colorato + testo, per le righe degli elenchi di avvisi.</summary>
    public static Border Dot(Brush brush) => new()
    {
        Width = 8, Height = 8, CornerRadius = new CornerRadius(4), Background = brush,
        VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 6, 10, 0),
    };
}

/// <summary>Il puntino luminoso dei titoli (<see cref="UiParts.Beacon"/>), da usare nello XAML.</summary>
public sealed class BeaconDot : ContentControl
{
    public BeaconDot()
    {
        Focusable = false;
        IsTabStop = false;
        VerticalAlignment = VerticalAlignment.Center;
        Content = UiParts.Beacon();
    }
}
