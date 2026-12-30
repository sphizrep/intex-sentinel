using IntExt.Core.Ipc;
using Microsoft.Toolkit.Uwp.Notifications;

namespace IntExt.App;

/// <summary>
/// Notifiche di Windows per gli alert, con i pulsanti Blocca e Consenti.
/// Ogni alert in attesa viene notificato una volta per sessione dell'app.
/// </summary>
public sealed class AlertNotifier : IDisposable
{
    private const string ActionKey = "action";
    private const string AddressKey = "address";
    private const string NetworkKey = "network";
    private const string MacKey = "mac";
    private const string EventKey = "event";
    private const string PathKey = "path";
    private const string VersionKey = "version";
    private readonly HashSet<long> _shown = new();
    private readonly Action<IpcRequestKind, string> _onDecision;
    private readonly Action _onOpen;

    public AlertNotifier(Action<IpcRequestKind, string> onDecision, Action onOpen)
    {
        _onDecision = onDecision;
        _onOpen = onOpen;
        ToastNotificationManagerCompat.OnActivated += OnActivated;
    }

    /// <summary>I blocchi automatici si notificano solo se recenti: all'avvio dell'app non ricompaiono quelli di ieri.</summary>
    private static readonly TimeSpan AutomaticNoticeWindow = TimeSpan.FromMinutes(10);

    /// <param name="ineffective">Vero se i blocchi non hanno effetto sul PC: i blocchi automatici lo dicono nel titolo.</param>
    public void Show(IEnumerable<AlertDto> alerts, bool ineffective = false)
    {
        foreach (var a in alerts)
        {
            var automatic = a.Status == VettedStatus.Blocked && a.Kind is AlertKind.AutoBlocked or AlertKind.PreventiveBlocked;
            if (a.Status != VettedStatus.Pending && !automatic) continue;
            if (automatic && DateTimeOffset.Now - a.Time > AutomaticNoticeWindow) continue;
            if (!_shown.Add(a.Id)) continue;
            var port = a.RemotePort > 0 ? $":{a.RemotePort}" : "";
            var destination = a.Host is null ? $"{a.RemoteAddress}{port}" : $"{a.Host} ({a.RemoteAddress}{port})";
            var lists = L.T("alert-notifier.reported-by", string.Join(", ", a.Blacklists), a.Domain is { } d && d != a.Host ? L.T("alert-notifier.domain", d) : "");
            AlertLog.Add(IntExt.Core.Alerts.AlertCategory.Blacklist,
                automatic ? (a.Kind == AlertKind.PreventiveBlocked ? L.T("alert-notifier.blocked-in-advance") : L.T("alert-notifier.blocked-automatically")) : L.T("alert-notifier.to-review"),
                $"{a.ProcessName} → {destination} · {lists}", key: $"alert-{a.Id}", address: a.RemoteAddress, time: a.Time);
            if (automatic)
            {
                var toast = new ToastContentBuilder()
                    .AddArgument(ActionKey, "open")
                    .AddText(ineffective
                        ? L.T("alert-notifier.automatic-blocking-is-not-working-firewall")
                        : a.Kind == AlertKind.PreventiveBlocked ? L.T("alert-notifier.destination-blocked-in-advance") : L.T("alert-notifier.destination-blocked-automatically"))
                    .AddText($"{a.ProcessName} → {destination}")
                    .AddAttributionText(lists)
                    .AddButton(new ToastButton().SetContent(L.T("alert-notifier.allow"))
                        .AddArgument(ActionKey, "allow").AddArgument(AddressKey, a.RemoteAddress));
                if (a.BlockedUntil is { } until)
                    toast.AddText(L.T("alert-notifier.block-expires-on-unless-you-make", until.LocalDateTime))
                        .AddButton(new ToastButton().SetContent(L.T("alert-notifier.make-permanent"))
                            .AddArgument(ActionKey, "block").AddArgument(AddressKey, a.RemoteAddress));
                toast.AddButton(new ToastButton().SetContent(L.T("alert-notifier.view")).AddArgument(ActionKey, "open"))
                    .Show(t => t.Tag = $"alert-{a.Id}");
                continue;
            }
            new ToastContentBuilder()
                .AddArgument(ActionKey, "open")
                .AddText(a.Kind == AlertKind.Retroactive
                    ? L.T("alert-notifier.contacted-in-past-now-reported-last", a.LastContact?.LocalDateTime)
                    : L.T("alert-notifier.connection-to-reported-address"))
                .AddText($"{a.ProcessName} → {destination}" + (NotBlockedText.Of(a.NotBlocked) is { } reason ? $"\n{reason}" : ""))
                .AddAttributionText(lists)
                .AddButton(new ToastButton().SetContent(L.T("alert-notifier.block"))
                    .AddArgument(ActionKey, "block").AddArgument(AddressKey, a.RemoteAddress))
                .AddButton(new ToastButton().SetContent(L.T("alert-notifier.allow"))
                    .AddArgument(ActionKey, "allow").AddArgument(AddressKey, a.RemoteAddress))
                .SetToastScenario(ToastScenario.Reminder) // resta visibile finché non si sceglie
                .Show(t => t.Tag = $"alert-{a.Id}");
        }
    }

