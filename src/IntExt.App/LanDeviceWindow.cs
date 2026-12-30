using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using IntExt.Core.Lan;
using static IntExt.App.UiParts;

namespace IntExt.App;

/// <summary>
/// Scheda di un dispositivo della rete di casa (doppio clic nella pagina Rete di casa): tutto ciò che l'app sa
/// (indirizzi, produttore, come si è presentato in rete, avvistamenti) e i dati dell'utente modificabili:
/// nome, tipo, proprietario, note, "conosciuto". Stile "Costellazione": niente riquadri, titolo e icona luminosi, linee sottili.
/// </summary>
public sealed class LanDeviceWindow : Window
{
    private readonly LanMonitor _monitor;
    private readonly LanDevice _device;
    private readonly TextBox _name = new() { MinWidth = 260 };
    private readonly ComboBox _category = new() { MinWidth = 260 };
    private readonly TextBox _owner = new() { MinWidth = 260 };
    private readonly TextBox _notes = new() { MinHeight = 64, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly CheckBox _known = new() { Content = L.T("lan-device.known-its-mine-or-i-know"), Margin = new Thickness(0, 10, 0, 0) };

    public LanDeviceWindow(Window owner, LanMonitor monitor, LanDevice device, Action<string> showConnections)
    {
        _monitor = monitor;
        _device = device;
        Owner = owner;
        Icon = owner.Icon;
        var vendor = LanMonitor.VendorOf(device);
        var display = LanDeviceBook.DisplayName(device, vendor);
        Title = L.T("lan-device.device-details", display);
        SetResourceReference(BackgroundProperty, "AppPageBrush");
        Width = 820;
        Height = 716; // con tutti i campi pieni a 700 il contenuto scorreva per 5 pixel (misurato nella build di prova)
        MinWidth = 600;
        MinHeight = 480;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        var guess = LanMonitor.GuessOf(device);
        var auto = DeviceClassifier.Classify(device, vendor);
        var online = monitor.Book.IsOnline(device, DateTimeOffset.Now);
        var profile = device.Profile;

        // ---- Testata: icona luminosa, nome, tipo e modello ----
        var accent = ThemeManager.ColorOf(Metric.Download);
        var icon = new TextBlock
        {
            Text = DeviceGlyphs.Of(guess.Category), FontSize = 40, VerticalAlignment = VerticalAlignment.Center,
            Foreground = new SolidColorBrush(accent), Margin = new Thickness(0, 0, 18, 0),
            Effect = new DropShadowEffect { Color = accent, BlurRadius = 22, ShadowDepth = 0, Opacity = 0.8 },
        };
        icon.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
        var title = new TextBlock { Text = display, FontSize = 24, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        var subtitle = Caption(string.Join(" · ", new[]
        {
            DeviceClassifier.Label(guess.Category), profile?.ModelText, online ? L.T("lan-device.online") : L.T("lan-device.not-seen-now"),
            device.IsSelf ? L.T("lan-device.this-pc") : device.IsGateway ? L.T("lan-device.network-router") : null,
        }.Where(s => !string.IsNullOrEmpty(s))));
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(title);
        titles.Children.Add(subtitle);
        AddGlow(title);
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 18) };
        DockPanel.SetDock(icon, Dock.Left);
        head.Children.Add(icon);
        head.Children.Add(titles);

        // ---- Colonna sinistra: identità e avvistamenti ----
        var identity = Facts(
            ("IP", device.HasIpv4 ? device.Ip : L.T("lan-device.no-ipv4-seen-on-ipv6-only")),
            ("IPv6", device.Ipv6.Count == 0 ? null : string.Join("\n", device.Ipv6)),
            ("MAC", device.Mac + (device.RandomMac ? L.T("lan-device.random-private") : "")),
            (L.T("lan-device.previous-macs"), device.PreviousMacs.Count == 0 ? null : string.Join("\n", device.PreviousMacs)),
            (L.T("lan-device.adapter-manufacturer"), vendor ?? (device.RandomMac ? L.T("lan-device.cant-be-worked-out-from-random") : L.T("lan-device.not-in-ieee-registry"))),
            (L.T("lan-device.name-given"), device.HostName ?? L.T("lan-device.none-no-reply-to-netbios-or")),
            (L.T("lan-device.network"), monitor.Book.NetworkState(device.Network)?.Description),
            (L.T("lan-device.first-seen"), device.FirstSeen.ToLocalTime().ToString("dd/MM/yyyy HH:mm")),
            (L.T("lan-device.last-seen"), online ? L.T("lan-device.now") : device.LastSeen.ToLocalTime().ToString("dd/MM/yyyy HH:mm")));

        // ---- Colonna destra: come si presenta ----
        var presents = profile is null || profile.IsEmpty
            ? (FrameworkElement)Note(L.T("lan-device.it-hasnt-introduced-itself-on-network"))
            : Facts(
                (L.T("lan-device.calls-itself"), profile.FriendlyName),
                (L.T("lan-device.manufacturer"), profile.Manufacturer),
                (L.T("lan-device.model"), profile.ModelText is { } m && m != profile.Manufacturer ? m : null),
                (L.T("lan-device.services-announced"), profile.Services.Count == 0 ? null : string.Join("\n", profile.Services.Select(s => $"{ServiceNames.Service(s)}  ({s})"))),
                ("UPnP", profile.UpnpTypes.Count == 0 ? null : string.Join("\n", profile.UpnpTypes.Select(ServiceNames.UpnpType).Distinct())),
                (L.T("lan-device.system-ssdp"), profile.Server),
                (L.T("lan-device.last-reply"), profile.SeenAt?.ToLocalTime().ToString("dd/MM/yyyy HH:mm")));
        var reason = Note(L.T("lan-device.type-detected", DeviceClassifier.Label(auto.Category), auto.Reason, device.UserCategory is { } chosen && chosen != auto.Category ? L.T("lan-device.you-chose", DeviceClassifier.Label(chosen)) : ""));

        var columns = new Grid();
        columns.ColumnDefinitions.Add(new ColumnDefinition());
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1) });
        columns.ColumnDefinitions.Add(new ColumnDefinition());
        columns.Children.Add(At(Section(L.T("lan-device.identity"), identity), 0, 0));
        var divider = new Border { Margin = new Thickness(0, 4, 0, 4) };
        divider.SetResourceReference(Border.BackgroundProperty, "AppHairlineVBrush");
        columns.Children.Add(At(divider, 0, 1));
        var right = new StackPanel();
        right.Children.Add(presents);
        right.Children.Add(reason);
        columns.Children.Add(At(Section(L.T("lan-device.how-it-introduces-itself-on-network"), right, left: 24), 0, 2));

        // ---- Dati dell'utente ----
        _name.Text = device.Name ?? "";
        _category.Items.Add(new ComboBoxItem { Content = L.T("lan-device.automatic", DeviceClassifier.Label(auto.Category)), Tag = null });
        foreach (var c in DeviceClassifier.All.Where(c => c != DeviceCategory.Unknown))
            _category.Items.Add(new ComboBoxItem { Content = DeviceClassifier.Label(c), Tag = c });
        _category.SelectedItem = _category.Items.OfType<ComboBoxItem>().FirstOrDefault(i => Equals(i.Tag, device.UserCategory)) ?? _category.Items[0];
        _owner.Text = device.Owner ?? "";
        _notes.Text = device.Notes ?? "";
        _known.IsChecked = device.Known || device.IsSelf;
        _known.IsEnabled = !device.IsSelf;

        var form = new Grid();
        form.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        form.ColumnDefinitions.Add(new ColumnDefinition());
        form.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
        form.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        form.ColumnDefinitions.Add(new ColumnDefinition());
        for (var i = 0; i < 3; i++) form.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Field(form, 0, 0, L.T("lan-device.name"), _name, L.T("lan-device.empty-one-detected", LanDeviceBook.DisplayName(new LanDevice
        {
            Mac = device.Mac, Ip = device.Ip, HostName = device.HostName, Profile = device.Profile, IsSelf = device.IsSelf, IsGateway = device.IsGateway,
        }, vendor)));
        Field(form, 0, 3, L.T("lan-device.type"), _category, L.T("lan-device.change-icon-and-category-if-app"));
        Field(form, 1, 0, L.T("lan-device.owner"), _owner, L.T("lan-device.whose-it-is-optional"));
        var notesLabel = Label("Note");
        notesLabel.VerticalAlignment = VerticalAlignment.Top;
        notesLabel.Margin = new Thickness(0, 16, 14, 0);
        form.Children.Add(At(notesLabel, 2, 0));
        _notes.Margin = new Thickness(0, 10, 0, 0);
        Grid.SetColumnSpan(_notes, 4);
        form.Children.Add(At(_notes, 2, 1));
        var yours = new StackPanel();
        yours.Children.Add(form);
        yours.Children.Add(_known);

        // ---- Pulsanti ----
        var save = new Button { Content = L.T("lan-device.save"), IsDefault = true, Padding = new Thickness(18, 5, 18, 5) };
        save.SetResourceReference(StyleProperty, "AccentButtonStyle");
        save.Click += (_, _) => Save();
        var cancel = new Button { Content = L.T("lan-device.close"), IsCancel = true, Padding = new Thickness(18, 5, 18, 5), Margin = new Thickness(8, 0, 0, 0) };
        var buttons = new DockPanel { Margin = new Thickness(0, 18, 0, 0) };
        var actions = new StackPanel { Orientation = Orientation.Horizontal };
        actions.Children.Add(UiParts.Button(L.T("lan-device.copy-ip"), () => Copy(device.Ip)));
        actions.Children.Add(UiParts.Button(L.T("lan-device.copy-mac"), () => Copy(device.Mac)));
        if (!device.IsSelf)
            actions.Children.Add(UiParts.Button(L.T("lan-device.this-pcs-connections-to-device"), () => { showConnections(device.Ip); Close(); }));
        ((Button)actions.Children[0]).Margin = new Thickness(0);
        var ok = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        ok.Children.Add(save);
        ok.Children.Add(cancel);
        DockPanel.SetDock(ok, Dock.Right);
        buttons.Children.Add(ok);
        buttons.Children.Add(actions);

        var body = new StackPanel();
        body.Children.Add(columns);
        body.Children.Add(Section(L.T("lan-device.your-details"), yours, top: 22));
        var scroll = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };

        var root = new DockPanel { Margin = new Thickness(26, 22, 26, 20) };
        DockPanel.SetDock(head, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(head);
        root.Children.Add(buttons);
        root.Children.Add(scroll);
        Content = root;
        Loaded += (_, _) => Keyboard.Focus(_name);
    }

    private void Save()
    {
        var category = (_category.SelectedItem as ComboBoxItem)?.Tag as DeviceCategory?;
        LanDeviceBook.Edit(_device, _name.Text, category, _owner.Text, _notes.Text, _known.IsChecked == true);
        _monitor.Changed();
        DialogResult = true;
    }

    private static void Copy(string text)
    {
        try { Clipboard.SetText(text); }
        catch (System.Runtime.InteropServices.COMException) { } // appunti occupati da un altro programma
    }

    /// <summary>Sezione senza riquadro: titolo con il punto luminoso e il contenuto sotto.</summary>
    private static StackPanel Section(string title, UIElement content, double left = 0, double top = 0)
    {
        var panel = new StackPanel { Margin = new Thickness(left, top, 0, 0) };
        var header = Header(title);
        header.Margin = new Thickness(0, 0, 0, 10);
        panel.Children.Add(header);
        panel.Children.Add(content);
        return panel;
    }

    /// <summary>Coppie etichetta/valore su due colonne; le voci senza valore non compaiono.</summary>
    private static Grid Facts(params (string Label, string? Value)[] facts)
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 16, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        var row = 0;
        foreach (var (label, value) in facts)
        {
            if (string.IsNullOrWhiteSpace(value)) continue;
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var l = Caption(label);
            l.Margin = new Thickness(0, 3, 14, 3);
            l.VerticalAlignment = VerticalAlignment.Top;
            grid.Children.Add(At(l, row, 0));
            var v = new TextBox
            {
                Text = value, IsReadOnly = true, BorderThickness = new Thickness(0), Background = Brushes.Transparent,
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 3), Padding = new Thickness(0),
            };
            v.SetResourceReference(ForegroundProperty, "TextFillColorPrimaryBrush");
            grid.Children.Add(At(v, row, 1));
            row++;
        }
        return grid;
    }

    private static TextBlock Note(string text)
    {
        var t = Caption(text, wrap: true);
        t.Margin = new Thickness(0, 10, 16, 0);
        return t;
    }

    /// <summary>
    /// Etichetta di un campo di «I tuoi dati», nello stesso stile di quelle di «Identità» e «Come si presenta in rete»:
    /// nella stessa finestra c'erano etichette grigie sopra e in grassetto sotto (revisione della 1.3.0).
    /// </summary>
    private static TextBlock Label(string text)
    {
        var label = Caption(text);
        label.VerticalAlignment = VerticalAlignment.Center;
        label.Margin = new Thickness(0, 10, 14, 0);
        return label;
    }

    private static void Field(Grid form, int row, int column, string label, Control input, string hint)
    {
        form.Children.Add(At(Label(label), row, column));
        input.Margin = new Thickness(0, 10, 0, 0);
        input.ToolTip = hint;
        form.Children.Add(At(input, row, column + 1));
    }
}
