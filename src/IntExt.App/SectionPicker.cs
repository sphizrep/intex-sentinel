using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using IntExt.Core.Preferences;
using static IntExt.App.UiParts;

namespace IntExt.App;

/// <summary>
/// «Cosa vuoi vedere nell'app?» (1.2.5): una scheda per sezione principale con un'anteprima piccola, a cosa serve in
/// parole semplici, a chi serve e un interruttore. Tutte accese all'inizio. La stessa griglia sta nella guida al primo
/// avvio (passo 3) e in Impostazioni › Generale; ogni cambio vale subito, senza riavviare.
/// </summary>
internal static class SectionPicker
{
    public const string ProtectionNote =
        "La protezione resta sempre attiva. Anche con «Rete» spenta l'app continua a controllare le connessioni, " +
        "ad aggiornare gli avvisi e ad avvisarti se un programma si collega a un indirizzo pericoloso.";

    /// <param name="changed">Chiamata dopo ogni cambio, già salvato (la finestra principale aggiorna la barra in alto).</param>
    /// <param name="barOrder">
    /// True = nell'ordine dei pulsanti in alto (Impostazioni › Generale, dove il titolo dice «nella barra in alto»);
    /// false = nell'ordine della guida, da quella per tutti a quella per esperti.
    /// </param>
    public static UIElement Build(UiSettings settings, int columns, Action changed, bool barOrder = false)
    {
        var root = new StackPanel();
        var grid = new Grid();
        for (var c = 0; c < columns; c++) grid.ColumnDefinitions.Add(new ColumnDefinition());
        var sections = barOrder
            ? MainSections.BarOrder.Select(id => MainSections.All.First(s => s.Id == id)).ToList()
            : MainSections.All;
        var rows = (sections.Count + columns - 1) / columns;
        for (var r = 0; r < rows; r++) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var switches = new List<CheckBox>();
        for (var i = 0; i < sections.Count; i++)
        {
            var section = sections[i];
            var toggle = Switch(section.Name, !settings.HiddenSections.Contains(section.Id));
            toggle.Click += (_, _) =>
            {
                if (MainSections.Set(settings.HiddenSections, section.Id, toggle.IsChecked == true))
                {
                    settings.Save();
                    changed();
                }
            };
            switches.Add(toggle);
            var card = SectionCard(section, toggle);
            card.Margin = new Thickness(i % columns == 0 ? 0 : 6, 0, i % columns == columns - 1 ? 0 : 6, 12);
            grid.Children.Add(At(card, i / columns, i % columns));
        }
        root.Children.Add(grid);

        var note = new Border
        {
            CornerRadius = new CornerRadius(10), Padding = new Thickness(14, 10, 14, 10), BorderThickness = new Thickness(1),
            Background = new SolidColorBrush(Color.FromArgb(0x26, 0x10, 0xB9, 0x81)), BorderBrush = new SolidColorBrush(Color.FromArgb(0x66, 0x10, 0xB9, 0x81)),
        };
        var noteRow = new DockPanel();
        var dot = new Ellipse { Width = 10, Height = 10, Fill = GoodBrush, Margin = new Thickness(0, 5, 10, 0), VerticalAlignment = VerticalAlignment.Top };
        DockPanel.SetDock(dot, Dock.Left);
        noteRow.Children.Add(dot);
        noteRow.Children.Add(new TextBlock { Text = ProtectionNote, TextWrapping = TextWrapping.Wrap, LineHeight = 19 });
        note.Child = noteRow;
        root.Children.Add(note);

        var all = Button("Mostra tutte", () =>
        {
            if (settings.HiddenSections.Count == 0) return;
            settings.HiddenSections.Clear();
            settings.Save();
            foreach (var s in switches) s.IsChecked = true;
            changed();
        });
        all.Margin = new Thickness(0, 10, 0, 0);
        all.HorizontalAlignment = HorizontalAlignment.Left;
        all.ToolTip = "Riaccende tutte e quattro le sezioni.";
        root.Children.Add(all);
        return root;
    }