    /// <summary>I programmi nuovi o modificati si notificano solo se recenti: all'avvio dell'app non ricompaiono quelli di ieri.</summary>
    private static readonly TimeSpan ProgramNoticeWindow = TimeSpan.FromHours(12);

    /// <summary>
    /// Programmi nuovi in rete (1.1.0): ogni avviso entra nel centro avvisi; quelli in attesa e recenti diventano una notifica
    /// con Blocca, Va bene e Verifica su VirusTotal. Ignorarla non blocca nulla: il programma continua a funzionare.
    /// </summary>
    public void ShowPrograms(IEnumerable<IntExt.Core.Programs.ProgramAlertDto> alerts)
    {
        foreach (var a in alerts.OrderBy(a => a.Id))
        {
            if (!_journaledPrograms.Add((a.Id, a.Status))) continue; // già visto in questa sessione con lo stesso stato
            var destination = a.Destination is null ? "" : a.Host is { } h ? $" → {h} ({a.Destination})" : $" → {a.Destination}";
            var signature = a.Signature?.Text ?? L.T("alert-notifier.signature-not-read");
            var change = a.Change is { } c ? $" · {c}" : "";
            AlertLog.Add(IntExt.Core.Alerts.AlertCategory.NewProgram, a.Title, $"{a.Name}{destination} · {signature}{change}",
                key: $"prog-{a.Id}", program: a.Path, time: a.Time);
            if (a.Status != IntExt.Core.Programs.ProgramDecision.Pending || DateTimeOffset.Now - a.Time > ProgramNoticeWindow) continue;
            if (!_shownPrograms.Add(a.Id)) continue;
            var suspicious = a.Signature is { } sig && (sig.IsSuspicious || sig.State == IntExt.Core.Programs.SignatureState.Unsigned);
            new ToastContentBuilder()
                .AddArgument(ActionKey, "programs")
                .AddText(a.Kind == IntExt.Core.Programs.ProgramAlertKind.New
                    ? (suspicious ? L.T("alert-notifier.new-program-on-network-not-signed") : L.T("alert-notifier.new-program-on-network"))
                    : L.T("alert-notifier.known-program-has-changed"))
                .AddText($"{a.Name}{destination}")
                .AddAttributionText(signature + change)
                .AddButton(new ToastButton().SetContent(L.T("alert-notifier.block-2")).AddArgument(ActionKey, "progblock").AddArgument(PathKey, a.Path))
                .AddButton(new ToastButton().SetContent(L.T("alert-notifier.its-fine")).AddArgument(ActionKey, "progok").AddArgument(PathKey, a.Path))
                .AddButton(new ToastButton().SetContent(L.T("alert-notifier.check-on-virustotal")).AddArgument(ActionKey, "progvt").AddArgument(PathKey, a.Path))
                .Show(t => t.Tag = $"prog-{a.Id}");
        }
    }

