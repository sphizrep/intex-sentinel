using System.Windows;
using System.Windows.Controls;
using static IntExt.App.UiParts;

namespace IntExt.App;

/// <summary>
/// «La mia pagina: parti da un modello» (1.2.5): tre schede (Solo il PC, Sicurezza, Tutto) con la disposizione dei riquadri
/// in piccolo e «Usa questo modello». Di base il modello va in una pagina nuova, così niente di quello che c'è si perde;
/// si può scegliere di sostituire i riquadri della pagina mostrata (con conferma).
/// </summary>
internal sealed class MyPageTemplatesWindow : Window
{
    private readonly RadioButton _newPage = new() { Content = "In una pagina nuova", IsChecked = true, Margin = new Thickness(0, 0, 18, 0) };
    private readonly RadioButton _replace;

    public MyPageTemplatesWindow(Window owner)
    {
        Owner = owner;
        Icon = owner.Icon;
        Title = "Modelli di La mia pagina";
        Width = 980; // le anteprime hanno il posto per i nomi dei riquadri piccoli
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "AppPageBrush");

        _replace = new RadioButton { Content = $"Al posto dei riquadri di «{MyPage.Active?.Name ?? "La mia pagina"}»" };
        var root = new StackPanel { Margin = new Thickness(26, 20, 26, 22) };
        root.Children.Add(new TextBlock { Text = "La mia pagina: parti da un modello", FontSize = 22, FontWeight = FontWeights.SemiBold });
        var sub = Caption("Scegli un punto di partenza. Poi aggiungi, togli e sposta i riquadri come sempre.", wrap: true);
        sub.Margin = new Thickness(0, 4, 0, 12);
        root.Children.Add(sub);
        var where = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 14) };
        where.Children.Add(new TextBlock { Text = "Dove:", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center });
        _newPage.GroupName = _replace.GroupName = "templateWhere";
        where.Children.Add(_newPage);
        where.Children.Add(_replace);
        root.Children.Add(where);

        var grid = new Grid();
        for (var i = 0; i < MyPage.Templates.Count; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            var card = TemplateCard(MyPage.Templates[i]);
            card.Margin = new Thickness(i == 0 ? 0 : 6, 0, i == MyPage.Templates.Count - 1 ? 0 : 6, 0);
            grid.Children.Add(At(card, 0, i));
        }
        root.Children.Add(grid);

        var close = Button("Chiudi", Close);
        close.IsCancel = true;
        close.HorizontalAlignment = HorizontalAlignment.Right;
        close.Margin = new Thickness(0, 16, 0, 0);
        root.Children.Add(close);
        Content = root;
    }

    private Border TemplateCard(MyPage.Template template)
    {
        var panel = new DockPanel { LastChildFill = false };
        var preview = Preview(template);
        DockPanel.SetDock(preview, Dock.Top);
        panel.Children.Add(preview);
        var name = new TextBlock { Text = template.Name, FontSize = 17, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 14, 0, 4) };
        DockPanel.SetDock(name, Dock.Top);
        panel.Children.Add(name);
        var text = Caption(template.Description, wrap: true);
        text.MinHeight = 36;
        DockPanel.SetDock(text, Dock.Top);
        panel.Children.Add(text);
        var use = Button("Usa questo modello", () => Use(template), accent: true);
        use.Margin = new Thickness(0, 12, 0, 0);
        use.HorizontalAlignment = HorizontalAlignment.Left;
        DockPanel.SetDock(use, Dock.Bottom);
        panel.Children.Add(use);
        var card = Card(panel);
        card.Padding = new Thickness(16);
        return card;
    }

    /// <summary>Disposizione dei riquadri in piccolo, su 12 colonne come la pagina vera.</summary>
    private static Grid Preview(MyPage.Template template)
    {
        var grid = new Grid { MinHeight = 150, VerticalAlignment = VerticalAlignment.Top };
        for (var c = 0; c < MyPageView.Columns; c++) grid.ColumnDefinitions.Add(new ColumnDefinition());
        var widgets = template.Widgets();
        var places = IntExt.Core.TileFlow.Arrange(widgets.Select(w => w.Span).ToList(), MyPageView.Columns);
        for (var i = 0; i < widgets.Count; i++)
        {
            var (row, col, span) = places[i];
            while (grid.RowDefinitions.Count <= row) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            // Il nome sta su due righe prima di finire con i puntini: nei riquadri piccoli si leggeva «Memo…», «Consu…».
            var label = new TextBlock
            {
                Text = MyPage.ShortName(widgets[i]), FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.Wrap,
                LineStackingStrategy = LineStackingStrategy.BlockLineHeight, LineHeight = 15, MaxHeight = 30, ToolTip = MyPage.ShortName(widgets[i]),
            };
            label.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
            var cell = new Border { Margin = new Thickness(2), Padding = new Thickness(6, 6, 5, 6), CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), Child = label };
            cell.SetResourceReference(Border.BackgroundProperty, "AppInsetBrush");
            cell.SetResourceReference(Border.BorderBrushProperty, "AppHairlineBrush");
            Grid.SetRow(cell, row);
            Grid.SetColumn(cell, col);
            Grid.SetColumnSpan(cell, span);
            grid.Children.Add(cell);
        }
        return grid;
    }

    private void Use(MyPage.Template template)
    {
        var replace = _replace.IsChecked == true && MyPage.Active is not null;
        if (replace && MyPage.Active!.Widgets.Count > 0 &&
            MessageBox.Show(this, $"I riquadri di «{MyPage.Active.Name}» vengono sostituiti da quelli del modello «{template.Name}». Continuare?",
                "Usa il modello", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;
        MyPage.ApplyTemplate(template, newPage: !replace, newPageName: UniqueName(template.Name));
        Close();
    }

    private static string UniqueName(string name)
    {
        var result = name;
        for (var n = 2; MyPage.Pages.Any(p => string.Equals(p.Name, result, StringComparison.CurrentCultureIgnoreCase)); n++) result = $"{name} {n}";
        return result;
    }
}
