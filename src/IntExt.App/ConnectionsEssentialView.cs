using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using IntExt.Core;
using IntExt.Core.Connections;
using IntExt.Core.Ipc;

namespace IntExt.App;

/// <summary>
/// Livello essenziale di Rete › Connessioni › Tabella (1.2.5, «Mostra tutto»): «Chi sta usando Internet adesso», una riga per
/// programma con i siti in parole, il traffico e la Sicurezza; un programma collegato a un indirizzo segnalato sta in cima in un
/// riquadro giallo con Blocca / Consenti / Dettagli. Un clic su una riga mostra dove si collega quel programma.
/// I dati arrivano a ogni aggiornamento del servizio (<see cref="Update"/>); l'ordine resta fermo finché il mouse è sopra l'elenco.
/// </summary>
public sealed class ConnectionsEssentialView : Border
{
    /// <summary>Destinazioni mostrate aprendo una riga; le altre con «Vedi tutte le N connessioni».</summary>
    private const int ShownDestinations = 6;

    private static readonly GridLength[] Columns =
        [new(1.1, GridUnitType.Star), new(2, GridUnitType.Star), new(180), new(210), new(28)];

    private readonly Action<EssentialProgram> _showAll;
    private readonly Action<EssentialProgram> _block;
    private readonly Action<EssentialProgram> _allow;
    private readonly Action<EssentialProgram> _details;
    private readonly TextBlock _count = UiParts.Caption("");
    private readonly SearchField _search = new() { MaxWidth = 220 };
    private readonly StackPanel _flagged = new();
    private readonly StackPanel _rows = new();
    private readonly TextBlock _empty;
    private readonly Dictionary<string, ProgramLine> _lines = new(StringComparer.CurrentCultureIgnoreCase);
    private readonly Dictionary<string, FlagBox> _boxes = new(StringComparer.CurrentCultureIgnoreCase);
    private readonly HashSet<string> _open = new(StringComparer.CurrentCultureIgnoreCase);
    private IReadOnlyList<EssentialProgram> _last = [];