    /// <summary>Un cambio del PIN delle conferme si notifica anche se è successo ad app chiusa, ma non dopo giorni.</summary>
    private static readonly TimeSpan KeyNoticeWindow = TimeSpan.FromDays(7);
    private long _shownKeyChange;

    /// <summary>
    /// La chiave del PIN di Windows che conferma le azioni delicate è stata sostituita. È normale dopo un PIN reimpostato;
    /// altrimenti va guardato, perché da quel momento vale la chiave nuova. Una notifica sola per ogni cambio.
    /// </summary>
    public void ShowConfirmationKey(DateTimeOffset? changedAt)
    {
        if (changedAt is not { } time || DateTimeOffset.Now - time > KeyNoticeWindow) return;
        var id = time.ToUnixTimeSeconds();
        if (_shownKeyChange == id) return;
        _shownKeyChange = id;
        var key = $"confirm-key-{id}";
        if (AlertLog.Shared.Entries.Any(e => e.Key == key)) return; // già notificato prima di un riavvio dell'app
        var title = L.T("alert-notifier.confirmation-pin-changed");
        var text = L.T("alert-notifier.windows-pin-that-confirms-sensitive-actions");
        AlertLog.Add(IntExt.Core.Alerts.AlertCategory.Confirmation, title, text, key: key, time: time);
        new ToastContentBuilder()
            .AddArgument(ActionKey, "actions")
            .AddText(title)
            .AddText(text)
            .AddAttributionText(L.T("alert-notifier.confirmation-sensitive-actions"))
            .AddButton(new ToastButton().SetContent(L.T("alert-notifier.view")).AddArgument(ActionKey, "actions"))
            .Show(t => t.Tag = "confirm-key");
    }

    /// <summary>Clic sull'avviso del PIN delle conferme.</summary>
    public Action? OnOpenActions { get; set; }

    /// <summary>
    /// Versione nuova trovata all'avvio. Resta a schermo finché non si sceglie; «Aggiorna…» apre la finestra degli
    /// aggiornamenti, che scarica solo dopo un altro clic. «Più tardi» non ricorda nulla: l'avviso torna al controllo dopo.
    /// </summary>
    public void ShowUpdate(IntExt.Core.Updates.ReleaseInfo release, Version current)
    {
        new ToastContentBuilder()
            .AddArgument(ActionKey, "update")
            .AddText(L.T("alert-notifier.intex-sentinel-is-out", release.Version))
            .AddText(L.T("alert-notifier.you-have-nothing-is-downloaded-until", current))
            .AddAttributionText(L.T("alert-notifier.updates"))
            .AddButton(new ToastButton().SetContent(L.T("alert-notifier.update")).AddArgument(ActionKey, "update"))
            .AddButton(new ToastButtonDismiss(L.T("alert-notifier.later")))
            .AddButton(new ToastButton().SetContent(L.T("alert-notifier.skip-this-version"))
                .AddArgument(ActionKey, "updateskip").AddArgument(VersionKey, release.Version.ToString()))
            .SetToastScenario(ToastScenario.Reminder)
            .Show(t => t.Tag = "update");
    }

    /// <summary>Clic sull'avviso di una versione nuova, o su «Aggiorna…».</summary>
    public Action? OnOpenUpdate { get; set; }

    /// <summary>«Salta questa versione»: il numero della versione.</summary>
    public Action<string>? OnSkipUpdate { get; set; }

    private readonly HashSet<long> _shownPrograms = new();
    private readonly HashSet<(long, IntExt.Core.Programs.ProgramDecision)> _journaledPrograms = new();

