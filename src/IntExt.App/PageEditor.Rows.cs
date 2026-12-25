using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using IntExt.Core;

namespace IntExt.App;

/// <summary>
/// Righe e colonne scelte in «Personalizza» sulle pagine che non sono pagine di grafici: i riquadri della pagina lasciano i
/// loro contenitori e vanno in un <see cref="RowsPanel"/> messo dove stavano; tutto il resto della pagina (intestazioni,
/// barre degli strumenti) resta com'è. Senza righe salvate ogni riquadro sta esattamente al suo posto.
/// </summary>
public static partial class PageEditor
{
    private sealed class MovedCard
    {
        public required FrameworkElement Element;
        public required Panel Parent;
        public int Index, Row, Column, RowSpan, ColumnSpan;
        public Dock Dock;
        public Thickness Margin;
        public HorizontalAlignment HAlign;
        public VerticalAlignment VAlign;
    }

    private sealed class RowsHost
    {
        public required RowsPanel Panel;
        public required Panel Container;
        public readonly List<MovedCard> Moved = new();
        public readonly List<(UIElement Element, Visibility Before)> Hidden = new();
        public readonly List<(RowDefinition Row, GridLength Height, double MinHeight, double MaxHeight)> Rows = new();
    }

    private static readonly ConditionalWeakTable<FrameworkElement, RowsHost> Hosts = new();
    private static readonly ConditionalWeakTable<FrameworkElement, string> RegionKeys = new();

    /// <summary>Pannello delle righe della pagina, se la pagina è disposta a righe adesso.</summary>
    internal static RowsPanel? RowsOf(FrameworkElement page) => Hosts.TryGetValue(page, out var host) ? host.Panel : null;

    /// <summary>
    /// Riquadri che entrano nelle righe: quelli della pagina mostrata adesso, fuori dalle pagine di grafici, compresi quelli
    /// nascosti con la ×. Non quelli che la pagina stessa tiene nascosti adesso: un altro strumento della stessa pagina, o
    /// la tabella che si dà il cambio con quella mostrata (i due elenchi di Dispositivi). Quando la pagina li mostra la
    /// disposizione si applica di nuovo (<see cref="ViewChanged"/>) e sono loro a entrare nelle righe, con quelle scelte per loro.
    /// </summary>
    internal static List<PageRegion> RowRegions(FrameworkElement page) =>
        Regions(page).Where(r => !r.InBoard && (r.Element.IsVisible || HiddenByEditor(r.Element) &&
                                                (VisualTreeHelper.GetParent(r.Element) as UIElement)?.IsVisible == true)).ToList();

    /// <summary>Riquadri (chiavi di <see cref="RowRegions"/>) a cui è stata applicata l'ultima disposizione di una pagina senza grafici.</summary>
    private static readonly ConditionalWeakTable<FrameworkElement, HashSet<string>> AppliedTo = new();

    /// <summary>
    /// True se i riquadri a schermo non sono più quelli a cui è stata applicata l'ultima disposizione: la pagina ha cambiato
    /// vista da sola (Traceroute al posto di Ping, l'altro elenco di Dispositivi, i risultati di una ricerca arrivati
    /// adesso). La disposizione vale per i riquadri che si vedono, quindi va applicata di nuovo.
    /// </summary>
    internal static bool ViewChanged(FrameworkElement page) =>
        AppliedTo.TryGetValue(page, out var applied) && !applied.SetEquals(RowRegions(page).Select(r => r.Key));

    /// <summary>Smette di seguire i cambi di vista della pagina, finché una disposizione non le viene applicata di nuovo.</summary>
    internal static void Forget(FrameworkElement page) => AppliedTo.Remove(page);

    /// <summary>Nascosto con la ×, non dalla pagina stessa (es. lo strumento non scelto di Strumenti).</summary>
    private static bool HiddenByEditor(FrameworkElement e) =>
        e.Visibility == Visibility.Collapsed && Originals.TryGetValue(e, out var o) && o.VisibilityBeforeHide is not null;