    public ConnectionsEssentialView(Action<EssentialProgram> showAll, Action<EssentialProgram> block, Action<EssentialProgram> allow,
        Action<EssentialProgram> details)
    {
        _showAll = showAll;
        _block = block;
        _allow = allow;
        _details = details;
        SetResourceReference(StyleProperty, "Card");
        this.CardId("essential");

        _empty = UiParts.Caption(L.T("connections-essential.no-program-is-using-internet-at"), wrap: true);
        _empty.Margin = new Thickness(0, 14, 0, 0);
        _search.Box.TextChanged += (_, _) => Render(force: true);

        var header = UiParts.Header(L.T("connections-essential.whos-using-internet-now"), _count, _search);
        header.Margin = new Thickness(0, 0, 0, 10);
        _flagged.Margin = new Thickness(0, 0, 0, 4);

        var titles = Line(Head(L.T("connections-essential.program")), Head(L.T("connections-essential.where-it-connects")), Head(L.T("connections-essential.traffic")), Head(L.T("connections-essential.safety")), new TextBlock());
        titles.Margin = new Thickness(0, 4, 0, 0);
        var rule = new Border { Height = 1, Margin = new Thickness(0, 6, 0, 0) };
        rule.SetResourceReference(Border.BackgroundProperty, "AppRowLineBrush");

        var list = new StackPanel();
        list.Children.Add(_rows);
        list.Children.Add(_empty);
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = list, Focusable = false };
        Child = UiParts.Stack(scroll, header, _flagged, titles, rule);
    }

    /// <summary>Elenco aggiornato dal servizio.</summary>
    public void Update(IReadOnlyList<EssentialProgram> programs)
    {
        _last = programs;
        Render(force: false);
    }

    private void Render(bool force)
    {
        var query = _search.Box.Text.Trim();
        bool Match(EssentialProgram p) => query.Length == 0
            || p.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase)
            || p.ProcessName.Contains(query, StringComparison.CurrentCultureIgnoreCase)
            || p.Where.Contains(query, StringComparison.CurrentCultureIgnoreCase)
            || p.Destinations.Any(d => d.Shown.Contains(query, StringComparison.OrdinalIgnoreCase) || d.Address.Contains(query, StringComparison.OrdinalIgnoreCase));

        var shown = _last.Where(Match).ToList();
        var flagged = shown.Where(p => p.IsFlagged).ToList();
        var normal = shown.Where(p => !p.IsFlagged).ToList();
        _count.Text = _last.Count == 1 ? L.T("connections-essential.1-program") : L.T("connections-essential.programs", _last.Count);
        if (shown.Count != _last.Count) _count.Text += L.T("connections-essential.shown", shown.Count);
        var max = Math.Max(1, shown.Select(p => p.BytesTotal).DefaultIfEmpty(1).Max());

        // Riquadri gialli: uno per programma segnalato, sempre in cima.
        Sync(_boxes, _flagged, flagged, p => new FlagBox(this, p), (box, p) => box.Set(p, max), reorder: true);

        // Righe: ordine fermo mentre il mouse è sopra l'elenco (si leggono e si aprono senza che scappino).
        var frozen = !force && _rows.IsMouseOver;
        Sync(_lines, _rows, normal, p => new ProgramLine(this, p), (line, p) => line.Set(p, max, _open.Contains(p.Key)), reorder: !frozen);
        _empty.Text = _last.Count == 0
            ? L.T("connections-essential.no-program-is-using-internet-at")
            : L.T("connections-essential.no-programs-match-your-search");
        _empty.Visibility = normal.Count == 0 && flagged.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private static void Sync<T>(Dictionary<string, T> map, Panel panel, List<EssentialProgram> items, Func<EssentialProgram, T> create,
        Action<T, EssentialProgram> update, bool reorder) where T : UIElement
    {
        var keys = items.Select(p => p.Key).ToHashSet(StringComparer.CurrentCultureIgnoreCase);
        foreach (var gone in map.Keys.Where(k => !keys.Contains(k)).ToList())
        {
            panel.Children.Remove(map[gone]);
            map.Remove(gone);
        }
        foreach (var p in items)
        {
            if (!map.TryGetValue(p.Key, out var element))
            {
                element = create(p);
                map[p.Key] = element;
                panel.Children.Add(element);
            }
            update(element, p);
        }
        if (!reorder) return;
        for (var i = 0; i < items.Count; i++)
        {
            var element = map[items[i].Key];
            if (panel.Children.IndexOf(element) == i) continue;
            panel.Children.Remove(element);
            panel.Children.Insert(i, element);
        }
    }

    private void Toggle(string key)
    {
        if (!_open.Remove(key)) _open.Add(key);
        Render(force: true);
    }

    // ---------------- Parti ----------------

    private static Grid Line(params FrameworkElement[] cells)
    {
        var grid = new Grid();
        foreach (var w in Columns) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
        for (var i = 0; i < cells.Length; i++)
        {
            Grid.SetColumn(cells[i], i);
            if (i < cells.Length - 1) cells[i].Margin = new Thickness(0, 0, 12, 0);
            cells[i].VerticalAlignment = VerticalAlignment.Center;
            grid.Children.Add(cells[i]);
        }
        return grid;
    }

    private static TextBlock Head(string text)
    {
        var t = UiParts.Caption(text);
        t.FontWeight = FontWeights.SemiBold;
        return t;
    }

    private static TextBlock Text(bool strong = false, bool soft = false)
    {
        var t = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 14 };
        if (strong) t.FontWeight = FontWeights.SemiBold;
        if (soft) t.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        return t;
    }

    private static Color SafetyColor(SafetyLevel level) => level switch
    {
        SafetyLevel.Flagged => UiParts.WarnColor,
        SafetyLevel.Decided => Color.FromRgb(0x8B, 0x97, 0xAB),
        _ => UiParts.GoodColor,
    };

    private static void SetTraffic(TrafficCell cell, EssentialProgram p, long max)
    {
        cell.Maximum = max;
        cell.Sent = Math.Max(0, p.BytesSent);
        cell.Received = Math.Max(0, p.BytesReceived);
        cell.SentText = ByteFormat.Format(p.BytesSent);
        cell.ReceivedText = ByteFormat.Format(p.BytesReceived);
    }

    /// <summary>Una riga dell'elenco: clic per aprire o chiudere le destinazioni del programma.</summary>
    private sealed class ProgramLine : StackPanel
    {
        private readonly ConnectionsEssentialView _owner;
        private readonly TextBlock _name = Text(strong: true);
        private readonly TextBlock _where = Text(soft: true);
        private readonly TrafficCell _traffic = new();
        private readonly StateDot _safety = new();
        private readonly TextBlock _arrow = Text(soft: true);
        private readonly Border _row;
        private readonly StackPanel _detail = new() { Margin = new Thickness(18, 0, 0, 6) };
        private EssentialProgram _program;

        public ProgramLine(ConnectionsEssentialView owner, EssentialProgram program)
        {
            _owner = owner;
            _program = program;
            _arrow.TextAlignment = TextAlignment.Right;
            _row = new Border
            {
                Child = Line(_name, _where, _traffic, _safety, _arrow),
                Padding = new Thickness(4, 10, 4, 10),
                BorderThickness = new Thickness(0, 0, 0, 1),
                Background = Brushes.Transparent,
                Cursor = Cursors.Hand,
                Focusable = true,
            };
            _row.SetResourceReference(Border.BorderBrushProperty, "AppRowLineBrush");
            _row.MouseLeftButtonUp += (_, _) => owner.Toggle(_program.Key);
            _row.KeyDown += (_, e) =>
            {
                if (e.Key is not (Key.Enter or Key.Space)) return;
                owner.Toggle(_program.Key);
                e.Handled = true;
            };
            _row.MouseEnter += (_, _) => _row.SetResourceReference(Border.BackgroundProperty, "AppRowHoverBrush");
            _row.MouseLeave += (_, _) => _row.Background = Brushes.Transparent;
            Children.Add(_row);
            Children.Add(_detail);
        }

        public void Set(EssentialProgram p, long max, bool open)
        {
            _program = p;
            _name.Text = p.Name;
            _name.ToolTip = p.Name == p.ProcessName ? null : p.ProcessName;
            _where.Text = p.Where;
            _where.ToolTip = p.Where;
            SetTraffic(_traffic, p, max);
            _safety.Text = p.Safety;
            _safety.Tone = SafetyColor(p.Level);
            _arrow.Text = open ? "⌄" : "›";
            AutomationName(_row, L.T("connections-essential.press-enter-to-see-where-it", p.Name, p.Where, p.Safety));
            _detail.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            if (open) Destinations(_detail, p, _owner._showAll);
        }
    }

    /// <summary>Riquadro giallo per un programma collegato a un indirizzo segnalato e non ancora deciso.</summary>
    private sealed class FlagBox : Border
    {
        private readonly TextBlock _name = Text(strong: true);
        private readonly TextBlock _where = Text();
        private readonly TrafficCell _traffic = new();
        private readonly StateDot _safety = new();
        private readonly TextBlock _explain = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        private EssentialProgram _program;

        public FlagBox(ConnectionsEssentialView owner, EssentialProgram program)
        {
            _program = program;
            var warn = UiParts.WarnColor;
            Background = new SolidColorBrush(Color.FromArgb(0x24, warn.R, warn.G, warn.B));
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x90, warn.R, warn.G, warn.B));
            BorderThickness = new Thickness(1);
            CornerRadius = new CornerRadius(10);
            Padding = new Thickness(14, 10, 14, 12);
            Margin = new Thickness(0, 0, 0, 6);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var block = UiParts.Button(L.T("connections-essential.block"), () => owner._block(_program), accent: true);
            block.ToolTip = L.T("connections-essential.blocks-address-for-whole-pc-after");
            var allow = UiParts.Button(L.T("connections-essential.allow"), () => owner._allow(_program));
            allow.ToolTip = L.T("connections-essential.address-becomes-allowed-and-raises-no");
            var details = UiParts.Button(L.T("connections-essential.details"), () => owner._details(_program));
            details.ToolTip = L.T("connections-essential.connection-details");
            foreach (var b in new[] { block, allow, details }) { b.MinHeight = 34; buttons.Children.Add(b); }

            var bottom = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
            DockPanel.SetDock(buttons, Dock.Right);
            bottom.Children.Add(buttons);
            bottom.Children.Add(_explain);

            var panel = new StackPanel();
            panel.Children.Add(Line(_name, _where, _traffic, _safety, new TextBlock()));
            panel.Children.Add(bottom);
            Child = panel;
        }

        public void Set(EssentialProgram p, long max)
        {
            _program = p;
            _name.Text = p.Name;
            _name.ToolTip = p.ProcessName;
            _where.Text = p.Where;
            _where.ToolTip = p.Where;
            SetTraffic(_traffic, p, max);
            _safety.Text = p.Safety;
            _safety.Tone = SafetyColor(p.Level);
            _explain.Text = EssentialConnections.FlagExplanation(p);
            AutomationName(this, L.T("connections-essential.caution", p.Name, _explain.Text));
        }
    }

    /// <summary>Le destinazioni di un programma aperto: host, chi c'è dietro, Paese, traffico; poi il collegamento a tutte le connessioni.</summary>
    private static void Destinations(StackPanel panel, EssentialProgram p, Action<EssentialProgram> showAll)
    {
        panel.Children.Clear();
        var box = new StackPanel();
        foreach (var d in p.Destinations.Take(ShownDestinations))
        {
            var grid = new Grid { Margin = new Thickness(0, 3, 0, 3) };
            foreach (var w in new[] { new GridLength(1.4, GridUnitType.Star), new GridLength(150), new GridLength(130), new GridLength(180) })
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
            var host = UiParts.Caption(d.Shown);
            host.ToolTip = d.Host is null ? d.Address : $"{d.Host} ({d.Address})";
            var owner = UiParts.Caption(d.Owner);
            var country = UiParts.Caption(d.Country.Length > 0 ? d.Country : "—");
            var traffic = UiParts.Caption($"↓ {ByteFormat.Format(d.BytesReceived)}  ↑ {ByteFormat.Format(d.BytesSent)}");
            if (d.IsFlagged)
            {
                host.Foreground = new SolidColorBrush(UiParts.WarnColor);
                host.FontWeight = FontWeights.SemiBold;
            }
            FrameworkElement[] cells = [host, owner, country, traffic];
            for (var i = 0; i < cells.Length; i++)
            {
                Grid.SetColumn(cells[i], i);
                cells[i].Margin = new Thickness(0, 0, 12, 0);
                grid.Children.Add(cells[i]);
            }
            box.Children.Add(grid);
        }
        var more = p.Destinations.Count > ShownDestinations ? L.T("connections-essential.with-most-traffic-are-shown-here", ShownDestinations) : "";
        var link = new Hyperlink(new Run(p.Connections == 1 ? L.T("connections-essential.see-s-connection-in-detail", p.Name) : L.T("connections-essential.see-all-connections-from", p.Connections, p.Name)));
        link.Click += (_, _) => showAll(p);
        var linkLine = new TextBlock { Margin = new Thickness(0, 6, 0, 2), FontSize = 12.5 };
        linkLine.Inlines.Add(link);
        if (more.Length > 0)
        {
            var note = new Run(more);
            note.SetResourceReference(TextElement.ForegroundProperty, "TextFillColorSecondaryBrush");
            linkLine.Inlines.Add(note);
        }
        box.Children.Add(linkLine);

        var frame = new Border { Child = box, CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 8, 14, 8), BorderThickness = new Thickness(1) };
        frame.SetResourceReference(Border.BackgroundProperty, "AppInsetBrush");
        frame.SetResourceReference(Border.BorderBrushProperty, "AppRowLineBrush");
        panel.Children.Add(frame);
    }

    private static void AutomationName(UIElement element, string name) =>
        System.Windows.Automation.AutomationProperties.SetName(element, name);

    // ---------------- Dati sul PC ----------------

    private static readonly Dictionary<string, string?> Descriptions = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Descrizione del file del programma (es. "Google Chrome"), letta una volta per percorso; null se non leggibile.</summary>
    public static string? DescriptionOf(ConnectionDto c)
    {
        if (string.IsNullOrEmpty(c.ProcessPath)) return null;
        if (Descriptions.TryGetValue(c.ProcessPath, out var known)) return known;
        string? text = null;
        try
        {
            text = FileVersionInfo.GetVersionInfo(c.ProcessPath).FileDescription;
        }
        catch (Exception)
        {
            // File non leggibile o sparito: resta il nome del programma.
        }
        if (Descriptions.Count > 2000) Descriptions.Clear();
        Descriptions[c.ProcessPath] = string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        return Descriptions[c.ProcessPath];
    }

    /// <summary>Rete (database ASN) e Paese (database geografico, se no quello della rete) di un indirizzo, solo da dati sul PC.</summary>
    public static DestinationFacts? FactsOf(string address)
    {
        var hit = AsnStore.IfLoaded is { } asn && System.Net.IPAddress.TryParse(address, out var ip) ? asn.Lookup(ip) : null;
        var code = GeoStore.CountryOf(address) ?? hit?.Country;
        var country = code is null ? "" : IntExt.Core.Geo.GeoCountries.Name(code);
        return hit is null && country.Length == 0 ? null : new DestinationFacts(hit?.Asn ?? 0, hit?.Name, country);
    }
}
