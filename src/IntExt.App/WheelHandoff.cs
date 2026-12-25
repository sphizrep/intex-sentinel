using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace IntExt.App;

/// <summary>
/// Rotellina che "passa" alla pagina: un riquadro che scorre per conto suo (tabella, elenco con altezza massima) e che è già
/// in cima o in fondo, o che non ha nulla da scorrere, cede la rotellina al primo contenitore sopra di lui che può ancora
/// scorrere in quella direzione. Senza questo la pagina restava ferma con il mouse sopra una tabella, cosa frequente sugli
/// schermi piccoli dove i riquadri coprono quasi tutta la finestra. Con un tasto premuto (es. Ctrl) non cambia nulla.
/// Chi usa la rotellina per sé (zoom del globo e della mappa) non è un contenitore che scorre: lì resta tutto come prima.
/// </summary>
public static class WheelHandoff
{
    /// <summary>Righe per uno scatto della rotellina (quelle di Windows, di solito 3).</summary>
    private static int LinesPerNotch => SystemParameters.WheelScrollLines is > 0 and < 50 ? SystemParameters.WheelScrollLines : 3;

    public static void Install() => EventManager.RegisterClassHandler(typeof(Window), UIElement.PreviewMouseWheelEvent,
        new MouseWheelEventHandler(OnPreviewMouseWheel), true);

    private static void OnPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (e.Handled || e.Delta == 0 || Keyboard.Modifiers != ModifierKeys.None) return;
        if (e.OriginalSource is not DependencyObject source) return;
        var inner = FindScroller(source);
        if (inner is null || CanScroll(inner, e.Delta)) return;
        // Il più interno non può muoversi: cerca sopra di lui chi può.
        for (var outer = FindScroller(Parent(inner)); outer is not null; outer = FindScroller(Parent(outer)))
        {
            if (!CanScroll(outer, e.Delta)) continue;
            // Righe come la rotellina normale: vale sia per le pagine in pixel sia per le tabelle che scorrono a righe.
            var lines = Math.Max(1, (int)Math.Round(Math.Abs(e.Delta) / 120.0 * LinesPerNotch));
            for (var i = 0; i < lines; i++)
                if (e.Delta > 0) outer.LineUp(); else outer.LineDown();
            e.Handled = true;
            return;
        }
    }

    /// <summary>Il primo ScrollViewer risalendo dall'elemento (anche quello interno di una tabella).</summary>
    private static ScrollViewer? FindScroller(DependencyObject? from)
    {
        for (var d = from; d is not null; d = Parent(d))
            if (d is ScrollViewer sv) return sv;
        return null;
    }

    private static DependencyObject? Parent(DependencyObject d) =>
        d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) ?? LogicalTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);

    /// <summary>True se può ancora scorrere in verticale nella direzione della rotellina (delta positivo = verso l'alto).</summary>
    private static bool CanScroll(ScrollViewer sv, int delta) =>
        sv.ScrollableHeight > 0.5 && (delta > 0 ? sv.VerticalOffset > 0.5 : sv.VerticalOffset < sv.ScrollableHeight - 0.5);
}
