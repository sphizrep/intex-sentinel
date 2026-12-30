using System.Windows;
using System.Windows.Controls;
using IntExt.Core;

namespace IntExt.App;

/// <summary>
/// I cinque pulsanti dei periodi degli storici (1 giorno, 1 settimana, 2 settimane, 1 mese, 3 mesi), uguali in ogni storico,
/// con accanto la casella «Intervalli reali».
/// Con <c>preferenceKey</c> la scelta si ricorda (UiSettings.Choices) e resta finché non la si cambia.
/// </summary>
public sealed class HistorySpanBar : StackPanel
{
    private readonly Dictionary<HistorySpan, RadioButton> _buttons = new();
    private bool _quiet;

    public HistorySpan Value { get; private set; }

    /// <summary>Scatta quando l'utente sceglie un altro periodo.</summary>
    public event Action<HistorySpan>? Changed;

    /// <param name="group">Nome del gruppo dei pulsanti (unico per pagina o finestra).</param>
    /// <param name="initial">Periodo iniziale se non ce n'è uno salvato.</param>
    /// <param name="tabStyle">true: stile "Tab" (sottolineato) come nei riquadri; false: segmenti come nelle barre in alto.</param>
    /// <param name="realToggle">Mostra accanto ai periodi la casella «Intervalli reali» (<see cref="HistoryPeriods.Toggle"/>).</param>
    public HistorySpanBar(string group, HistorySpan initial = HistorySpan.Day, string? preferenceKey = null, bool tabStyle = false, bool realToggle = true)
    {
        Orientation = Orientation.Horizontal;
        VerticalAlignment = VerticalAlignment.Center;
        Value = initial;
        if (preferenceKey is not null && UiSettings.Current is { } settings && settings.Choices.TryGetValue(preferenceKey, out var saved))
            Value = HistorySpans.Parse(saved);
        foreach (var span in HistorySpans.All)
        {
            var s = span;
            var b = new RadioButton
            {
                Content = HistorySpans.Label(span),
                GroupName = group,
                IsChecked = span == Value,
                ToolTip = L.T("history-span-bar.history-for", HistorySpans.Label(span)),
                Margin = tabStyle ? new Thickness(0, 0, 4, 0) : new Thickness(0),
            };
            b.SetResourceReference(StyleProperty, tabStyle ? "Tab" : "Segment");
            b.Checked += (_, _) =>
            {
                if (_quiet || Value == s) return;
                Value = s;
                if (preferenceKey is not null && UiSettings.Current is { } st)
                {
                    st.Choices[preferenceKey] = HistorySpans.Key(s);
                    st.Save();
                }
                Changed?.Invoke(s);
            };
            _buttons[span] = b;
            Children.Add(b);
        }
        if (realToggle) Children.Add(HistoryPeriods.Toggle());
    }

    /// <summary>Cambia il periodo da codice senza far scattare <see cref="Changed"/>.</summary>
    public void Set(HistorySpan span)
    {
        Value = span;
        _quiet = true;
        _buttons[span].IsChecked = true;
        _quiet = false;
    }
}
