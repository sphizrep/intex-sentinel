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
    private readonly CheckBox _lists = new() { Content = L.T("first-run.public-blacklists-5-lists-few-mb"), IsChecked = true, Margin = new Thickness(0, 4, 0, 4) };
    private readonly CheckBox _asn = new() { Content = L.T("first-run.asn-database-for-network-names-in"), IsChecked = true, Margin = new Thickness(0, 4, 0, 4) };
    private readonly CheckBox _geo = new() { Content = L.T("first-run.geographic-database-for-connection-map-about"), IsChecked = true, Margin = new Thickness(0, 4, 0, 4) };
    private readonly TextBlock _downloadState = Caption("", wrap: true);
    private readonly DownloadProgress _progress; // una barra per lista e per database (1.1.3); la stessa di Impostazioni › Liste e database
    private Button? _download;
    private int _step;
    private bool _downloadStarted;

    private static readonly string[] StepNames = [L.T("first-run.what-it-does"), L.T("first-run.lists-and-databases"), L.T("first-run.what-you-want-to-see"), L.T("first-run.alert-or-block"), "PIN"];

    public FirstRunWindow(Window owner, DashboardModel model, UiSettings settings)
    {
        _model = model;
        _settings = settings;
        _progress = new DownloadProgress(model) { Margin = new Thickness(0, 8, 0, 0) };
        Closed += (_, _) => _progress.Detach();
        Owner = owner;
        Icon = owner.Icon;
        Title = L.T("first-run.welcome-to-intex-sentinel");
        Width = 680;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "AppPageBrush");

        _back = Button(L.T("first-run.back"), () => Go(_step - 1));
        _next = Button(L.T("first-run.next"), () => Go(_step + 1), accent: true);
        _next.MinWidth = 110;
        var skipAll = Button(L.T("first-run.close-guide"), Finish);
        skipAll.ToolTip = L.T("first-run.guide-wont-open-again-by-itself");
        var buttons = new DockPanel { Margin = new Thickness(0, 22, 0, 0), LastChildFill = false };
        DockPanel.SetDock(skipAll, Dock.Left);
        buttons.Children.Add(skipAll);
        DockPanel.SetDock(_next, Dock.Right);
        DockPanel.SetDock(_back, Dock.Right);
        buttons.Children.Add(_next);
        buttons.Children.Add(_back);

        var root = new StackPanel { Margin = new Thickness(28, 22, 28, 22) };
        root.Children.Add(Title(L.T("first-run.welcome-to-intex-sentinel")));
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
        _next.Content = _step == StepNames.Length - 1 ? L.T("first-run.finish") : L.T("first-run.next");
        _page.Content = _step switch
        {
            0 => Text(L.T("first-run.see-who-your-pc-is-talking"),
                L.T("first-run.intex-sentinel-shows-you-at-any")),
            1 => Downloads(),
            2 => Sections(),
            3 => Text(L.T("first-run.alert-or-block"),
                L.T("first-run.when-program-contacts-blacklisted-destination-you")),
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
        var panel = (StackPanel)Text(L.T("first-run.download-lists-to-be-protected"),
            L.T("first-run.without-lists-app-cant-recognise-dangerous"));
        var boxes = new StackPanel { Margin = new Thickness(0, 12, 0, 8) };
        boxes.Children.Add(_lists);
        boxes.Children.Add(_asn);
        boxes.Children.Add(_geo);
        panel.Children.Add(boxes);
        var download = _download = Button(L.T("first-run.download-everything"), () => _ = DownloadAsync(), accent: true);
        download.Margin = new Thickness(0);
        download.IsEnabled = !_downloadStarted;
        var skip = Button(L.T("first-run.skip-for-now"), () => Go(_step + 1));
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
            started.Add(response is { Ok: true } ? "blacklist" : L.T("first-run.blacklists-not-started", response?.Error ?? L.T("first-run.service-isnt-responding")));
        }
        if (_asn.IsChecked == true)
        {
            if (!AsnStore.Enabled) AsnStore.Enabled = true;
            _ = AsnStore.UpdateAsync();
            started.Add(L.T("first-run.asn-database"));
        }
        if (_geo.IsChecked == true)
        {
            if (!GeoStore.Enabled) GeoStore.Enabled = true;
            _ = GeoStore.UpdateAsync();
            started.Add(L.T("first-run.geographic-database"));
        }
        _downloadState.Text = started.Count == 0
            ? L.T("first-run.nothing-to-download-nothing-is-ticked")
            : L.T("first-run.download-started-you-can-carry-on", string.Join(", ", started));
        if (started.Count == 0) return;
        _progress.Start(_lists.IsChecked == true, _asn.IsChecked == true, _geo.IsChecked == true);
    }

    /// <summary>Passo 3: quali sezioni principali mostrare. Tutte accese all'inizio; ogni cambio vale subito.</summary>
    private StackPanel Sections()
    {
        var panel = (StackPanel)Text(L.T("first-run.what-do-you-want-to-see"),
            L.T("first-run.choose-sections-youre-interested-in-ones"));
        var picker = SectionPicker.Build(_settings, columns: 2, () => (Owner as MainWindow)?.ApplyHiddenSections());
        ((FrameworkElement)picker).Margin = new Thickness(0, 14, 0, 0);
        panel.Children.Add(picker);
        return panel;
    }

    private StackPanel Pin()
    {
        var panel = (StackPanel)Text(L.T("first-run.pin-for-dashboard-optional"),
            L.T("first-run.if-other-people-use-this-pc"));
        var set = Button(_settings.Pin is null ? L.T("first-run.set-pin") : L.T("first-run.pin-already-set"), () => PinWindow.SetNew(_settings, this));
        set.Margin = new Thickness(0, 12, 0, 0);
        set.HorizontalAlignment = HorizontalAlignment.Left;
        set.IsEnabled = _settings.Pin is null;
        panel.Children.Add(set);
        var again = Caption(L.T("first-run.you-can-reopen-this-guide-whenever"), wrap: true);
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