    /// <summary>Clic su un avviso dei programmi nuovi in rete.</summary>
    public Action? OnOpenPrograms { get; set; }

    /// <summary>Pulsanti degli avvisi dei programmi: azione («progblock», «progok», «progvt») e percorso del programma.</summary>
    public Action<string, string>? OnProgramAction { get; set; }

    /// <summary>Avviso di traffico oltre soglia: solo informativo, clic = apre la pagina Gestione rete.</summary>
    public static void ShowTraffic(IntExt.Core.Traffic.ThresholdAlert alert)
    {
        AlertLog.Add(IntExt.Core.Alerts.AlertCategory.Traffic, alert.Title, alert.Text);
        new ToastContentBuilder()
            .AddArgument(ActionKey, "network")
            .AddText(alert.Title)
            .AddText(alert.Text)
            .AddAttributionText(alert.Rule.Describe())
            .Show();
    }

    /// <summary>Avviso di un sensore oltre soglia: solo informativo, clic = apre la pagina Sensori.</summary>
    public static void ShowSensor(IntExt.Core.Sensors.SensorAlert alert)
    {
        AlertLog.Add(IntExt.Core.Alerts.AlertCategory.Sensor, alert.Title, alert.Text);
        new ToastContentBuilder()
            .AddArgument(ActionKey, "sensors")
            .AddText(alert.Title)
            .AddText(alert.Text)
            .AddAttributionText(alert.Rule.Describe())
            .Show();
    }

    /// <summary>Avviso di una quota di traffico (80%, superamento, blocco o sblocco): clic = apre Rete · Regole e quote.</summary>
    public static void ShowQuota(IntExt.Core.NetControl.QuotaEventDto e)
    {
        AlertLog.Add(IntExt.Core.Alerts.AlertCategory.Quota, e.Title, e.Text, key: $"quota-{e.Id}", time: e.Time);
        new ToastContentBuilder()
            .AddArgument(ActionKey, "quotas")
            .AddText(e.Title)
            .AddText(e.Text)
            .AddAttributionText(e.Blocked ? L.T("alert-notifier.program-blocked-in-windows-firewall") : L.T("alert-notifier.data-limits"))
            .Show(t => t.Tag = $"quota-{e.Id}");
    }

    /// <summary>Chiamato quando l'utente fa clic su un avviso di quota.</summary>
    public Action? OnOpenQuotas { get; set; }

    /// <summary>Avviso sulla salute di un disco: solo informativo, clic = apre la pagina Sistema · Dischi.</summary>
    public static void ShowDisk(IntExt.Core.Disks.DiskHealthAlert alert)
    {
        AlertLog.Add(IntExt.Core.Alerts.AlertCategory.Disk, alert.Title, alert.Text);
        new ToastContentBuilder()
            .AddArgument(ActionKey, "disks")
            .AddText(alert.Title)
            .AddText(alert.Text)
            .AddAttributionText(L.T("alert-notifier.disk-health-smart"))
            .Show();
    }

