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

/// <summary>
/// Una pagina che si può vedere in più stili (la mappa dei dischi): la scelta si fa in «Personalizza», con un pulsante
/// nella barra accanto a Fine e Annulla, e si salva con la disposizione della pagina (<see cref="PageEdit.Style"/>).
/// </summary>
internal interface IPageStyles
{
    /// <summary>Il testo del pulsante, es. «Stile della mappa».</summary>
    string StylesTitle { get; }

    /// <summary>Gli stili, il primo è quello iniziale.</summary>
    IReadOnlyList<(string Id, string Name)> Styles { get; }

    /// <summary>Mostra la pagina in questo stile (null o sconosciuto = quello iniziale).</summary>
    void ShowStyle(string? id);
}
