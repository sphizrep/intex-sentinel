using System.Windows.Controls;
using IntExt.Core;

namespace IntExt.App;

/// <summary>
/// Scelta tra intervalli reali (1 settimana = ultimi 7 giorni, predefinita) e periodi di calendario (settimana da lunedì…),
/// uguale in tutti gli storici: Rete · Storico, Sistema · Storico, finestre di un programma o di un'app, Mappa, Router,
/// latenza del Net-Ops. Si cambia da Impostazioni › Generale o col tasto destro su un grafico di storico; le pagine aperte
/// ascoltano <see cref="Changed"/> e ricaricano dal periodo che arriva ad adesso.
/// </summary>
public static class HistoryPeriods
{
    private static readonly ScopedEvent<Action> ChangedEvent = new();
    public static event Action? Changed { add => ChangedEvent.Add(value); remove => ChangedEvent.Remove(value); }

    /// <summary>True = intervalli reali.</summary>
    public static bool Real => HistorySpans.Rolling;

    public const string SettingText = "Intervalli reali negli storici (1 settimana = ultimi 7 giorni)";

    public const string SettingHelp = "Acceso: 1 giorno = ultime 24 ore, 1 settimana = ultimi 7 giorni, 1 mese = ultimi 30 giorni, 3 mesi = ultimi 90 giorni. " +
                                      "Spento: periodi di calendario (oggi, la settimana da lunedì, il mese dal giorno 1). Vale per tutti gli storici di Rete e Sistema, " +
                                      "compresi Mappa, Router e latenza del Net-Ops.";

    /// <summary>Riprende la scelta dalle impostazioni (all'apertura della finestra e dopo un'importazione delle preferenze).</summary>
    public static void Apply(UiSettings settings)
    {
        if (HistorySpans.Rolling == settings.HistoryRealPeriods) return;
        HistorySpans.Rolling = settings.HistoryRealPeriods;
        ChangedEvent.Handlers?.Invoke();
    }

    /// <summary>Cambia la scelta, la salva e fa ricaricare gli storici aperti.</summary>
    public static void Set(bool real)
    {
        if (UiSettings.Current is { } settings && settings.HistoryRealPeriods != real)
        {
            settings.HistoryRealPeriods = real;
            settings.Save();
        }
        if (HistorySpans.Rolling == real) return;
        HistorySpans.Rolling = real;
        ChangedEvent.Handlers?.Invoke();
    }

    /// <summary>
    /// Casella «Intervalli reali» da mettere accanto ai periodi (1 giorno, 1 settimana…) di ogni storico, con lo stesso
    /// testo di aiuto. È la stessa scelta di Impostazioni › Generale e del tasto destro: cambiandola altrove si aggiorna.
    /// </summary>
    public static CheckBox Toggle(string text = "Intervalli reali", bool indent = true)
    {
        var box = new CheckBox
        {
            Content = text,
            IsChecked = Real,
            VerticalAlignment = System.Windows.VerticalAlignment.Center,
            Margin = new System.Windows.Thickness(indent ? 12 : 0, 0, 0, 0),
            ToolTip = SettingHelp,
        };
        box.Click += (_, _) => Set(box.IsChecked == true);
        Action sync = () => box.IsChecked = Real;
        // Iscritta solo mentre la casella è a schermo: niente riferimenti dalla classe statica a pagine chiuse.
        box.Loaded += (_, _) => { Changed -= sync; Changed += sync; box.IsChecked = Real; };
        box.Unloaded += (_, _) => Changed -= sync;
        return box;
    }

    /// <summary>Voce del tasto destro dei grafici di storico.</summary>
    public static MenuItem MenuItem()
    {
        var item = new MenuItem
        {
            Header = "Intervalli reali (1 settimana = ultimi 7 giorni)",
            IsCheckable = true,
            IsChecked = Real,
            ToolTip = SettingHelp,
        };
        item.Click += (_, _) => Set(item.IsChecked);
        return item;
    }
}
