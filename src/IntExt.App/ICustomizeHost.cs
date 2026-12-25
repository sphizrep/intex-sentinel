using System.Windows.Controls;

namespace IntExt.App;

/// <summary>
/// Una pagina senza schede in alto (La mia pagina, Avvisi) tiene il pulsante «Personalizza» nella sua prima riga, a
/// destra: sopra di lei la riga delle schede è vuota, e il pulsante da solo la terrebbe aperta per niente. La pagina dà
/// solo il posto, che finché è vuoto non occupa spazio. Il pulsante è uno, della finestra: ce lo mette quando la pagina
/// è aperta lì, e lo riprende quando si passa a un'altra pagina o la si porta in una finestra a parte.
/// </summary>
internal interface ICustomizeHost
{
    Decorator CustomizeSlot { get; }
}
