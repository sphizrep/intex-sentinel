using System.Windows;
using System.Windows.Controls;
using IntExt.Core.Ipc;
using static IntExt.App.UiParts;

namespace IntExt.App;

/// <summary>
/// Guida al primo avvio (0.23.0), in 5 passi: Cosa fa, Liste e database, Cosa vuoi vedere (1.2.5: sezioni principali
/// accese o nascoste, vedi <see cref="SectionPicker"/>), Avvisare o bloccare, PIN. Al passo 2 un solo
/// pulsante «Scarica tutto» (blacklist, database ASN e geografico, ognuno con la sua spunta) oppure «Salta per ora»: è
/// l'unico download proposto dall'app; dopo, liste e database si aggiornano solo a mano (scelta dell'utente).
/// Compare da sola una volta, alla prima apertura dopo un'installazione nuova; si riapre da Impostazioni › Guida e glossario.
/// </summary>
public sealed class FirstRunWindow : Window
{
    private readonly DashboardModel _model;
    private readonly UiSettings _settings;
    private readonly ContentControl _page = new() { Focusable = false };
    private readonly StackPanel _steps = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 18) };
    private readonly Button _back, _next;
    private readonly CheckBox _lists = new() { Content = "Blacklist pubbliche (5 liste, pochi MB)", IsChecked = true, Margin = new Thickness(0, 4, 0, 4) };
    private readonly CheckBox _asn = new() { Content = "Database ASN, per i nomi delle reti nel traceroute (circa 20 MB)", IsChecked = true, Margin = new Thickness(0, 4, 0, 4) };
    private readonly CheckBox _geo = new() { Content = "Database geografico, per la mappa delle connessioni (circa 120 MB)", IsChecked = true, Margin = new Thickness(0, 4, 0, 4) };
    private readonly TextBlock _downloadState = Caption("", wrap: true);
    private readonly DownloadProgress _progress; // una barra per lista e per database (1.1.3); la stessa di Impostazioni › Liste e database
    private Button? _download;
    private int _step;
    private bool _downloadStarted;

    private static readonly string[] StepNames = ["Cosa fa", "Liste e database", "Cosa vuoi vedere", "Avvisare o bloccare", "PIN"];

    public FirstRunWindow(Window owner, DashboardModel model, UiSettings settings)
    {
        _model = model;
        _settings = settings;
        _progress = new DownloadProgress(model) { Margin = new Thickness(0, 8, 0, 0) };
        Closed += (_, _) => _progress.Detach();
        Owner = owner;
        Icon = owner.Icon;
        Title = "Benvenuto in InteX Sentinel";
        Width = 680;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "AppPageBrush");

        _back = Button("Indietro", () => Go(_step - 1));
        _next = Button("Avanti", () => Go(_step + 1), accent: true);
        _next.MinWidth = 110;
        var skipAll = Button("Chiudi la guida", Finish);
        skipAll.ToolTip = "La guida non ricompare da sola; si riapre da Impostazioni › Guida e glossario.";
        var buttons = new DockPanel { Margin = new Thickness(0, 22, 0, 0), LastChildFill = false };
        DockPanel.SetDock(skipAll, Dock.Left);
        buttons.Children.Add(skipAll);
        DockPanel.SetDock(_next, Dock.Right);
        DockPanel.SetDock(_back, Dock.Right);
        buttons.Children.Add(_next);
        buttons.Children.Add(_back);

        var root = new StackPanel { Margin = new Thickness(28, 22, 28, 22) };
        root.Children.Add(Title("Benvenuto in InteX Sentinel"));
        _steps.Margin = new Thickness(0, 12, 0, 18);
        root.Children.Add(_steps);
        root.Children.Add(_page);
        root.Children.Add(buttons);
        Content = root;
        Closed += (_, _) => MarkDone();
        Go(0);
    }

    private void Go(int step)
    {
        if (step >= StepNames.Length)
        {
            Finish();
            return;
        }
        _step = Math.Max(0, step);
        _steps.Children.Clear();
        for (var i = 0; i < StepNames.Length; i++)
        {
            var t = new TextBlock { Text = $"{i + 1}  {StepNames[i]}", Margin = new Thickness(0, 0, 18, 0), FontWeight = i == _step ? FontWeights.SemiBold : FontWeights.Normal };
            if (i != _step) t.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
            _steps.Children.Add(t);
        }
        _back.Visibility = _step == 0 ? Visibility.Hidden : Visibility.Visible;
        _next.Content = _step == StepNames.Length - 1 ? "Fine" : "Avanti";
        _page.Content = _step switch
        {
            0 => Text("Con chi parla il tuo PC",
                "InteX Sentinel mostra in ogni momento con chi comunica il PC: programmi, indirizzi, Paesi e traffico. " +
                "Confronta le destinazioni con blacklist pubbliche e ti avvisa se un programma si collega a un indirizzo noto come pericoloso, " +
                "con la possibilità di bloccarlo. Guarda anche le risorse del PC (CPU, memoria, dischi, sensori) e la rete di casa.\n\n" +
                "I tuoi dati restano sul PC. L'app si collega a Internet per ciò che chiedi tu e, al massimo una volta al giorno all'avvio, " +
                "per vedere su GitHub se c'è una versione nuova: te lo dice e basta, senza scaricarla. Si spegne in Impostazioni › Aggiornamenti."),
            1 => Downloads(),
            2 => Sections(),
            3 => Text("Avvisare o bloccare",
                "Quando un programma contatta una destinazione in blacklist arriva una notifica di Windows con Blocca e Consenti; la decisione viene ricordata " +
                "in Rete › Protezione › Destinazioni vagliate, dove puoi cambiarla quando vuoi.\n\n" +
                "Per ogni lista puoi anche scegliere il blocco automatico (Rete › Protezione › Liste). I blocchi si fanno con regole del Firewall di Windows " +
                "o, se usi un altro firewall, con filtri dell'app; si tolgono quando sblocchi. Tutti gli avvisi si ritrovano nel pulsante Avvisi in alto."),
            _ => Pin(),
        };
    }

    private static StackPanel Text(string title, string body)
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = title, FontSize = 16, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 8) });
        panel.Children.Add(new TextBlock { Text = body, TextWrapping = TextWrapping.Wrap, LineHeight = 20 });
        return panel;
    }

    private StackPanel Downloads()
    {
        var panel = (StackPanel)Text("Scarica le liste per essere protetto",
            "Senza le liste l'app non può riconoscere le destinazioni pericolose. Questo è l'unico download che ti viene proposto: " +
            "dopo, liste e database si aggiornano solo quando lo chiedi tu (Impostazioni › Liste e database).");
        var boxes = new StackPanel { Margin = new Thickness(0, 12, 0, 8) };
        boxes.Children.Add(_lists);
        boxes.Children.Add(_asn);
        boxes.Children.Add(_geo);
        panel.Children.Add(boxes);
        var download = _download = Button("Scarica tutto", () => _ = DownloadAsync(), accent: true);
        download.Margin = new Thickness(0);
        download.IsEnabled = !_downloadStarted;
        var skip = Button("Salta per ora", () => Go(_step + 1));
        panel.Children.Add(Inline(download, skip));
        _downloadState.Margin = new Thickness(0, 10, 0, 0);
        (_downloadState.Parent as Panel)?.Children.Remove(_downloadState);
        panel.Children.Add(_downloadState);
        (_progress.Parent as Panel)?.Children.Remove(_progress);
        panel.Children.Add(_progress);
        return panel;
    }

    /// <summary>Avvia i download scelti; proseguono in sottofondo anche chiudendo la guida.</summary>
    private async Task DownloadAsync()
    {
        if (_downloadStarted) return;
        _downloadStarted = true;
        if (_download is not null) _download.IsEnabled = false;
        var started = new List<string>();
        if (_lists.IsChecked == true)
        {
            var response = await _model.SendAsync(new IpcRequest(IpcRequestKind.UpdateBlacklists, null, null));
            started.Add(response is { Ok: true } ? "blacklist" : "blacklist (non partita: " + (response?.Error ?? "il servizio non risponde") + ")");
        }
        if (_asn.IsChecked == true)
        {
            if (!AsnStore.Enabled) AsnStore.Enabled = true;
            _ = AsnStore.UpdateAsync();
            started.Add("database ASN");
        }
        if (_geo.IsChecked == true)
        {
            if (!GeoStore.Enabled) GeoStore.Enabled = true;
            _ = GeoStore.UpdateAsync();
            started.Add("database geografico");
        }
        _downloadState.Text = started.Count == 0
            ? "Niente da scaricare: nessuna spunta."
            : $"Download avviato: {string.Join(", ", started)}. Puoi andare avanti o chiudere la guida: il download continua in sottofondo " +
              "(si ferma solo se esci del tutto dall'app dal menu dell'icona). Lo stato resta in Impostazioni › Liste e database.";
        if (started.Count == 0) return;
        _progress.Start(_lists.IsChecked == true, _asn.IsChecked == true, _geo.IsChecked == true);
    }

    /// <summary>Passo 3: quali sezioni principali mostrare. Tutte accese all'inizio; ogni cambio vale subito.</summary>
    private StackPanel Sections()
    {
        var panel = (StackPanel)Text("Cosa vuoi vedere nell'app?",
            "Scegli le sezioni che ti interessano. Quelle spente non compaiono nella barra in alto. " +
            "Puoi cambiare idea in ogni momento da Impostazioni › Generale.");
        var picker = SectionPicker.Build(_settings, columns: 2, () => (Owner as MainWindow)?.ApplyHiddenSections());
        ((FrameworkElement)picker).Margin = new Thickness(0, 14, 0, 0);
        panel.Children.Add(picker);
        return panel;
    }

    private StackPanel Pin()
    {
        var panel = (StackPanel)Text("Un PIN per la dashboard (facoltativo)",
            "Se altre persone usano questo PC, puoi chiedere un PIN all'apertura della dashboard. Il monitoraggio continua comunque, anche con la dashboard chiusa. " +
            "Si cambia o si toglie in Impostazioni › PIN.");
        var set = Button(_settings.Pin is null ? "Imposta un PIN…" : "PIN già impostato", () => PinWindow.SetNew(_settings, this));
        set.Margin = new Thickness(0, 12, 0, 0);
        set.HorizontalAlignment = HorizontalAlignment.Left;
        set.IsEnabled = _settings.Pin is null;
        panel.Children.Add(set);
        var again = Caption("Questa guida si riapre quando vuoi da Impostazioni › Guida e glossario, insieme al significato dei termini tecnici.", wrap: true);
        again.Margin = new Thickness(0, 16, 0, 0);
        panel.Children.Add(again);
        return panel;
    }

    private void Finish()
    {
        MarkDone();
        Close();
    }

    private void MarkDone()
    {
        if (_settings.FirstRunDone) return;
        _settings.FirstRunDone = true;
        _settings.Save();
    }
}
