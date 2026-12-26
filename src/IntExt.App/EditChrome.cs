using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace IntExt.App;

/// <summary>
/// I pezzi che «Personalizza» disegna uguali su ogni pagina, sopra le righe dei riquadri e sopra la griglia di La mia
/// pagina: il bordo da trascinare per cambiare una misura e la linea che mostra dove cadrà il riquadro trascinato.
/// </summary>
internal static class EditChrome
{
    /// <summary>Spessore della linea di inserimento.</summary>
    public const double MarkThickness = 4;

    private static readonly object GripTag = new();

    /// <summary>Bordo da trascinare: una barretta del colore d'accento in mezzo a uno spazio largo da prendere col mouse.</summary>
    public static Thumb Grip(bool vertical, string tip)
    {
        var bar = new FrameworkElementFactory(typeof(Border));
        bar.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        var line = new FrameworkElementFactory(typeof(Border));
        line.SetValue(Border.CornerRadiusProperty, new CornerRadius(2));
        line.SetResourceReference(Border.BackgroundProperty, "AppAccentBrush");
        line.SetValue(FrameworkElement.WidthProperty, vertical ? 4.0 : 48.0);
        line.SetValue(FrameworkElement.HeightProperty, vertical ? 48.0 : 4.0);
        line.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        line.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        bar.AppendChild(line);
        var thumb = new Thumb
        {
            Template = new ControlTemplate(typeof(Thumb)) { VisualTree = bar },
            Cursor = vertical ? Cursors.SizeWE : Cursors.SizeNS,
            ToolTip = tip,
            Focusable = false,
            Tag = GripTag,
        };
        AutomationProperties.SetName(thumb, tip);
        return thumb;
    }

    /// <summary>True se è uno dei bordi di «Personalizza»: Esc ne lascia a metà il trascinamento, e la misura resta com'era.</summary>
    public static bool IsGrip(Thumb thumb) => ReferenceEquals(thumb.Tag, GripTag);

    /// <summary>La linea di inserimento, nascosta finché non si trascina un riquadro.</summary>
    public static Border Mark()
    {
        var mark = new Border { CornerRadius = new CornerRadius(MarkThickness / 2), IsHitTestVisible = false, Visibility = Visibility.Collapsed };
        mark.SetResourceReference(Border.BackgroundProperty, "AppAccentBrush");
        return mark;
    }
}
