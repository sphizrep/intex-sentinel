using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using IntExt.Core;

namespace IntExt.App;

/// <summary>
/// Righe e colonne scelte in Modalità modifica (1.1.2) sulle pagine che non sono pagine di grafici: i riquadri della pagina
/// lasciano i loro contenitori e vanno in un <see cref="RowsPanel"/> messo dove stavano; tutto il resto della pagina
/// (intestazioni, barre degli strumenti) resta com'è. Senza righe salvate ogni riquadro torna esattamente al suo posto.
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
    /// Riquadri che entrano nelle righe: quelli della pagina mostrata adesso (non quelli di uno strumento nascosto della stessa
    /// pagina), fuori dalle pagine di grafici, compresi quelli nascosti con la ×.
    /// </summary>
    internal static List<PageRegion> RowRegions(FrameworkElement page) =>
        Regions(page).Where(r => !r.InBoard && (r.Element.IsVisible || HiddenByEditor(r.Element) &&
                                                (VisualTreeHelper.GetParent(r.Element) as UIElement)?.IsVisible == true)).ToList();

    /// <summary>Nascosto con la × (o da un layout pronto), non dalla pagina stessa (es. lo strumento non scelto di Strumenti).</summary>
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
    /// Mette i riquadri della pagina nelle righe date (o aggiorna le righe se la pagina è già a righe). False se la pagina
    /// non si presta (riquadri dentro elenchi o cornici speciali): resta com'era.
    /// </summary>
    /// <summary>Perché l'ultima pagina non è andata a righe (per il collaudo); null se è andata.</summary>
    internal static string? LastRowsFailure { get; private set; }

    internal static bool ShowRows(FrameworkElement page, IReadOnlyList<PageRegion> regions, List<LayoutRow> rows, IReadOnlyDictionary<string, int>? spans)
    {
        LastRowsFailure = null;
        if (Hosts.TryGetValue(page, out var existing))
        {
            existing.Panel.SetRows(rows, spans);
            return true;
        }
        if (regions.Count < 2) { LastRowsFailure = $"{regions.Count} riquadri"; return false; }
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

        // Rami rimasti senza niente da mostrare (solo divisori o pannelli vuoti) si chiudono; i divisori del contenitore pure.
        foreach (var b in branches.Where(b => b.Parent == container && IsEmpty(b)))
            HideElement(host, b);
        foreach (var splitter in container.Children.OfType<GridSplitter>().ToList()) HideElement(host, splitter);
        var left = branches.Where(b => b.Parent == container && b.Visibility != Visibility.Collapsed).ToList();

        var panel = host.Panel;
        switch (container)
        {
            case Grid grid:
            {
                // Il pannello prende le righe della griglia occupate dai rami, a tutta larghezza; lì non deve restare altro.
                var top = branches.Min(Grid.GetRow);
                var bottom = branches.Max(b => Grid.GetRow(b) + Grid.GetRowSpan(b));
                var crowded = grid.Children.OfType<UIElement>().Any(c => c.Visibility != Visibility.Collapsed && c is not GridSplitter &&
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
                var last = dock.Children.Count > 0 ? dock.Children[^1] as FrameworkElement : null;
                if (dock.LastChildFill && last is not null && branches.Contains(last))
                    dock.Children.Add(panel); // prende il posto di chi riempiva
                else
                {
                    DockPanel.SetDock(panel, Dock.Top);
                    dock.Children.Insert(Math.Max(0, dock.Children.IndexOf(branches[0])), panel);
                }
                break;
            }
            default:
                container.Children.Insert(Math.Max(0, container.Children.IndexOf(branches[0])), panel);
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

    /// <summary>True se dentro non resta niente da vedere (solo divisori, pannelli vuoti o cose già nascoste).</summary>
    private static bool IsEmpty(UIElement e) => e switch
    {
        { Visibility: Visibility.Collapsed } => true,
        GridSplitter => true,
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

    /// <summary>Chiave stabile di un riquadro: la prima trovata resta sua anche quando le righe lo spostano.</summary>
    private static string StableKey(FrameworkElement element, string computed)
    {
        if (RegionKeys.TryGetValue(element, out var key)) return key;
        RegionKeys.Add(element, computed);
        return computed;
    }
}