    /// <summary>Righe ricavate da dove stanno oggi i riquadri visibili; quelli nascosti vanno in fondo, uno per riga.</summary>
    internal static List<LayoutRow> DeriveRows(FrameworkElement page, IReadOnlyList<PageRegion> regions)
    {
        var bounds = new List<(string, double, double, double, double)>();
        foreach (var r in regions.Where(r => r.Element.IsVisible && r.Element.ActualWidth > 0))
        {
            try
            {
                var p = r.Element.TransformToAncestor(page).Transform(new Point());
                bounds.Add((r.Key, p.X, p.Y, r.Element.ActualWidth, r.Element.ActualHeight));
            }
            catch (InvalidOperationException) { } // non è (più) dentro la pagina
        }
        return RowLayout.Normalize(RowLayout.FromBounds(bounds), regions.Select(r => r.Key).ToList());
    }

    /// <summary>
    /// Altezze scelte fino alla 1.2.8 su una pagina senza righe (trascinando il bordo basso di un riquadro): la pagina passa
    /// alle righe in cui i riquadri stanno adesso, e ogni riga prende l'altezza più grande scelta per i suoi riquadri.
    /// Si fa una volta sola, alla prima apertura della pagina, perché solo a pagina aperta si sa chi sta accanto a chi.
    /// </summary>
    /// <returns>True se la disposizione è cambiata e va salvata.</returns>
    internal static bool AdoptLegacyHeights(FrameworkElement page, PageEdit edit)
    {
        if (edit.LegacyHeights is not { } heights) return false;
        edit.LegacyHeights = null;
        if (heights.Count == 0 || edit.Rows is { Count: > 0 } || Regions(page).Any(r => r.InBoard)) return true;
        HideRows(page);
        page.UpdateLayout();
        var regions = RowRegions(page);
        if (regions.Count == 0) return true;
        var rows = DeriveRows(page, regions);
        foreach (var row in rows)
            if (row.Cards.Where(heights.ContainsKey).Select(k => heights[k]).Where(h => double.IsFinite(h) && h > 0).DefaultIfEmpty(0).Max() is > 0 and var chosen)
                row.Height = Math.Round(Math.Max(RowsPanel.MinFixedRow, chosen));
        if (rows.All(r => r.Height is null)) return true; // le altezze erano di riquadri che la pagina non ha più
        edit.Rows = rows;
        edit.Spans = new Dictionary<string, int>();
        return true;
    }

    /// <summary>Perché l'ultima pagina non è andata a righe (per il collaudo); null se è andata.</summary>
    internal static string? LastRowsFailure { get; private set; }

    /// <summary>
    /// Mette i riquadri della pagina nelle righe date (o aggiorna le righe se la pagina è già a righe). False se la pagina
    /// non si presta (riquadri dentro elenchi o cornici speciali): resta com'era.
    /// </summary>
    internal static bool ShowRows(FrameworkElement page, IReadOnlyList<PageRegion> regions, List<LayoutRow> rows, IReadOnlyDictionary<string, int>? spans)
    {
        LastRowsFailure = null;
        if (Hosts.TryGetValue(page, out var existing))
        {
            existing.Panel.SetRows(rows, spans);
            return true;
        }
        if (regions.Count == 0) { LastRowsFailure = "nessun riquadro"; return false; }
        var host = Build(regions);
        if (host is null) return false;
        Hosts.Add(page, host);
        host.Panel.SetRows(rows, spans);
        return true;
    }

    /// <summary>Rimette ogni riquadro dove stava prima delle righe e toglie il pannello.</summary>
    internal static void HideRows(FrameworkElement page)
    {
        if (!Hosts.TryGetValue(page, out var host)) return;
        Hosts.Remove(page);
        TearDown(host);
    }

