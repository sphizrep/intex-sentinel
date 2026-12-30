using System.Globalization;

namespace IntExt.Core.Texts;

/// <summary>
/// Una lingua dell'app. I suoi testi stanno in Texts/&lt;codice&gt;/*.json: per aggiungerne una (es. lo spagnolo) bastano la
/// cartella e una riga in <see cref="Languages.All"/>; TextsTests dice quali testi mancano.
/// </summary>
/// <param name="Code">"it", "en": è quello che si salva nelle impostazioni.</param>
/// <param name="Name">Nome della lingua scritto in quella lingua, per la scelta in Impostazioni.</param>
/// <param name="CultureName">Come si scrivono numeri e date (l'inglese è quello britannico: 30/12/2026, 1,240.5).</param>
public sealed record AppLanguage(string Code, string Name, string CultureName)
{
    public CultureInfo Culture { get; } = CultureInfo.GetCultureInfo(CultureName);
}

public static class Languages
{
    public static readonly AppLanguage Italian = new("it", "Italiano", "it-IT");
    public static readonly AppLanguage English = new("en", "English", "en-GB");

    public static readonly IReadOnlyList<AppLanguage> All = [Italian, English];

    public static AppLanguage? Find(string? code) =>
        All.FirstOrDefault(l => string.Equals(l.Code, code, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Lingua con cui parte l'app. Quella salvata vale sempre. Senza: chi aggiorna da una versione solo italiana resta in
    /// italiano; un'installazione nuova prende l'italiano se Windows è in italiano, altrimenti l'inglese.
    /// </summary>
    public static AppLanguage AtStart(string? saved, bool newInstall, CultureInfo windows)
    {
        if (Find(saved) is { } chosen) return chosen;
        if (!newInstall) return Italian;
        return windows.TwoLetterISOLanguageName == Italian.Code ? Italian : English;
    }
}