    /// <summary>Dispositivo nuovo nella rete di casa: pulsanti "È mio" (lo segna come conosciuto) e "Vedi"; clic = apre Rete di casa.</summary>
    /// <param name="likelyName">Dispositivo conosciuto a cui somiglia (forse ha cambiato MAC): aggiunge il pulsante "È lui".</param>
    public static void ShowLanDevice(IntExt.Core.Lan.LanDevice device, string? vendor, string? likelyName = null)
    {
        var guess = IntExt.Core.Lan.LanDeviceBook.Guess(device, vendor);
        var what = device.Profile?.ModelText ?? vendor ?? (device.RandomMac ? L.T("alert-notifier.device-with-random-mac-phone-tablet") : L.T("alert-notifier.unknown-manufacturer"));
        if (guess.Category != IntExt.Core.Lan.DeviceCategory.Unknown) what = $"{IntExt.Core.Lan.DeviceClassifier.Label(guess.Category)} · {what}";
        var name = device.HostName ?? device.Profile?.FriendlyName;
        AlertLog.Add(IntExt.Core.Alerts.AlertCategory.HomeNetwork, L.T("alert-notifier.new-device-on-your-home-network"),
            $"{(likelyName is not null ? L.T("alert-notifier.it-looks-like-with-new-mac", likelyName) : name is not null ? $"{name} · {what}" : what)} ({device.Ip})",
            key: $"lan-{device.Mac}-{DateTimeOffset.Now:yyyyMMddHHmm}", address: device.Ip.ToString());
        var toast = new ToastContentBuilder()
            .AddArgument(ActionKey, "lan")
            .AddText(L.T("alert-notifier.new-device-on-your-home-network"))
            .AddText(likelyName is not null
                ? L.T("alert-notifier.it-looks-like-with-new-mac-2", likelyName, device.LikelyReason)
                : name is not null ? $"{name} · {what}" : what)
            .AddAttributionText($"{device.Ip} · {device.Mac}");
        if (likelyName is not null)
            toast.AddButton(new ToastButton().SetContent(L.T("alert-notifier.thats-one"))
                .AddArgument(ActionKey, "lanmerge").AddArgument(NetworkKey, device.Network).AddArgument(MacKey, device.Mac));
        toast.AddButton(new ToastButton().SetContent(likelyName is not null ? L.T("alert-notifier.another-one-mine") : L.T("alert-notifier.its-mine"))
                .AddArgument(ActionKey, "lanknown").AddArgument(NetworkKey, device.Network).AddArgument(MacKey, device.Mac))
            .AddButton(new ToastButton().SetContent(L.T("alert-notifier.view")).AddArgument(ActionKey, "lan"))
            .Show(t => t.Tag = "lan-" + device.Mac.Replace(":", "", StringComparison.Ordinal));
    }