    private static RowsHost? Build(IReadOnlyList<PageRegion> regions)
    {
        // Antenato comune più vicino: lì andrà il pannello. Fra un riquadro e lui ci possono essere solo pannelli.
        var chains = new List<List<FrameworkElement>>();
        foreach (var r in regions)
        {
            var chain = new List<FrameworkElement>();
            for (var e = r.Element.Parent as FrameworkElement; e is not null; e = e.Parent as FrameworkElement) chain.Add(e);
            chains.Add(chain);
        }
        var container = chains[0].FirstOrDefault(c => chains.All(ch => ch.Contains(c))) as Panel;
        if (container is null || !Supported(container))
        {
            LastRowsFailure = "contenitore " + (chains[0].FirstOrDefault(c => chains.All(ch => ch.Contains(c)))?.GetType().Name ?? "nessuno");
            return null;
        }
        for (var i = 0; i < chains.Count; i++)
        {
            var chain = chains[i];
            var upTo = chain.IndexOf(container);
            if (upTo < 0 || chain.Take(upTo).Any(e => e is not Panel || e is RowsPanel))
            {
                LastRowsFailure = $"{regions[i].Key} sta dentro " + string.Join(" > ", chain.Take(Math.Max(0, upTo)).Select(e => e.GetType().Name));
                return null;
            }
        }

        // Rami del contenitore che portano a un riquadro, in ordine.
        var branches = regions.Select((r, i) => chains[i].IndexOf(container) is var at && at > 0 ? chains[i][at - 1] : r.Element)
            .Distinct().OrderBy(b => container.Children.IndexOf(b)).ToList();

        // Dove andrà il pannello: si guarda adesso, perché i riquadri figli diretti del contenitore tra poco non ci sono più.
        // Prima del primo ramo non si toglie niente, quindi il suo posto resta giusto anche dopo.
        var first = Math.Max(0, container.Children.IndexOf(branches[0]));
        var fills = container is DockPanel { LastChildFill: true, Children.Count: > 0 } filled &&
                    filled.Children[^1] is FrameworkElement last && branches.Contains(last);

        var host = new RowsHost { Panel = new RowsPanel(), Container = container };
        foreach (var r in regions)
        {
            var e = r.Element;
            var parent = (Panel)e.Parent;
            host.Moved.Add(new MovedCard
            {
                Element = e, Parent = parent, Index = parent.Children.IndexOf(e),
                Row = Grid.GetRow(e), Column = Grid.GetColumn(e), RowSpan = Grid.GetRowSpan(e), ColumnSpan = Grid.GetColumnSpan(e),
                Dock = DockPanel.GetDock(e), Margin = e.Margin, HAlign = e.HorizontalAlignment, VAlign = e.VerticalAlignment,
            });
        }
        foreach (var m in host.Moved) m.Parent.Children.Remove(m.Element);

        // Rami rimasti senza niente da mostrare (pannelli vuoti) si chiudono.
        foreach (var b in branches.Where(b => b.Parent == container && IsEmpty(b)))
            HideElement(host, b);
        var left = branches.Where(b => b.Parent == container && b.Visibility != Visibility.Collapsed).ToList();

        var panel = host.Panel;
        switch (container)
        {
            case Grid grid:
            {
                // Il pannello prende le righe della griglia occupate dai rami, a tutta larghezza; lì non deve restare altro.
                var top = branches.Min(Grid.GetRow);
                var bottom = branches.Max(b => Grid.GetRow(b) + Grid.GetRowSpan(b));
                var crowded = grid.Children.OfType<UIElement>().Any(c => c.Visibility != Visibility.Collapsed &&
                                                                         Grid.GetRow(c) < bottom && Grid.GetRow(c) + Grid.GetRowSpan(c) > top);
                if (crowded || left.Count > 0)
                {
                    LastRowsFailure = crowded ? "griglia con altro contenuto nelle stesse righe" : $"{left.Count} rami con altro contenuto";
                    TearDown(host);
                    return null;
                }
                for (var i = top; i < bottom && i < grid.RowDefinitions.Count; i++)
                {
                    var def = grid.RowDefinitions[i];
                    host.Rows.Add((def, def.Height, def.MinHeight, def.MaxHeight));
                    def.Height = i == top ? new GridLength(1, GridUnitType.Star) : GridLength.Auto;
                    def.MinHeight = 0;
                    def.MaxHeight = double.PositiveInfinity;
                }
                Grid.SetRow(panel, top);
                Grid.SetRowSpan(panel, Math.Max(1, bottom - top));
                Grid.SetColumn(panel, 0);
                Grid.SetColumnSpan(panel, Math.Max(1, grid.ColumnDefinitions.Count));
                grid.Children.Add(panel);
                break;
            }
            case DockPanel dock:
            {
                if (fills)
                    dock.Children.Add(panel); // prende il posto di chi riempiva
                else
                {
                    DockPanel.SetDock(panel, Dock.Top);
                    dock.Children.Insert(Math.Min(first, dock.Children.Count), panel);
                }
                break;
            }
            default:
                container.Children.Insert(Math.Min(first, container.Children.Count), panel);
                break;
        }

        foreach (var m in host.Moved)
        {
            m.Element.Margin = new Thickness(0);
            m.Element.HorizontalAlignment = HorizontalAlignment.Stretch;
            m.Element.VerticalAlignment = VerticalAlignment.Stretch;
        }
        panel.SetItems(host.Moved.Select(m => (KeyOfElement(m.Element, regions), (UIElement)m.Element)));
        return host;
    }

