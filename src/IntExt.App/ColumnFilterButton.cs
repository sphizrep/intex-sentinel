using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using IntExt.Core.Tables;

namespace IntExt.App;

/// <summary>
/// Pulsante "Filtri colonne" per una tabella collegata con <see cref="TableSetup"/>: apre un riquadro con una riga
/// per ogni colonna e tre caselle, Mostra solo / Escludi / Evidenzia, in cui scrivere uno o più valori separati
/// da virgola. I filtri valgono subito, si sommano alla ricerca e restano finché non li si toglie
/// (UiSettings.ColumnFilters): per questo, con un filtro attivo, il pulsante si colora e ne dice il numero.
/// </summary>
/// <remarks>
/// Riusabile su qualsiasi tabella: <c>new ColumnFilterButton(table, "nome-tabella")</c> e metterlo nell'intestazione.
/// Le colonne sono quelle della griglia che hanno un'intestazione di testo.
/// </remarks>
public sealed class ColumnFilterButton : Button
{
    private readonly TableSetup _table;
    private readonly UiSettings? _settings;
    private readonly string _key;
    private readonly List<ColumnRule> _rules;
    private readonly bool _compact;
    private Popup? _popup;
    private DateTime _closedAt;

    private static readonly Dictionary<string, string> Renamed = new()
    {
        ["RemoteAddress"] = "Destination", ["Sent"] = "Traffic", ["Received"] = "Traffic",
    };

    /// <param name="compact">Solo l'icona (con il numero di filtri attivi): per le intestazioni strette.</param>
    public ColumnFilterButton(TableSetup table, string key, UiSettings? settings = null, bool compact = false)
    {
        _table = table;
        _key = key;
        _compact = compact;
        _settings = settings ?? UiSettings.Current;
        _rules = _settings is not null && _settings.ColumnFilters.TryGetValue(key, out var saved)
            ? saved.Select(r => new ColumnRule { Column = r.Column, Include = r.Include, Exclude = r.Exclude, Highlight = r.Highlight }).ToList()
            : new List<ColumnRule>();
        // Colonne unite nello stile del mockup (0.17.11): i filtri scritti sulle vecchie colonne passano a quelle nuove.
        var headers = table.FilterableColumns.Select(c => c.Path).ToHashSet();
        foreach (var rule in _rules)
            if (Renamed.TryGetValue(rule.Column, out var now) && !headers.Contains(rule.Column) && headers.Contains(now)
                && _rules.All(r => r.Column != now))
                rule.Column = now;

        // Una classe derivata non riceve da sola lo stile implicito dei Button (quello Fluent con i colori dell'app):
        // senza questa riga si vedeva il pulsante classico di Windows, bianco.
        SetResourceReference(StyleProperty, typeof(Button));
        Padding = new Thickness(10, 4, 10, 4);
        VerticalAlignment = VerticalAlignment.Center;
        ToolTip = "Filtri per singola colonna: mostra solo, escludi o evidenzia le righe con certi valori\n(programma, PID, indirizzo, porta, stato…)";
        if (compact) Padding = new Thickness(8, 4, 8, 4);
        Click += (_, _) => Open();
        Apply();
    }

