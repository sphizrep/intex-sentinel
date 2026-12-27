using System.Windows;
using System.Windows.Controls;
using IntExt.Core.Tables;

namespace IntExt.App;

/// <summary>
/// Ritmo delle tabelle "dal vivo" (connessioni, traffico per programma, processi), uguale in tutta l'app:
/// intervallo scelto dall'utente e Pausa. Monitoraggio, avvisi, blocchi e grafici non ne risentono:
/// cambia solo quando i dati nuovi entrano nelle tabelle.
/// </summary>
public static class TablePace
{
    private static UiSettings? _settings;

    /// <summary>Secondi tra un aggiornamento e l'altro; 0 = solo a mano.</summary>
    public static int Seconds { get; private set; } = RefreshPacing.Fastest;

    public static bool Paused { get; private set; }

    /// <summary>Quando è iniziata la pausa, per dirlo all'utente.</summary>
    public static DateTime? PausedAt { get; private set; }

    /// <summary>Intervallo o pausa cambiati: i controlli si ridisegnano.</summary>
    private static readonly ScopedEvent<Action> ChangedEvent = new();
    public static event Action? Changed { add => ChangedEvent.Add(value); remove => ChangedEvent.Remove(value); }

    /// <summary>Le tabelle devono mostrare subito gli ultimi dati ricevuti.</summary>
    private static readonly ScopedEvent<Action> FlushRequestedEvent = new();
    public static event Action? FlushRequested { add => FlushRequestedEvent.Add(value); remove => FlushRequestedEvent.Remove(value); }

    /// <summary>Legge l'intervallo salvato. La pausa non si salva: all'avvio le tabelle sono sempre vive.</summary>
    public static void Initialize(UiSettings settings)
    {
        _settings = settings;
        Seconds = RefreshPacing.Valid(settings.TableRefreshSeconds);
    }

    public static void SetSeconds(int seconds)
    {
        seconds = RefreshPacing.Valid(seconds);
        if (seconds == Seconds) return;
        Seconds = seconds;
        if (_settings is not null)
        {
            _settings.TableRefreshSeconds = seconds;
            _settings.Save();
        }
        ChangedEvent.Handlers?.Invoke();
        if (seconds > 0 && !Paused) FlushRequestedEvent.Handlers?.Invoke();
    }

    public static void SetPaused(bool paused)
    {
        if (paused == Paused) return;
        Paused = paused;
        PausedAt = paused ? DateTime.Now : null;
        ChangedEvent.Handlers?.Invoke();
        if (!paused) FlushRequestedEvent.Handlers?.Invoke();
    }

    /// <summary>"Aggiorna ora": una sola lettura, senza togliere la pausa.</summary>
    public static void RefreshNow()
    {
        if (Paused) PausedAt = DateTime.Now;
        FlushRequestedEvent.Handlers?.Invoke();
        ChangedEvent.Handlers?.Invoke();
    }
}

/// <summary>
/// Comandi da mettere sopra una tabella dal vivo: Pausa/Riprendi, intervallo (2, 5, 10 secondi o solo a mano)
/// e "Aggiorna ora" quando la tabella è ferma. Tutte le barre dell'app mostrano e cambiano la stessa scelta.
/// </summary>
public sealed class TablePaceBar : StackPanel
{
    private readonly Button _pause = new() { Padding = new Thickness(10, 4, 10, 4), VerticalAlignment = VerticalAlignment.Center };
    private readonly ComboBox _interval = new() { Margin = new Thickness(6, 0, 0, 0), MinWidth = 150, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _now = new() { Content = "Aggiorna ora", Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _state = new() { Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.SemiBold };
    private bool _syncing;

    public TablePaceBar()
    {
        Orientation = Orientation.Horizontal;
        VerticalAlignment = VerticalAlignment.Center;
        foreach (var seconds in RefreshPacing.Choices)
            _interval.Items.Add(new ComboBoxItem { Content = RefreshPacing.Label(seconds), Tag = seconds });
        _interval.ToolTip = "Ogni quanto le tabelle di connessioni, programmi e processi prendono i dati nuovi.\n" +
                            "Avvisi, blocchi e grafici restano sempre in tempo reale.";
        _now.ToolTip = "Mostra subito i dati più recenti, senza far ripartire l'aggiornamento automatico";
        _state.Foreground = UiParts.WarnBrush;

        _pause.Click += (_, _) => TablePace.SetPaused(!TablePace.Paused);
        _now.Click += (_, _) => TablePace.RefreshNow();
        _interval.SelectionChanged += (_, _) =>
        {
            if (!_syncing && _interval.SelectedItem is ComboBoxItem { Tag: int seconds }) TablePace.SetSeconds(seconds);
        };

        Children.Add(_pause);
        Children.Add(_interval);
        Children.Add(_now);
        Children.Add(_state);

        // Agganciata solo mentre è sullo schermo: le finestre chiuse non restano in memoria.
        Loaded += (_, _) =>
        {
            TablePace.Changed -= Sync;
            TablePace.Changed += Sync;
            Sync();
        };
        Unloaded += (_, _) => TablePace.Changed -= Sync;
        Sync();
    }

    private void Sync()
    {
        _syncing = true;
        try
        {
            foreach (ComboBoxItem item in _interval.Items)
                if (item.Tag is int seconds && seconds == TablePace.Seconds)
                    _interval.SelectedItem = item;
        }
        finally
        {
            _syncing = false;
        }

        var manual = TablePace.Seconds == 0;
        _pause.Content = TablePace.Paused ? "Riprendi" : "Pausa";
        _pause.ToolTip = TablePace.Paused
            ? "Fa ripartire l'aggiornamento delle tabelle"
            : "Ferma le tabelle così come sono, per leggerle con calma. Il monitoraggio continua.";
        _pause.Visibility = manual ? Visibility.Collapsed : Visibility.Visible;
        _now.Visibility = TablePace.Paused || manual ? Visibility.Visible : Visibility.Collapsed;
        _state.Text = TablePace.Paused
            ? $"In pausa: dati delle {TablePace.PausedAt:HH:mm:ss}"
            : manual ? "Ferma finché non premi «Aggiorna ora»" : "";
        _state.Visibility = _state.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }
}