    private static string KeyOfElement(FrameworkElement e, IReadOnlyList<PageRegion> regions) =>
        regions.First(r => ReferenceEquals(r.Element, e)).Key;

    private static bool Supported(Panel container) => container switch
    {
        RowsPanel => false,
        Grid or DockPanel or FloorStack => true,
        StackPanel s => s.Orientation == Orientation.Vertical,
        _ => false,
    };

    /// <summary>True se dentro non resta niente da vedere (pannelli vuoti o cose già nascoste).</summary>
    private static bool IsEmpty(UIElement e) => e switch
    {
        { Visibility: Visibility.Collapsed } => true,
        Panel p => p.Children.OfType<UIElement>().All(IsEmpty),
        _ => false,
    };

    private static void HideElement(RowsHost host, UIElement e)
    {
        if (e.Visibility == Visibility.Collapsed) return;
        host.Hidden.Add((e, e.Visibility));
        e.Visibility = Visibility.Collapsed;
    }

    private static void TearDown(RowsHost host)
    {
        host.Panel.Clear();
        (host.Panel.Parent as Panel)?.Children.Remove(host.Panel);
        foreach (var group in host.Moved.GroupBy(m => m.Parent))
            foreach (var m in group.OrderBy(m => m.Index))
            {
                (m.Element.Parent as Panel)?.Children.Remove(m.Element);
                m.Parent.Children.Insert(Math.Clamp(m.Index, 0, m.Parent.Children.Count), m.Element);
                Grid.SetRow(m.Element, m.Row);
                Grid.SetColumn(m.Element, m.Column);
                Grid.SetRowSpan(m.Element, m.RowSpan);
                Grid.SetColumnSpan(m.Element, m.ColumnSpan);
                DockPanel.SetDock(m.Element, m.Dock);
                m.Element.Margin = m.Margin;
                m.Element.HorizontalAlignment = m.HAlign;
                m.Element.VerticalAlignment = m.VAlign;
            }
        foreach (var (e, before) in host.Hidden) e.Visibility = before;
        foreach (var (row, height, min, max) in host.Rows)
        {
            row.Height = height;
            row.MinHeight = min;
            row.MaxHeight = max;
        }
    }

    /// <summary>Chiave di un riquadro senza nome fisso: la prima trovata resta sua anche se il titolo cambia mentre l'app è aperta.</summary>
    private static string StableKey(FrameworkElement element, string computed)
    {
        if (RegionKeys.TryGetValue(element, out var key)) return key;
        RegionKeys.Add(element, computed);
        return computed;
    }
}