    private static Border SectionCard(MainSection section, CheckBox toggle)
    {
        var panel = new StackPanel();
        panel.Children.Add(Preview(section.Id));
        var head = new DockPanel { Margin = new Thickness(0, 10, 0, 0), LastChildFill = true };
        DockPanel.SetDock(toggle, Dock.Right);
        head.Children.Add(toggle);
        // Il titolo va a capo invece di tagliarsi, anche con caratteri più grandi (Accessibilità).
        head.Children.Add(new TextBlock { Text = section.Name, FontSize = 16, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.None });
        panel.Children.Add(head);
        var text = Caption(section.Description, wrap: true);
        text.Margin = new Thickness(0, 6, 0, 8);
        text.MinHeight = 36;
        panel.Children.Add(text);
        var pill = new Border
        {
            CornerRadius = new CornerRadius(999), Padding = new Thickness(8, 2, 8, 3), BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Left, Child = new TextBlock { Text = section.Audience, FontSize = 12 },
        };
        pill.SetResourceReference(Border.BorderBrushProperty, "AppHairlineBrush");
        panel.Children.Add(pill);
        var card = Card(panel);
        card.Padding = new Thickness(14);
        return card;
    }

    /// <summary>Anteprima disegnata di ciò che si trova nella sezione (non uno screenshot: resta giusta col tema).</summary>
    private static Border Preview(string id)
    {
        FrameworkElement content = id switch
        {
            "SectionSys" => Bars(),
            "SectionNet" => Links(),
            "SectionHome" => Devices(),
            _ => new TextBlock
            {
                Text = "ping 1.1.1.1\n12 ms · 11 ms · 13 ms\ntraceroute · 8 passi", FontSize = 11, LineHeight = 17,
                FontFamily = (FontFamily)Application.Current.FindResource("MonoFont"),
            },
        };
        if (content is TextBlock t) t.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        var box = new Border { Height = 70, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Padding = new Thickness(10, 8, 10, 8), Child = content };
        box.SetResourceReference(Border.BackgroundProperty, "AppInsetBrush");
        box.SetResourceReference(Border.BorderBrushProperty, "AppHairlineBrush");
        return box;
    }

    private static Grid Bars()
    {
        var grid = new Grid();
        double[] heights = [0.35, 0.55, 0.42, 0.7, 0.48, 0.3, 0.62, 0.44];
        Metric[] colors = [Metric.Cpu, Metric.Cpu, Metric.Cpu, Metric.Memory, Metric.Memory, Metric.Disk, Metric.Disk, Metric.Download];
        for (var i = 0; i < heights.Length; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            var bar = new Border
            {
                Height = 52 * heights[i], VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(2, 0, 2, 0),
                CornerRadius = new CornerRadius(3, 3, 0, 0), Background = new SolidColorBrush(ThemeManager.ColorOf(colors[i])),
            };
            grid.Children.Add(At(bar, 0, i));
        }
        return grid;
    }

    private static Viewbox Links()
    {
        var canvas = new Viewbox { Stretch = Stretch.Uniform };
        var c = new Canvas { Width = 200, Height = 64 };
        var line = new SolidColorBrush(Color.FromArgb(0x99, 0xA3, 0xAA, 0xB8));
        foreach (var data in new[] { "M30 42 Q70 4 110 16", "M30 42 Q100 14 168 32", "M30 42 Q90 64 140 54" })
            c.Children.Add(new Path { Data = Geometry.Parse(data), Stroke = line, StrokeThickness = 1.2 });
        void Dot(double x, double y, double r, Brush fill)
        {
            var e = new Ellipse { Width = r * 2, Height = r * 2, Fill = fill };
            Canvas.SetLeft(e, x - r);
            Canvas.SetTop(e, y - r);
            c.Children.Add(e);
        }
        Dot(30, 42, 5, new SolidColorBrush(ThemeManager.ColorOf(Metric.Download)));
        Dot(110, 16, 4, GoodBrush);
        Dot(168, 32, 4, GoodBrush);
        Dot(140, 54, 4, AlertBrush);
        canvas.Child = c;
        return canvas;
    }

