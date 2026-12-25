using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

namespace IntExt.App;

/// <summary>
/// Striscia di riepilogo in stile "Costellazione", senza riquadri: ogni voce ha un'etichetta in maiuscoletto, un numero
/// grande luminoso con l'unità accanto, una piccola linea luminosa dell'andamento e una riga di dettaglio.
/// Le voci sono separate da una linea verticale sottile. Si usa in cima alle pagine con tabelle (es. Rete · Connessioni).
/// </summary>
public sealed class PulseStrip : Grid
{
    public PulseStrip()
    {
        Margin = new Thickness(0, 0, 0, 14);
    }

    /// <summary>Aggiunge una voce. Con <paramref name="click"/> la voce diventa cliccabile.</summary>
    public PulseItem Add(string label, string? toolTip = null, Action? click = null)
    {
        var item = new PulseItem(label, first: Children.Count == 0);
        if (toolTip is not null) item.ToolTip = toolTip;
        if (click is not null)
        {
            item.Cursor = System.Windows.Input.Cursors.Hand;
            item.MouseLeftButtonUp += (_, _) => click();
        }
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 150 });
        SetColumn(item, Children.Count);
        Children.Add(item);
        return item;
    }
}

/// <summary>Una voce della <see cref="PulseStrip"/>.</summary>
public sealed class PulseItem : Border
{
    private readonly TextBlock _value = new() { Text = "—" };
    private readonly TextBlock _unit = new() { Margin = new Thickness(8, 0, 0, 0), FontSize = 13 };
    private readonly TextBlock _detail = new() { FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly Sparkline _spark = new() { Height = 24, Margin = new Thickness(0, 2, 0, 2) };

    public PulseItem(string label, bool first)
    {
        Padding = new Thickness(first ? 2 : 22, 2, 22, 2);
        Background = Brushes.Transparent; // perché il clic funzioni anche negli spazi vuoti
        if (!first)
        {
            BorderThickness = new Thickness(1, 0, 0, 0);
            SetResourceReference(BorderBrushProperty, "AppHairlineVBrush");
        }

        var caption = new TextBlock { Text = label.ToUpperInvariant(), FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis };
        caption.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        _value.SetResourceReference(StyleProperty, "BigValue");
        _value.FontSize = 32;
        _unit.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        _detail.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");

        var number = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 0) };
        number.Children.Add(UiParts.Glowing(_value, 0.6));
        _unit.VerticalAlignment = VerticalAlignment.Bottom;
        _unit.Margin = new Thickness(8, 0, 0, 7);
        number.Children.Add(_unit);

        var panel = new StackPanel();
        panel.Children.Add(caption);
        panel.Children.Add(number);
        panel.Children.Add(_spark);
        panel.Children.Add(_detail);
        Child = panel;
    }

    /// <summary>Aggiorna valore, unità, colore, dettaglio e andamento (null = nessuna linea).</summary>
    public void Set(string value, string unit, Color color, string detail, IReadOnlyList<double>? trend)
    {
        _value.Text = value;
        _unit.Text = unit;
        if (_value.Foreground is not SolidColorBrush b || b.Color != color)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            _value.Foreground = brush;
        }
        _detail.Text = detail;
        _spark.Show(trend, color);
    }
}

/// <summary>
/// Linea dell'andamento luminosa: una linea nitida con sotto la stessa linea più spessa e sfocata (si sfoca solo la copia).
/// La scala parte da zero, così una linea piatta in basso vuol dire "niente".
/// </summary>
public sealed class Sparkline : Grid
{
    private readonly Path _glow = new() { StrokeThickness = 4, Opacity = 0.55, Effect = new BlurEffect { Radius = 5 }, IsHitTestVisible = false };
    private readonly Path _line = new() { StrokeThickness = 1.6, StrokeLineJoin = PenLineJoin.Round, IsHitTestVisible = false };
    private readonly Ellipse _now = new() { Width = 5, Height = 5, Fill = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false };
    private IReadOnlyList<double>? _values;

    public Sparkline()
    {
        ClipToBounds = false;
        Children.Add(_glow);
        Children.Add(_line);
        Children.Add(_now);
        SizeChanged += (_, _) => Redraw();
    }

    public void Show(IReadOnlyList<double>? values, Color color)
    {
        _values = values;
        if (_line.Stroke is not SolidColorBrush b || b.Color != color)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            _line.Stroke = _glow.Stroke = brush;
        }
        Redraw();
    }

    private void Redraw()
    {
        var v = _values;
        var w = ActualWidth;
        var h = ActualHeight;
        if (v is null || v.Count < 2 || w <= 0 || h <= 0)
        {
            _line.Data = _glow.Data = null;
            _now.Visibility = Visibility.Collapsed;
            return;
        }
        var max = 0.0;
        foreach (var x in v) if (x > max) max = x;
        if (max <= 0) max = 1;
        var pad = 3.0;
        var geometry = new StreamGeometry();
        Point last = default;
        using (var ctx = geometry.Open())
        {
            for (var i = 0; i < v.Count; i++)
            {
                var p = new Point(w * i / (v.Count - 1), pad + (h - 2 * pad) * (1 - Math.Clamp(v[i] / max, 0, 1)));
                if (i == 0) ctx.BeginFigure(p, false, false); else ctx.LineTo(p, true, true);
                last = p;
            }
        }
        geometry.Freeze();
        _line.Data = _glow.Data = geometry;
        _now.Visibility = Visibility.Visible;
        _now.Margin = new Thickness(last.X - 2.5, last.Y - 2.5, 0, 0);
    }
}
