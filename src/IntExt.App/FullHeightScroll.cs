using System.Windows;
using System.Windows.Controls;

namespace IntExt.App;

/// <summary>
/// Zona che scorre solo per necessità (revisione della 1.3.0: «Soglie e avvisi» in Sensori e «Dati del processore»
/// restavano in una finestrella con la sua barra, dentro una pagina che scorre già). Alla pagina chiede l'altezza intera
/// del suo contenuto (<see cref="FloorStack.FloorOf"/>), così di norma si vede tutto e a scorrere è la pagina. La barra
/// compare solo quando al riquadro si dà meno spazio di quello che gli serve: una riga accorciata a mano in «Personalizza».
/// Va usata per contenuti di lunghezza limitata (un modulo, un elenco di poche voci): un elenco che può crescere senza
/// fine resta una tabella o uno ScrollViewer normale, altrimenti la pagina diventerebbe lunga quanto l'elenco.
/// </summary>
internal sealed class FullHeightScroll : ScrollViewer
{
    public FullHeightScroll(UIElement content)
    {
        Content = content;
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        Focusable = false;
    }

    /// <summary>
    /// Altezza del contenuto intero, alla larghezza dell'ultima misura: dentro uno ScrollViewer il contenuto è misurato
    /// senza limite di altezza, quindi quella che chiede è la sua altezza vera anche quando se ne vede solo una parte.
    /// </summary>
    public double ContentHeight =>
        (Content as UIElement is { Visibility: not Visibility.Collapsed } content ? content.DesiredSize.Height : 0)
        + Padding.Top + Padding.Bottom;
}