    private static Grid Devices()
    {
        var grid = new Grid { VerticalAlignment = VerticalAlignment.Center };
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.RowDefinitions.Add(new RowDefinition());
        grid.RowDefinitions.Add(new RowDefinition());
        string[] names = ["Router", "Telefono", "TV", "Stampante"];
        for (var i = 0; i < names.Length; i++)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 4) };
            row.Children.Add(new Ellipse { Width = 8, Height = 8, Fill = GoodBrush, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
            var t = new TextBlock { Text = names[i], FontSize = 11 };
            t.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
            row.Children.Add(t);
            grid.Children.Add(At(row, i / 2, i % 2));
        }
        return grid;
    }

    /// <summary>Interruttore acceso/spento (una CheckBox con l'aspetto di un interruttore: tastiera e lettore di schermo come una spunta).</summary>
    public static CheckBox Switch(string name, bool on)
    {
        // MinWidth 0: lo stile Fluent delle caselle riserva 120 px, e nelle schede strette l'interruttore (40 px)
        // toglieva spazio al titolo («Rete di casa» tagliato, 1.2.5).
        var box = new CheckBox
        {
            IsChecked = on, Template = SwitchTemplate, Cursor = System.Windows.Input.Cursors.Hand,
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right,
            MinWidth = 0, MinHeight = 0, Padding = new Thickness(0), Margin = new Thickness(8, 0, 0, 0),
        };
        System.Windows.Automation.AutomationProperties.SetName(box, $"Mostra {name}");
        box.ToolTip = on ? $"{name}: visibile nella barra in alto" : $"{name}: nascosta";
        box.Checked += (_, _) => box.ToolTip = $"{name}: visibile nella barra in alto";
        box.Unchecked += (_, _) => box.ToolTip = $"{name}: nascosta";
        return box;
    }

    private static readonly ControlTemplate SwitchTemplate = BuildSwitchTemplate();

    private static ControlTemplate BuildSwitchTemplate()
    {
        var track = new FrameworkElementFactory(typeof(Border), "Track");
        track.SetValue(FrameworkElement.WidthProperty, 40.0);
        track.SetValue(FrameworkElement.HeightProperty, 22.0);
        track.SetValue(Border.CornerRadiusProperty, new CornerRadius(11));
        track.SetValue(Border.PaddingProperty, new Thickness(2));
        track.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        track.SetValue(Border.BackgroundProperty, new SolidColorBrush(Color.FromRgb(0x3A, 0x3F, 0x4B)));
        track.SetValue(Border.BorderBrushProperty, Brushes.Transparent);
        var thumb = new FrameworkElementFactory(typeof(Ellipse), "Thumb");
        thumb.SetValue(FrameworkElement.WidthProperty, 16.0);
        thumb.SetValue(FrameworkElement.HeightProperty, 16.0);
        thumb.SetValue(Shape.FillProperty, Brushes.White);
        thumb.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left);
        track.AppendChild(thumb);

        var template = new ControlTemplate(typeof(CheckBox)) { VisualTree = track };
        var on = new Trigger { Property = System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, Value = true };
        on.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("AppAccentBrush"), "Track"));
        on.Setters.Add(new Setter(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Right, "Thumb"));
        template.Triggers.Add(on);
        var focus = new Trigger { Property = UIElement.IsKeyboardFocusedProperty, Value = true };
        focus.Setters.Add(new Setter(Border.BorderBrushProperty, Brushes.White, "Track"));
        template.Triggers.Add(focus);
        return template;
    }
}
