using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace IntExt.App;

/// <summary>Colonne "ricche" per le tabelle costruite da codice: nome con tessera colorata, valore con barretta.</summary>
internal static class TableCells
{
    /// <summary>Colonna di testo semplice: il testo troppo lungo finisce con i puntini; <paramref name="right"/> lo allinea a destra.</summary>
    public static DataGridTextColumn Text(string header, string path, string sortBy, DataGridLength width, bool right = false)
    {
        var column = new DataGridTextColumn { Header = header, Binding = new Binding(path), SortMemberPath = sortBy, Width = width };
        var style = new Style(typeof(TextBlock));
        style.Setters.Add(new Setter(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis));
        if (right) style.Setters.Add(new Setter(TextBlock.TextAlignmentProperty, TextAlignment.Right));
        column.ElementStyle = style;
        return column;
    }

    /// <summary>Colonna con un'etichetta colorata (testo da <paramref name="path"/>, tono da <paramref name="tonePath"/>).</summary>
    public static DataGridTemplateColumn PillColumn(string header, string path, string tonePath, string sortBy, DataGridLength width)
    {
        var pill = new FrameworkElementFactory(typeof(Pill));
        pill.SetBinding(Pill.TextProperty, new Binding(path));
        pill.SetBinding(Pill.ToneProperty, new Binding(tonePath));
        pill.SetValue(FrameworkElement.MarginProperty, new Thickness(2, 0, 2, 0));
        return new DataGridTemplateColumn
        {
            Header = header, SortMemberPath = sortBy, Width = width, ClipboardContentBinding = new Binding(path),
            CellTemplate = new DataTemplate { VisualTree = pill },
        };
    }

    /// <summary>Colonna con la tessera dell'iniziale e il nome (es. programma o processo).</summary>
    public static DataGridTemplateColumn Named(string header, string path, DataGridLength width)
    {
        var tile = new FrameworkElementFactory(typeof(Monogram));
        tile.SetBinding(Monogram.TextProperty, new Binding(path));
        tile.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 8, 0));
        tile.SetValue(DockPanel.DockProperty, Dock.Left);
        var text = new FrameworkElementFactory(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty, new Binding(path));
        text.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        text.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        var panel = new FrameworkElementFactory(typeof(DockPanel));
        panel.SetValue(FrameworkElement.MarginProperty, new Thickness(2, 0, 4, 0));
        panel.AppendChild(tile);
        panel.AppendChild(text);
        return new DataGridTemplateColumn
        {
            Header = header, SortMemberPath = path, Width = width, ClipboardContentBinding = new Binding(path),
            CellTemplate = new DataTemplate { VisualTree = panel },
        };
    }

    /// <summary>Colonna con un'icona (carattere del font delle icone di Windows) e un testo accanto.</summary>
    public static DataGridTemplateColumn Glyph(string header, string glyphPath, string textPath, DataGridLength width)
    {
        var icon = new FrameworkElementFactory(typeof(TextBlock));
        icon.SetBinding(TextBlock.TextProperty, new Binding(glyphPath));
        icon.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
        icon.SetValue(TextBlock.FontSizeProperty, 15.0);
        icon.SetValue(FrameworkElement.WidthProperty, 22.0);
        icon.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 6, 0));
        icon.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        icon.SetValue(DockPanel.DockProperty, Dock.Left);
        icon.SetValue(UIElement.OpacityProperty, 0.85);
        var text = new FrameworkElementFactory(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty, new Binding(textPath));
        text.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        text.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        var panel = new FrameworkElementFactory(typeof(DockPanel));
        panel.SetValue(FrameworkElement.MarginProperty, new Thickness(2, 0, 4, 0));
        panel.AppendChild(icon);
        panel.AppendChild(text);
        return new DataGridTemplateColumn
        {
            Header = header, SortMemberPath = textPath, Width = width, ClipboardContentBinding = new Binding(textPath),
            CellTemplate = new DataTemplate { VisualTree = panel },
        };
    }

    /// <summary>Colonna con il testo a destra e, accanto, una barretta proporzionale al valore.</summary>
    public static DataGridTemplateColumn Bar(string header, string textPath, string valuePath, DataGridLength width,
        double maximum, bool log = false, Brush? fill = null, string? fillPath = null)
    {
        var text = new FrameworkElementFactory(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty, new Binding(textPath));
        text.SetValue(FrameworkElement.WidthProperty, 62.0);
        text.SetValue(TextBlock.TextAlignmentProperty, TextAlignment.Right);
        text.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        text.SetValue(DockPanel.DockProperty, Dock.Right);
        var bar = new FrameworkElementFactory(typeof(MiniBar));
        bar.SetBinding(MiniBar.ValueProperty, new Binding(valuePath));
        bar.SetValue(MiniBar.MaximumProperty, maximum);
        bar.SetValue(MiniBar.LogProperty, log);
        if (fill is not null) bar.SetValue(MiniBar.FillProperty, fill);
        // Colore che dipende dalla riga (per esempio dal livello della perdita).
        if (fillPath is not null) bar.SetBinding(MiniBar.FillProperty, new Binding(fillPath));
        var panel = new FrameworkElementFactory(typeof(DockPanel));
        panel.SetValue(FrameworkElement.MarginProperty, new Thickness(2, 0, 6, 0));
        panel.AppendChild(text);
        panel.AppendChild(bar);
        return new DataGridTemplateColumn
        {
            Header = header, SortMemberPath = valuePath, Width = width, ClipboardContentBinding = new Binding(textPath),
            CellTemplate = new DataTemplate { VisualTree = panel },
        };
    }
}
