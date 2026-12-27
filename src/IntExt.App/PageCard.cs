using System.Windows;

namespace IntExt.App;

/// <summary>
/// Nome fisso di un riquadro dentro la sua pagina. È con questo che «Personalizza» ricorda dove sta un riquadro e se è
/// nascosto: un titolo riscritto, o che cambia con i dati, non fa perdere la disposizione. Lo dà chi costruisce il
/// riquadro: <c>Card(…).CardId("processes")</c> nel codice, <c>local:PageCard.Id="processes"</c> nel markup.
/// </summary>
/// <remarks>
/// Il nome vale dentro una pagina (due pagine possono avere tutte e due un riquadro "alerts"), è in inglese minuscolo come
/// quelli delle pagine di grafici, e una volta pubblicato non si cambia: chi lo cambia aggiunge la riga alla tabella di
/// conversione (<see cref="IntExt.Core.Preferences.PageCardNames"/>). Anche un contenitore può avere un nome: allora è un
/// riquadro solo con tutto quello che contiene, come l'elenco dei dischi, i cui riquadri nascono e spariscono con i dati.
/// </remarks>
public static class PageCard
{
    public static readonly DependencyProperty IdProperty =
        DependencyProperty.RegisterAttached("Id", typeof(string), typeof(PageCard), new PropertyMetadata(null));

    public static string? GetId(DependencyObject element) => (string?)element.GetValue(IdProperty);

    public static void SetId(DependencyObject element, string? value) => element.SetValue(IdProperty, value);

    /// <summary>
    /// Titolo da mostrare in «Personalizza» (etichetta del riquadro, elenco dei nascosti) quando il riquadro non ne ha uno
    /// suo in cima: senza, vale il titolo scritto nel riquadro.
    /// </summary>
    public static readonly DependencyProperty TitleProperty =
        DependencyProperty.RegisterAttached("Title", typeof(string), typeof(PageCard), new PropertyMetadata(null));

    public static string? GetTitle(DependencyObject element) => (string?)element.GetValue(TitleProperty);

    public static void SetTitle(DependencyObject element, string? value) => element.SetValue(TitleProperty, value);

    /// <summary>
    /// Quello che la pagina vuole per un riquadro che mostra e toglie da sola (l'altra vista di una scheda, un dato che su
    /// questo PC non c'è): true a schermo, false no, null non l'ha mai detto. Si scrive con <see cref="ShowCard"/>.
    /// </summary>
    public static readonly DependencyProperty ShownProperty =
        DependencyProperty.RegisterAttached("Shown", typeof(bool?), typeof(PageCard),
            new PropertyMetadata(null, (d, _) => { if (d is FrameworkElement card) PageEditor.PageShows(card); }));

    public static bool? GetShown(DependencyObject element) => (bool?)element.GetValue(ShownProperty);

    /// <summary>
    /// Il riquadro si può nascondere anche quando è l'ultimo a schermo, perché la pagina ha altro da mostrare che non è un
    /// riquadro (la mappa di Rete › Panoramica, con i suoi tre elenchi a destra). Senza, almeno un riquadro resta sempre.
    /// </summary>
    public static readonly DependencyProperty OptionalProperty =
        DependencyProperty.RegisterAttached("Optional", typeof(bool), typeof(PageCard), new PropertyMetadata(false));

    public static bool GetOptional(DependencyObject element) => (bool)element.GetValue(OptionalProperty);

    public static void SetOptional(DependencyObject element, bool value) => element.SetValue(OptionalProperty, value);

    /// <summary>Dà al riquadro il suo nome fisso (e, se serve, il titolo per «Personalizza») e lo restituisce.</summary>
    public static T CardId<T>(this T element, string id, string? title = null) where T : FrameworkElement
    {
        SetId(element, id);
        if (title is not null) SetTitle(element, title);
        return element;
    }

    /// <summary>
    /// La pagina mostra o toglie un suo riquadro. Va usato al posto di <c>Visibility</c> per i riquadri con un nome: così
    /// uno che l'utente ha nascosto con la × resta nascosto anche quando la pagina lo rimostrerebbe, e quando lui lo
    /// rimette torna com'è giusto adesso per la pagina, non com'era nel momento in cui l'aveva tolto.
    /// </summary>
    public static void ShowCard(this FrameworkElement card, bool show) => card.SetValue(ShownProperty, show);
}