    private void Apply()
    {
        _table.SetColumnRules(_rules);
        var active = _table.ActiveColumnFilters;
        var count = active == 0 ? "" : active == 1 ? ": 1 attivo" : $": {active} attivi";
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        if (_compact)
        {
            var icon = new TextBlock { Text = "\uE71C", VerticalAlignment = VerticalAlignment.Center };
            icon.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
            content.Children.Add(icon);
            if (active > 0) content.Children.Add(new TextBlock { Text = active.ToString(), Margin = new Thickness(5, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            ToolTip = "Filtri per colonna" + count + "\nMostra solo, escludi o evidenzia le righe con certi valori in una colonna";
        }
        else
        {
            content.Children.Add(new TextBlock { Text = "Filtri colonne" + count, VerticalAlignment = VerticalAlignment.Center });
        }
        // Un filtro resta anche dopo aver chiuso l'app: il pulsante colorato ricorda che la tabella non mostra tutto.
        foreach (var text in content.Children.OfType<TextBlock>())
            if (active > 0) text.SetResourceReference(TextBlock.ForegroundProperty, "AppAccentBrush");
        if (active > 0) SetResourceReference(BorderBrushProperty, "AppAccentBrush");
        else ClearValue(BorderBrushProperty);
        Content = content;
        System.Windows.Automation.AutomationProperties.SetName(this, "Filtri per colonna" + count);
        FontWeight = active == 0 ? FontWeights.Normal : FontWeights.SemiBold;
    }

    private void Save()
    {
        if (_settings is null) return;
        var kept = _rules.Where(r => !r.IsEmpty).ToList();
        if (kept.Count == 0) _settings.ColumnFilters.Remove(_key);
        else _settings.ColumnFilters[_key] = kept;
        _settings.Save();
    }

    private ColumnRule RuleFor(string column)
    {
        var rule = _rules.FirstOrDefault(r => r.Column == column);
        if (rule is null) _rules.Add(rule = new ColumnRule { Column = column });
        return rule;
    }

    private void Open()
    {
        if (_popup is { IsOpen: true }) { _popup.IsOpen = false; return; }
        // Il clic sul pulsante a riquadro aperto lo ha appena chiuso (clic fuori dal riquadro): non va riaperto.
        if ((DateTime.UtcNow - _closedAt).TotalMilliseconds < 250) return;

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        for (var i = 0; i < 3; i++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(170) });

        void Add(UIElement element, int row, int column)
        {
            grid.Children.Add(UiParts.At(element, row, column));
        }

        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Add(Head("Colonna", null), 0, 0);
        Add(Head("Mostra solo", "Restano solo le righe con uno di questi valori"), 0, 1);
        Add(Head("Escludi", "Le righe con uno di questi valori spariscono"), 0, 2);
        Add(Head("Evidenzia", "Le righe con uno di questi valori vengono colorate, le altre restano"), 0, 3);

        var boxes = new List<TextBox>();
        var row = 1;
        foreach (var (header, path) in _table.FilterableColumns)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Add(new TextBlock { Text = header, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) }, row, 0);
            var rule = RuleFor(path);
            Add(Box(rule.Include, v => rule.Include = v, boxes), row, 1);
            Add(Box(rule.Exclude, v => rule.Exclude = v, boxes), row, 2);
            Add(Box(rule.Highlight, v => rule.Highlight = v, boxes), row, 3);
            row++;
        }

        var help = UiParts.Caption(
            "Più valori separati da virgola, per esempio: firefox, chrome. Nei testi basta una parte del valore; " +
            "PID e porte devono essere uguali. Con l'asterisco: 192.168.* (inizia con), *.exe (finisce con). " +
            "I filtri di colonne diverse valgono insieme.", wrap: true);
        help.MaxWidth = 600;
        help.Margin = new Thickness(0, 10, 0, 0);

        var clear = UiParts.Button("Togli tutti i filtri", () =>
        {
            foreach (var box in boxes) box.Text = "";
        });
        clear.Margin = new Thickness(0);
        var close = UiParts.Button("Chiudi", () => { if (_popup is not null) _popup.IsOpen = false; });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        buttons.Children.Add(clear);
        buttons.Children.Add(close);

        var title = UiParts.Title("Filtri per colonna");
        title.Margin = new Thickness(0, 0, 0, 8);
        var panel = new StackPanel();
        panel.Children.Add(title);
        panel.Children.Add(new ScrollViewer { Content = grid, MaxHeight = 420, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        panel.Children.Add(help);
        panel.Children.Add(buttons);

        // Fondo pieno (non la scheda appena trasparente): il riquadro sta sopra la tabella.
        var frame = new Border { Child = panel, Padding = new Thickness(16, 14, 16, 14), CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1) };
        frame.SetResourceReference(Border.BackgroundProperty, "AppCardBrush");
        frame.SetResourceReference(Border.BorderBrushProperty, "TextControlElevationBorderBrush");
        frame.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "TextFillColorPrimaryBrush");

        _popup = new Popup
        {
            Child = frame,
            PlacementTarget = this,
            Placement = PlacementMode.Bottom,
            VerticalOffset = 6,
            StaysOpen = false,
            AllowsTransparency = true,
        };
        _popup.Closed += (_, _) =>
        {
            _closedAt = DateTime.UtcNow;
            Save();
        };
        _popup.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            _popup.IsOpen = false;
            e.Handled = true;
        };
        _popup.IsOpen = true;
        if (boxes.Count > 0) boxes[0].Focus();
    }

    private static TextBlock Head(string text, string? toolTip) => new()
    {
        Text = text, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 8, 6), ToolTip = toolTip,
    };

    private TextBox Box(string value, Action<string> set, List<TextBox> all)
    {
        var box = new TextBox { Text = value, MinHeight = 30, Margin = new Thickness(0, 2, 8, 2), VerticalContentAlignment = VerticalAlignment.Center };
        box.TextChanged += (_, _) =>
        {
            set(box.Text);
            Apply();
        };
        all.Add(box);
        return box;
    }
}
