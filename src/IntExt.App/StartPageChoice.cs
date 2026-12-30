using System.Windows.Controls;

namespace IntExt.App;

/// <summary>
/// «Rendi pagina iniziale»: la stessa voce nel tasto destro di sezioni, schede, sotto-schede e pagine personali. Scrive
/// la stessa impostazione di Impostazioni › Generale › Scheda all'apertura; per una pagina personale segna anche quale.
/// </summary>
public static class StartPageChoice
{
    public const string MyPageNav = "NavMyPage";
    private static string Header => L.T("start-page-choice.set-as-start-page");
    private const string First = "NavNetOverview";

    /// <summary>Scheda che si apre all'avvio (nome del pulsante «Nav…»).</summary>
    public static string Current(UiSettings settings) => NavAliases.Resolve(settings.StartPage ?? First);

    /// <summary>Sceglie la scheda iniziale; <paramref name="page"/> è la pagina personale da aprire (null = l'ultima mostrata).</summary>
    public static void Set(UiSettings settings, string nav, MyPageSet? page = null)
    {
        settings.StartPage = nav;
        foreach (var p in settings.MyPages) p.OpenAtStart = ReferenceEquals(p, page);
        settings.Save();
    }

    /// <summary>All'avvio, se si parte da La mia pagina: mostra quella scelta con «Rendi pagina iniziale», se ce n'è una.</summary>
    public static void ShowStartingMyPage(UiSettings settings)
    {
        var index = settings.MyPages.FindIndex(p => p.OpenAtStart);
        if (index >= 0) settings.MyPageActive = index;
    }

    /// <summary>Voce di menu; grigia con «lo è già» quando la pagina è già quella iniziale.</summary>
    public static MenuItem Item(UiSettings settings, string nav, MyPageSet? page = null)
    {
        // Dal pulsante La mia pagina si riapre l'ultima mostrata; da una pagina personale sempre quella.
        var already = Current(settings) == nav &&
                      (nav != MyPageNav || (page is null ? !settings.MyPages.Any(p => p.OpenAtStart) : page.OpenAtStart));
        return already
            ? MenuGrammar.Unavailable(Header, L.T("start-page-choice.already-set"), MenuBand.Page)
            : MenuGrammar.Item(Header, () => Set(settings, nav, page), MenuBand.Page);
    }
}