    /// <summary>
    /// Avviso della sentinella della rete. Per gli avvisi di sicurezza (router, indirizzi contesi, DNS, DHCP) c'è
    /// "È normale" (non avvisa più per quella situazione); clic = apre Rete di casa · Sentinella.
    /// </summary>
    public static void ShowSentinel(IntExt.Core.Lan.SentinelEvent e)
    {
        AlertLog.Add(IntExt.Core.Alerts.AlertCategory.HomeNetwork, e.Title, e.Text, key: $"sentinel-{e.Id}", time: e.At);
        var toast = new ToastContentBuilder()
            .AddArgument(ActionKey, "sentinel")
            .AddText(e.Title)
            .AddText(e.Text)
            .AddAttributionText(L.T("alert-notifier.network-sentinel", e.Network is { } n ? " · " + n : ""));
        if (e.IsSecurity)
            toast.AddButton(new ToastButton().SetContent(L.T("alert-notifier.this-is-normal"))
                    .AddArgument(ActionKey, "sentinelok").AddArgument(EventKey, e.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)))
                .AddButton(new ToastButton().SetContent(L.T("alert-notifier.view")).AddArgument(ActionKey, "sentinel"));
        toast.Show(t => t.Tag = "sentinel-" + e.Id.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>Avviso del router: porta aperta verso Internet (con "È normale"), IP pubblico cambiato, linea caduta o tornata.</summary>
    public static void ShowRouter(IntExt.Core.NetOps.RouterEvent e)
    {
        AlertLog.Add(IntExt.Core.Alerts.AlertCategory.HomeNetwork, e.Title, e.Text, key: $"router-{e.Id}", time: e.At);
        var toast = new ToastContentBuilder()
            .AddArgument(ActionKey, "router")
            .AddText(e.Title)
            .AddText(e.Text)
            .AddAttributionText(L.T("alert-notifier.home-network-router"));
        if (e.Status == IntExt.Core.NetOps.RouterEventStatus.ToReview)
            toast.AddButton(new ToastButton().SetContent(L.T("alert-notifier.this-is-normal"))
                    .AddArgument(ActionKey, "routerok").AddArgument(EventKey, e.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)))
                .AddButton(new ToastButton().SetContent(L.T("alert-notifier.view")).AddArgument(ActionKey, "router"));
        toast.Show(t => t.Tag = "router-" + e.Id.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// Avviso del Wi-Fi: rete aperta («Ho capito», «Non avvisarmi per questa rete»), protezione declassata
    /// («È il mio nuovo access point», «Disconnetti»), segnale debole («Apri Wi-Fi», «Silenzia per oggi»), cambio di access point.
    /// </summary>
    public static void ShowWifi(IntExt.Core.Lan.WifiEvent e)
    {
        var id = e.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
        // Eventi che si ripetono (cambi di access point, segnale debole e tornato): nel centro avvisi diventano una riga sola.
        AlertLog.Add(IntExt.Core.Alerts.AlertCategory.Wifi, e.Title, e.Text, key: $"wifi-{e.Id}", time: e.At,
            group: e.Kind is IntExt.Core.Lan.WifiEventKind.ApChanged or IntExt.Core.Lan.WifiEventKind.WeakSignal or IntExt.Core.Lan.WifiEventKind.SignalBack
                ? $"wifi.{e.Kind}.{e.Ssid}" : null);
        var toast = new ToastContentBuilder()
            .AddArgument(ActionKey, "wifi")
            .AddText(e.Title)
            .AddText(e.Text)
            .AddAttributionText("Wi-Fi" + (e.Ssid is { } s ? " · " + s : ""));
        switch (e.Kind)
        {
            case IntExt.Core.Lan.WifiEventKind.OpenNetwork:
                toast.AddButton(new ToastButtonDismiss(L.T("alert-notifier.got-it")))
                    .AddButton(new ToastButton().SetContent(L.T("alert-notifier.dont-tell-me-about-this-network")).AddArgument(ActionKey, "wifiquiet").AddArgument(EventKey, id));
                break;
            case IntExt.Core.Lan.WifiEventKind.Downgrade:
                toast.AddButton(new ToastButton().SetContent(L.T("alert-notifier.its-my-new-access-point")).AddArgument(ActionKey, "wifiok").AddArgument(EventKey, id))
                    .AddButton(new ToastButton().SetContent(L.T("alert-notifier.disconnect")).AddArgument(ActionKey, "wifidisc"));
                break;
            case IntExt.Core.Lan.WifiEventKind.WeakSignal:
                toast.AddButton(new ToastButton().SetContent(L.T("alert-notifier.open-wi-fi")).AddArgument(ActionKey, "wifi"))
                    .AddButton(new ToastButton().SetContent(L.T("alert-notifier.mute-for-today")).AddArgument(ActionKey, "wifimute"));
                break;
        }
        toast.Show(t => t.Tag = "wifi-" + id);
    }

    /// <summary>Clic su un avviso del Wi-Fi.</summary>
    public Action? OnOpenWifi { get; set; }

    /// <summary>Pulsanti degli avvisi del Wi-Fi: azione («wifiquiet», «wifiok», «wifidisc», «wifimute») e numero dell'evento (0 se non serve).</summary>
    public Action<string, long>? OnWifiAction { get; set; }

    /// <summary>Clic su un avviso del router.</summary>
    public Action? OnOpenRouter { get; set; }

    /// <summary>"È normale" su un avviso del router: numero della voce dello storico.</summary>
    public Action<long>? OnRouterAccept { get; set; }

    /// <summary>Clic su un avviso della sentinella.</summary>
    public Action? OnOpenSentinel { get; set; }

    /// <summary>"È normale" su un avviso della sentinella: numero della voce del registro.</summary>
    public Action<long>? OnSentinelAccept { get; set; }

    /// <summary>Chiamato quando l'utente fa clic su un avviso della rete di casa.</summary>
    public Action? OnOpenLan { get; set; }

    /// <summary>"È mio" su un avviso della rete di casa: rete e MAC del dispositivo.</summary>
    public Action<string, string>? OnLanKnown { get; set; }

    /// <summary>"È lui" su un avviso della rete di casa: rete e MAC del dispositivo da unire a quello a cui somiglia.</summary>
    public Action<string, string>? OnLanMerge { get; set; }

    /// <summary>Chiamato quando l'utente fa clic su un avviso dei dischi.</summary>
    public Action? OnOpenDisks { get; set; }

    /// <summary>Chiamato quando l'utente fa clic su un avviso dei sensori.</summary>
    public Action? OnOpenSensors { get; set; }

    /// <summary>Chiamato quando l'utente fa clic su un avviso di traffico.</summary>
    public Action? OnOpenNetwork { get; set; }

    private void OnActivated(ToastNotificationActivatedEventArgsCompat e)
    {
        var args = ToastArguments.Parse(e.Argument);
        if (!args.TryGetValue(ActionKey, out var action)) return;
        switch (action)
        {
            case "block" when args.TryGetValue(AddressKey, out var ip):
                _onDecision(IpcRequestKind.Block, ip);
                break;
            case "allow" when args.TryGetValue(AddressKey, out var ip):
                _onDecision(IpcRequestKind.Allow, ip);
                break;
            case "lan" when OnOpenLan is not null:
                OnOpenLan();
                break;
            case "lanknown" when OnLanKnown is not null && args.TryGetValue(NetworkKey, out var network) && args.TryGetValue(MacKey, out var mac):
                OnLanKnown(network, mac);
                break;
            case "lanmerge" when OnLanMerge is not null && args.TryGetValue(NetworkKey, out var network2) && args.TryGetValue(MacKey, out var mac2):
                OnLanMerge(network2, mac2);
                break;
            case "sentinel" when OnOpenSentinel is not null:
                OnOpenSentinel();
                break;
            case "sentinelok" when OnSentinelAccept is not null && args.TryGetValue(EventKey, out var id) &&
                                   long.TryParse(id, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var eventId):
                OnSentinelAccept(eventId);
                break;
            case "router" when OnOpenRouter is not null:
                OnOpenRouter();
                break;
            case "routerok" when OnRouterAccept is not null && args.TryGetValue(EventKey, out var rid) &&
                                 long.TryParse(rid, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var routerId):
                OnRouterAccept(routerId);
                break;
            case "wifi" when OnOpenWifi is not null:
                OnOpenWifi();
                break;
            case "wifiquiet" or "wifiok" or "wifidisc" or "wifimute" when OnWifiAction is not null:
                OnWifiAction(action, args.TryGetValue(EventKey, out var wid) &&
                                     long.TryParse(wid, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var wifiId) ? wifiId : 0);
                break;
            case "update" when OnOpenUpdate is not null:
                OnOpenUpdate();
                break;
            case "updateskip" when OnSkipUpdate is not null && args.TryGetValue(VersionKey, out var version):
                OnSkipUpdate(version);
                break;
            case "actions" when OnOpenActions is not null:
                OnOpenActions();
                break;
            case "disks" when OnOpenDisks is not null:
                OnOpenDisks();
                break;
            case "sensors" when OnOpenSensors is not null:
                OnOpenSensors();
                break;
            case "quotas" when OnOpenQuotas is not null:
                OnOpenQuotas();
                break;
            case "programs" when OnOpenPrograms is not null:
                OnOpenPrograms();
                break;
            case "progblock" or "progok" or "progvt" when OnProgramAction is not null && args.TryGetValue(PathKey, out var programPath):
                OnProgramAction(action, programPath);
                break;
            case "network" when OnOpenNetwork is not null:
                OnOpenNetwork();
                break;
            default:
                _onOpen();
                break;
        }
    }

    public void Dispose()
    {
        ToastNotificationManagerCompat.OnActivated -= OnActivated;
    }
}
