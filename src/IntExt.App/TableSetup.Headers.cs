using System.Collections.Concurrent;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;

namespace IntExt.App;

/// <summary>
/// Intestazioni delle tabelle: uno stile solo in tutta l'app (scelta dell'utente, 2026-12-27: tutte in maiuscolo piccolo),
/// la freccia dell'ordinamento accanto al nome della colonna e nessuna colonna più stretta della sua intestazione.
/// </summary>
public sealed partial class TableSetup
{
    private const double HeaderFontSize = 11;

    /// <summary>Margine interno dell'intestazione a sinistra e a destra (quello del tema Fluent).</summary>
    private const double HeaderPadding = 4;

    /// <summary>Posto della freccia dell'ordinamento accanto al testo: il segno e lo spazio che lo stacca.</summary>
    private const double SortArrowRoom = 14;

    private static readonly CultureInfo Italian = CultureInfo.GetCultureInfo("it-IT");
    private static Style? _header;

    /// <summary>
    /// Intestazioni comuni anche per una tabella che tiene il resto dell'aspetto di Windows (Avvisi, Registro azioni).
    /// Lo stile messo a mano da una pagina resta com'è; quello che una tabella del file XAML riceve dal tema no: è per
    /// quello che fino alla 1.3.0 Connessioni, Destinazioni vagliate e Liste avevano le intestazioni in grassetto.
    /// </summary>
    public static void ApplyHeaderLook(DataGrid grid)
    {
        var source = DependencyPropertyHelper.GetValueSource(grid, DataGrid.ColumnHeaderStyleProperty).BaseValueSource;
        if (source != BaseValueSource.Local && HeaderStyle(grid) is { } header) grid.ColumnHeaderStyle = header;
        KeepHeadersWhole(grid);
    }

    /// <summary>La tabella ha le intestazioni comuni (per la prova automatica delle pagine).</summary>
    internal static bool HasCommonHeaders(DataGrid grid) => _header is not null && ReferenceEquals(grid.ColumnHeaderStyle, _header);

    /// <summary>Intestazioni discrete: testo piccolo e secondario sopra la linea sottile (il resto resta quello Fluent).</summary>
    private static Style? HeaderStyle(FrameworkElement anchor)
    {
        if (_header is not null) return _header;
        if (anchor.TryFindResource(typeof(DataGridColumnHeader)) is not Style fluent) return null;
        var style = new Style(typeof(DataGridColumnHeader), fluent);
        style.Setters.Add(new Setter(Control.FontSizeProperty, HeaderFontSize));
        style.Setters.Add(new Setter(Control.FontWeightProperty, FontWeights.SemiBold));
        style.Setters.Add(new Setter(FrameworkElement.MinHeightProperty, 30.0));
        style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(HeaderPadding, 0, HeaderPadding, 0)));
        style.Setters.Add(new Setter(Control.ForegroundProperty, new DynamicResourceExtension("TextFillColorSecondaryBrush")));
        // Stile "Costellazione": intestazioni in maiuscoletto grigio, discrete (il testo dell'intestazione resta quello
        // originale per filtri, colonne nascoste e copia: cambia solo come viene mostrato).
        style.Setters.Add(new Setter(ContentControl.ContentTemplateSelectorProperty, new CapsHeaderSelector()));
        style.Setters.Add(new Setter(Control.TemplateProperty, HeaderTemplate()));
        return _header = style;
    }

    /// <summary>
    /// L'intestazione del tema Fluent con una differenza: la freccia dell'ordinamento sta subito dopo il nome della
    /// colonna invece che in fondo, dove in una colonna larga finiva sopra la colonna accanto. Senza ordinamento non
    /// occupa posto. I due bordi che si trascinano per allargare la colonna sono quelli del tema.
    /// </summary>
    private static ControlTemplate HeaderTemplate()
    {
        var separator = new FrameworkElementFactory(typeof(Border));
        separator.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(DataGridColumnHeader.SeparatorBrushProperty));
        separator.SetValue(UIElement.VisibilityProperty, new TemplateBindingExtension(DataGridColumnHeader.SeparatorVisibilityProperty));
        separator.SetValue(Border.BorderThicknessProperty, new Thickness(0, 0, 1, 0));

        var arrow = new FrameworkElementFactory(typeof(TextBlock), "SortIndicator");
        arrow.SetValue(DockPanel.DockProperty, Dock.Right);
        arrow.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        arrow.SetValue(UIElement.VisibilityProperty, Visibility.Collapsed);
        arrow.SetValue(FrameworkElement.MarginProperty, new Thickness(5, 0, 1, 0));
        arrow.SetResourceReference(TextBlock.FontFamilyProperty, "SymbolThemeFontFamily");
        arrow.SetValue(TextBlock.FontSizeProperty, 8.0);
        arrow.SetValue(TextBlock.TextProperty, "\uF090");

        var content = new FrameworkElementFactory(typeof(ContentPresenter));
        content.SetValue(FrameworkElement.VerticalAlignmentProperty, new TemplateBindingExtension(Control.VerticalContentAlignmentProperty));
        content.SetValue(UIElement.SnapsToDevicePixelsProperty, new TemplateBindingExtension(UIElement.SnapsToDevicePixelsProperty));

        var line = new FrameworkElementFactory(typeof(DockPanel));
        line.SetValue(FrameworkElement.HorizontalAlignmentProperty, new TemplateBindingExtension(Control.HorizontalContentAlignmentProperty));
        line.AppendChild(arrow); // per prima: quando lo spazio non basta è il nome ad accorciarsi con i puntini
        line.AppendChild(content);

        var inner = new FrameworkElementFactory(typeof(Grid));
        inner.AppendChild(line);
        inner.AppendChild(Gripper("PART_LeftHeaderGripper", HorizontalAlignment.Left));
        inner.AppendChild(Gripper("PART_RightHeaderGripper", HorizontalAlignment.Right));

        var face = new FrameworkElementFactory(typeof(Border));
        face.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        face.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
        face.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
        face.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
        face.AppendChild(inner);

        var root = new FrameworkElementFactory(typeof(Grid));
        root.AppendChild(separator);
        root.AppendChild(face);

        var template = new ControlTemplate(typeof(DataGridColumnHeader)) { VisualTree = root };
        template.Triggers.Add(HeaderTrigger(UIElement.IsMouseOverProperty, "DataGridHeaderBackgroundPointerOver", "DataGridHeaderBorderBrushPointerOver"));
        template.Triggers.Add(HeaderTrigger(ButtonBase.IsPressedProperty, "DataGridHeaderBackgroundPressed", "DataGridHeaderBorderBrushPressed"));
        var ascending = new Trigger { Property = DataGridColumnHeader.SortDirectionProperty, Value = ListSortDirection.Ascending };
        ascending.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Visible, "SortIndicator"));
        template.Triggers.Add(ascending);
        var descending = new Trigger { Property = DataGridColumnHeader.SortDirectionProperty, Value = ListSortDirection.Descending };
        descending.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Visible, "SortIndicator"));
        descending.Setters.Add(new Setter(TextBlock.TextProperty, "\uF08E", "SortIndicator"));
        template.Triggers.Add(descending);
        template.Seal();
        return template;
    }

    private static Trigger HeaderTrigger(DependencyProperty property, string background, string border)
    {
        var trigger = new Trigger { Property = property, Value = true };
        trigger.Setters.Add(new Setter(Control.BackgroundProperty, new DynamicResourceExtension(background)));
        trigger.Setters.Add(new Setter(Control.BorderBrushProperty, new DynamicResourceExtension(border)));
        return trigger;
    }

    /// <summary>Bordo dell'intestazione che si trascina per allargare o stringere la colonna: invisibile, largo 8.</summary>
    private static FrameworkElementFactory Gripper(string name, HorizontalAlignment side)
    {
        var fill = new FrameworkElementFactory(typeof(Border));
        fill.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        var look = new ControlTemplate(typeof(Thumb)) { VisualTree = fill };
        look.Seal();
        var thumb = new FrameworkElementFactory(typeof(Thumb), name);
        thumb.SetValue(FrameworkElement.HorizontalAlignmentProperty, side);
        thumb.SetValue(FrameworkElement.WidthProperty, 8.0);
        thumb.SetValue(FrameworkElement.CursorProperty, Cursors.SizeWE);
        thumb.SetValue(Control.BackgroundProperty, Brushes.Transparent);
        thumb.SetValue(FrameworkElement.OverridesDefaultStyleProperty, true);
        thumb.SetValue(Control.TemplateProperty, look);
        return thumb;
    }

    /// <summary>Mostra in maiuscolo le intestazioni di testo; le altre (caselle, icone) restano come sono.</summary>
    private sealed class CapsHeaderSelector : DataTemplateSelector
    {
        private static DataTemplate? _caps;

        public override DataTemplate? SelectTemplate(object item, DependencyObject container)
        {
            if (item is not string) return null;
            if (_caps is not null) return _caps;
            var text = new FrameworkElementFactory(typeof(TextBlock));
            text.SetBinding(TextBlock.TextProperty, new Binding { Converter = new CapsConverter() });
            text.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
            text.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            _caps = new DataTemplate { VisualTree = text };
            _caps.Seal();
            return _caps;
        }
    }

    private sealed class CapsConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
            value is string s ? s.ToUpper(Italian) : value;

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
    }

    // ---------------- Colonne mai più strette dell'intestazione ----------------

    /// <summary>
    /// Larghezza minima di una colonna che si prende lo spazio che resta (nome, percorso, descrizione): senza, in una
    /// tabella stretta era lei a sparire per prima, ed è quasi sempre la colonna che dice di che riga si tratta.
    /// </summary>
    private const double FillColumnFloor = 110;

    private static readonly ConditionalWeakTable<DataGrid, object> WholeHeaders = new();
    private static readonly ConcurrentDictionary<(string Text, string Font), double> HeaderWidths = new();

    /// <summary>
    /// La larghezza minima di ogni colonna con un'intestazione di testo diventa quella che serve a leggerla per intero,
    /// freccia dell'ordinamento compresa: fino alla 1.3.0 molte colonne nascevano più strette («PROCE…», «CONFRON…») e
    /// si potevano stringere fino a far sparire il nome. Le colonne che riempiono lo spazio non scendono sotto
    /// <see cref="FillColumnFloor"/>, e un testo che non ci sta finisce con i puntini invece di essere tagliato di netto.
    /// Vale per le colonne di adesso e per quelle aggiunte dopo; una colonna può sempre essere allargata, e una tabella
    /// che non ci sta tutta scorre di lato.
    /// </summary>
    private static void KeepHeadersWhole(DataGrid grid)
    {
        if (WholeHeaders.TryGetValue(grid, out _)) return;
        WholeHeaders.Add(grid, grid);
        // Si misura quando la tabella è nella pagina: prima non ha ancora il carattere dell'app.
        grid.Loaded += (_, _) => FitColumns(grid);
        grid.Columns.CollectionChanged += (_, _) => { if (grid.IsLoaded) FitColumns(grid); };
        if (grid.IsLoaded) FitColumns(grid);
    }

    private static void FitColumns(DataGrid grid)
    {
        foreach (var column in grid.Columns)
        {
            TrimText(column);
            if (column.Header is not string { Length: > 0 } text) continue;
            var needed = Math.Max(HeaderWidth(grid, text), column.Width.IsStar ? FillColumnFloor : 0);
            if (column.MinWidth < needed) column.MinWidth = needed;
        }
    }

    /// <summary>Una colonna di solo testo che non dice come accorciarlo lo accorcia con i puntini.</summary>
    private static void TrimText(DataGridColumn column)
    {
        if (column is not DataGridTextColumn text) return;
        for (var s = text.ElementStyle; s is not null; s = s.BasedOn)
            if (s.Setters.OfType<Setter>().Any(x => x.Property == TextBlock.TextTrimmingProperty)) return;
        var trimmed = new Style(typeof(TextBlock), text.ElementStyle);
        trimmed.Setters.Add(new Setter(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis));
        text.ElementStyle = trimmed;
    }

    /// <summary>Larghezza che serve a un'intestazione: il testo in maiuscolo, i margini e il posto della freccia.</summary>
    internal static double HeaderWidth(DataGrid grid, string text) =>
        HeaderWidths.GetOrAdd((text, grid.FontFamily.ToString()), _ =>
        {
            var probe = new TextBlock { Text = text.ToUpper(Italian), FontFamily = grid.FontFamily, FontSize = HeaderFontSize, FontWeight = FontWeights.SemiBold };
            TextOptions.SetTextFormattingMode(probe, TextOptions.GetTextFormattingMode(grid));
            probe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return Math.Ceiling(probe.DesiredSize.Width) + 2 * HeaderPadding + SortArrowRoom + 1;
        });
}
