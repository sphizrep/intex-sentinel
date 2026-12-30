using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using IntExt.Core;
using IntExt.Core.Sensors;

namespace IntExt.App;

/// <summary>Valore di un elemento della pagina personale: testo grande, riga di dettaglio, andamento e colore.</summary>
public sealed record PinValue(string Text, string Detail, IReadOnlyList<double>? Trend, Color Color);

/// <summary>Un elemento che si può mettere in "La mia pagina": da quale pagina viene, nome, scheda d'origine e lettura.</summary>
public sealed record PinSource(string Id, string From, string Name, string? Nav, Func<PinValue?> Read);

/// <summary>Unità di una linea di grafico: in un grafico stanno insieme solo linee con la stessa unità.</summary>
public enum SeriesUnit { Percent, Rate, Count, Temperature, Rpm, Watt }

/// <summary>Una linea che si può mettere in un grafico di La mia pagina.</summary>
public sealed record SeriesSource(string Id, string Name, SeriesUnit Unit, Color Color, string? Nav, Func<int, RangeSeries?> Read);

/// <summary>Un riquadro di una pagina personale (UiSettings.MyPages).</summary>
public sealed class MyWidget
{
    /// <summary>"value" (un valore), "overview" (mini-panoramica), "chart" (grafico), "ping" (ping rapido).</summary>
    public string Kind { get; set; } = "value";

    /// <summary>value: id del valore; overview: "net", "sys", "sentinel", "lan"; chart: id delle linee separati da virgola.</summary>
    public string Ref { get; set; } = "";

    /// <summary>"S" (3 colonne su 12), "M" (4), "L" (6), "XL" (12).</summary>
    public string Size { get; set; } = "M";

    /// <summary>Larghezza libera in colonne (2..12) trascinando il bordo destro; 0 = quella di <see cref="Size"/>.</summary>
    public int Columns { get; set; }

    /// <summary>Altezza libera in pixel trascinando il bordo in basso; 0 = automatica (quanto serve al contenuto).</summary>
    public double Height { get; set; }

    /// <summary>Colonne occupate su 12. Si calcolano da misura e larghezza libera: nel file delle impostazioni non vanno.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public int Span => Columns is >= 2 and <= 12 ? Columns : SpanOf(Size);

    /// <summary>Colonne di una misura con nome ("S", "M", "L", "XL").</summary>
    public static int SpanOf(string size) => size switch { "S" => 3, "L" => 6, "XL" => 12, _ => 4 };

    /// <summary>Grafici: secondi mostrati e stile ("Line", "Area", "Bars").</summary>
    public int RangeSeconds { get; set; } = 3600;

    /// <summary>Valori singoli: secondi dell'andamento sotto il numero (uno di <see cref="SystemView.Ranges"/>; 0 = 5 minuti).</summary>
    public int TrendSeconds { get; set; }
    public string Style { get; set; } = "Area";

    /// <summary>Ping: indirizzo, pacchetti, modalità rapida, ripetizione in minuti (0 = solo col pulsante).</summary>
    public string Target { get; set; } = "8.8.8.8";
    public int Count { get; set; } = 4;
    public bool Rapid { get; set; }
    public int RepeatMinutes { get; set; }

    public MyWidget Clone() => (MyWidget)MemberwiseClone();
}

/// <summary>Una pagina personale con nome e riquadri (es. "Lavoro", "Gioco", "2° monitor").</summary>
public sealed class MyPageSet
{
    public string Name { get; set; } = L.T("my-page.my-page");
    public List<MyWidget> Widgets { get; set; } = new();

    /// <summary>Il nome a schermo: quello iniziale segue la lingua dell'app, uno scelto resta com'è.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string Title => L.IsText(Name, "my-page.my-page") ? L.T("my-page.my-page") : Name;

    /// <summary>Scelta con «Rendi pagina iniziale»: si apre lei quando l'app parte da La mia pagina (al massimo una).</summary>
    public bool OpenAtStart { get; set; }
}

/// <summary>
/// "La mia pagina": una o più pagine personali con mini-panoramiche, grafici a scelta, ping rapido e valori di pagine diverse
/// (UiSettings.MyPages, UiSettings.MyPageActive). Si aggiungono dal pulsante «Aggiungi riquadro» o dal tasto destro
/// › "Aggiungi a La mia pagina" su schede di misura e programmi.
/// </summary>
public static class MyPage
{
    private static UiSettings? _settings;
    private static DashboardModel? _model;

    /// <summary>Il modello della dashboard, per i riquadri (traffico per programma, alert).</summary>
    internal static DashboardModel? Model => _model;

    /// <summary>Scatta quando cambiano le pagine o i riquadri (la pagina si ricostruisce).</summary>
    private static readonly ScopedEvent<Action> ChangedEvent = new();
    public static event Action? Changed { add => ChangedEvent.Add(value); remove => ChangedEvent.Remove(value); }

    public static void Initialize(UiSettings settings, DashboardModel model)
    {
        _settings = settings;
        _model = model;
        if (settings.MyPages.Count == 0)
        {
            // Prima volta: i valori scelti nella versione precedente restano, sotto le mini-panoramiche.
            var first = new MyPageSet { Name = L.T("my-page.my-page"), Widgets = DefaultWidgets() };
            first.Widgets.AddRange(settings.Pins.Select(p => new MyWidget { Kind = "value", Ref = p, Size = "S" }));
            settings.Pins.Clear();
            settings.MyPages.Add(first);
            settings.MyPageActive = 0;
            settings.Save();
        }
    }

    /// <summary>Riquadri di una pagina nuova: le tre mini-panoramiche, traffico, temperature e ping.</summary>
    public static List<MyWidget> DefaultWidgets() =>
    [
        new() { Kind = "overview", Ref = "net" },
        new() { Kind = "overview", Ref = "sys" },
        new() { Kind = "overview", Ref = "sentinel" },
        new() { Kind = "chart", Ref = "sys.down,sys.up", Size = "M" },
        new() { Kind = "chart", Ref = string.Join(",", TemperatureKeys()), Size = "M", Style = "Line" },
        new() { Kind = "ping", Size = "M" },
    ];

    // ---------------- Modelli (1.2.5) ----------------

    /// <summary>Modello di partenza per una pagina: nome, a cosa serve e riquadri (costruiti al momento: le temperature dipendono dal PC).</summary>
    public sealed record Template(string Id, string Name, string Description, Func<List<MyWidget>> Widgets);

    /// <summary>
    /// «Parti da un modello»: Solo il PC, Sicurezza, Tutto. Usano solo riquadri che esistono già; dopo si aggiungono,
    /// tolgono e spostano come sempre.
    /// </summary>
    public static readonly IReadOnlyList<Template> Templates =
    [
        new("pc", L.T("my-page.just-pc"), L.T("my-page.usage-temperatures-and-disks-no-network"), () =>
        [
            new() { Kind = "overview", Ref = "sys", Size = "L" },
            new() { Kind = "chart", Ref = string.Join(",", TemperatureKeys()), Size = "L", Style = "Line" },
            new() { Kind = "value", Ref = "sys.cpu", Size = "S" },
            new() { Kind = "value", Ref = "sys.memory", Size = "S" },
            new() { Kind = "value", Ref = "sys.disk", Size = "S" },
            new() { Kind = "value", Ref = "sys.power", Size = "S" },
            new() { Kind = "chart", Ref = "sys.cpu,sys.memory,sys.disk", Size = "XL", Style = "Line" },
        ]),
        new("security", L.T("my-page.security"), L.T("my-page.protection-status-destinations-to-review-latest"), () =>
        [
            new() { Kind = "overview", Ref = "net", Size = "XL" },
            new() { Kind = "value", Ref = "net.pending", Size = "L" },
            new() { Kind = "value", Ref = "net.lastalert", Size = "L" },
            new() { Kind = "chart", Ref = "net.connections", Size = "L" },
            new() { Kind = "chart", Ref = "sys.down,sys.up", Size = "L" },
        ]),
        new("all", L.T("my-page.everything"), L.T("my-page.summary-every-section-for-those-who"), () =>
        [
            new() { Kind = "overview", Ref = "net" },
            new() { Kind = "overview", Ref = "sys" },
            new() { Kind = "overview", Ref = "sentinel" },
            new() { Kind = "overview", Ref = "lan" },
            new() { Kind = "overview", Ref = "wifi" },
            new() { Kind = "ping" },
            new() { Kind = "chart", Ref = "sys.down,sys.up", Size = "L" },
            new() { Kind = "chart", Ref = string.Join(",", TemperatureKeys()), Size = "L", Style = "Line" },
        ]),
    ];

    /// <summary>Applica un modello: in una pagina nuova (col nome del modello) o al posto dei riquadri della pagina mostrata.</summary>
    public static void ApplyTemplate(Template template, bool newPage, string? newPageName = null)
    {
        if (_settings is null) return;
        if (newPage || Active is null)
        {
            _settings.MyPages.Add(new MyPageSet { Name = newPageName ?? template.Name, Widgets = template.Widgets() });
            _settings.MyPageActive = _settings.MyPages.Count - 1;
        }
        else
        {
            Active.Widgets.Clear();
            Active.Widgets.AddRange(template.Widgets());
        }
        Save();
    }

    /// <summary>Nome breve di un riquadro, per l'anteprima dei modelli.</summary>
    public static string ShortName(MyWidget w) => w.Kind switch
    {
        "overview" => w.Ref switch
        {
            "net" => L.T("my-page.network"), "sys" => L.T("my-page.system"), "sentinel" => L.T("my-page.sentinel"), "lan" => L.T("my-page.home-network"), "wifi" => "Wi-Fi", _ => w.Ref,
        },
        "ping" => "Ping",
        "chart" when w.Ref.StartsWith("sensor:", StringComparison.Ordinal) => L.T("my-page.temperatures"),
        "chart" when w.Ref == "sys.down,sys.up" => L.T("my-page.traffic"),
        "chart" when w.Ref.Contains(',') => L.T("my-page.cpu-memory-disk"),
        "chart" => Series(w.Ref)?.Name ?? w.Ref,
        _ => Resolve(w.Ref)?.Name ?? w.Ref,
    };

    public static IReadOnlyList<MyPageSet> Pages => _settings?.MyPages ?? [];

    public static int ActiveIndex => _settings is null || _settings.MyPages.Count == 0 ? 0 : Math.Clamp(_settings.MyPageActive, 0, _settings.MyPages.Count - 1);

    public static MyPageSet? Active => Pages.Count == 0 ? null : Pages[ActiveIndex];

    public static void Save()
    {
        _settings?.Save();
        ChangedEvent.Handlers?.Invoke();
    }

    /// <summary>Salva senza ricostruire la pagina (opzioni che il riquadro applica da sé; posto e misure cambiati in «Personalizza»).</summary>
    public static void SaveQuietly() => _settings?.Save();

    /// <summary>
    /// "Intervallo di tutti i riquadri": stessi secondi per i grafici e per l'andamento sotto i valori singoli della pagina.
    /// Le panoramiche e il ping non hanno intervallo e restano come sono; dopo si può ancora cambiare un singolo riquadro.
    /// </summary>
    public static void SetAllRanges(MyPageSet page, int seconds)
    {
        foreach (var w in page.Widgets)
        {
            if (w.Kind == "chart") w.RangeSeconds = seconds;
            else if (w.Kind == "value") w.TrendSeconds = seconds;
        }
        Save();
    }

    /// <summary>Secondi comuni a tutti i riquadri con intervallo della pagina (null se diversi o se non ce ne sono).</summary>
    public static int? CommonRange(MyPageSet page)
    {
        var all = page.Widgets.Where(w => w.Kind is "chart" or "value")
            .Select(w => w.Kind == "chart" ? w.RangeSeconds : w.TrendSeconds == 0 ? 300 : w.TrendSeconds).Distinct().ToList();
        return all.Count == 1 ? all[0] : null;
    }

    // ---------------- Pagine ----------------

    /// <summary>Voce «Rendi pagina iniziale» per una pagina personale (null se la pagina non c'è più).</summary>
    public static MenuItem? StartItem(int index) =>
        _settings is null || index < 0 || index >= _settings.MyPages.Count ? null
            : StartPageChoice.Item(_settings, StartPageChoice.MyPageNav, _settings.MyPages[index]);

    public static void SetActive(int index)
    {
        if (_settings is null || index < 0 || index >= _settings.MyPages.Count || index == _settings.MyPageActive) return;
        _settings.MyPageActive = index;
        Save();
    }

    public static void AddPage(string name, bool copyActive)
    {
        if (_settings is null) return;
        var page = new MyPageSet
        {
            Name = name,
            Widgets = copyActive && Active is { } a ? a.Widgets.Select(w => w.Clone()).ToList() : DefaultWidgets(),
        };
        _settings.MyPages.Add(page);
        _settings.MyPageActive = _settings.MyPages.Count - 1;
        Save();
    }

    /// <summary>Copia una pagina con tutti i suoi riquadri e la mostra.</summary>
    public static void DuplicatePage(int index, string name)
    {
        if (_settings is null || index < 0 || index >= _settings.MyPages.Count) return;
        _settings.MyPages.Add(new MyPageSet { Name = name, Widgets = _settings.MyPages[index].Widgets.Select(w => w.Clone()).ToList() });
        _settings.MyPageActive = _settings.MyPages.Count - 1;
        Save();
    }

    public static void RenamePage(int index, string name)
    {
        if (_settings is null || index < 0 || index >= _settings.MyPages.Count || name.Length == 0) return;
        _settings.MyPages[index].Name = name;
        Save();
    }

    public static void DeletePage(int index)
    {
        if (_settings is null || _settings.MyPages.Count <= 1 || index < 0 || index >= _settings.MyPages.Count) return;
        _settings.MyPages.RemoveAt(index);
        _settings.MyPageActive = Math.Clamp(_settings.MyPageActive >= index ? _settings.MyPageActive - 1 : _settings.MyPageActive, 0, _settings.MyPages.Count - 1);
        Save();
    }

    public static void MovePage(int index, int step)
    {
        if (_settings is null) return;
        var to = index + step;
        if (index < 0 || to < 0 || to >= _settings.MyPages.Count) return;
        (_settings.MyPages[index], _settings.MyPages[to]) = (_settings.MyPages[to], _settings.MyPages[index]);
        if (_settings.MyPageActive == index) _settings.MyPageActive = to;
        else if (_settings.MyPageActive == to) _settings.MyPageActive = index;
        Save();
    }

    // ---------------- Riquadri ----------------

    public static void Add(MyWidget widget)
    {
        if (Active is not { } page) return;
        page.Widgets.Add(widget);
        Save();
    }

    public static void Remove(MyWidget widget)
    {
        if (Active is not { } page || !page.Widgets.Remove(widget)) return;
        Save();
    }

    public static bool IsPinned(string id) => Active?.Widgets.Any(w => w.Kind == "value" && w.Ref == id) == true;

    public static void Pin(string id)
    {
        if (!IsPinned(id)) Add(new MyWidget { Kind = "value", Ref = id, Size = "S" });
    }

    public static void Unpin(string id)
    {
        if (Active?.Widgets.FirstOrDefault(w => w.Kind == "value" && w.Ref == id) is { } w) Remove(w);
    }

    private static string PageName => Active?.Title ?? L.T("my-page.my-page");

    /// <summary>Voce "Aggiungi a La mia pagina" (o "Togli da…") per un menu del tasto destro.</summary>
    public static MenuItem MenuItemFor(string id, string name) => IsPinned(id)
        ? MenuGrammar.Item(L.T("my-page.remove-from", name, PageName), () => Unpin(id), MenuBand.Page)
        : MenuGrammar.Item(L.T("my-page.add-to", name, PageName), () => Pin(id), MenuBand.Page);

    // ---------------- Valori ----------------

    private static App? CurrentApp => Application.Current as App;

    private static double[] Trend(MetricHistory history) => history.Range(120, 60).Values;

    private static string Percent(double v) => $"{v:0}%";

    /// <summary>L'elemento con questo id, o null se non esiste più (sensore sparito, programma mai visto).</summary>
    public static PinSource? Resolve(string id)
    {
        var sys = SystemPanel.Shared;
        switch (id)
        {
            case "sys.cpu":
                return new(id, L.T("my-page.system-resources"), "CPU", "NavSystem",
                    () => new PinValue(Percent(sys.Cpu.Last), L.T("my-page.processor"), Trend(sys.Cpu), ThemeManager.ColorOf(Metric.Cpu)));
            case "sys.memory":
                return new(id, L.T("my-page.system-resources"), L.T("my-page.memory"), "NavSystem", () =>
                {
                    var detail = sys.Last is { } s ? L.T("my-page.text", ByteFormat.Format((long)s.MemoryUsedBytes), ByteFormat.Format((long)s.MemoryTotalBytes)) : L.T("my-page.ram-in-use");
                    return new PinValue(Percent(sys.Memory.Last), detail, Trend(sys.Memory), ThemeManager.ColorOf(Metric.Memory));
                });
            case "sys.disk":
                return new(id, L.T("my-page.system-resources"), L.T("my-page.disk"), "NavSystem", () =>
                {
                    var detail = sys.Last is { } s ? $"↓ {ByteFormat.Rate(s.DiskReadBytesPerSec)}  ↑ {ByteFormat.Rate(s.DiskWriteBytesPerSec)}" : L.T("my-page.active-time");
                    return new PinValue(Percent(sys.Disk.Last), detail, Trend(sys.Disk), ThemeManager.ColorOf(Metric.Disk));
                });
            case "sys.down":
                return new(id, L.T("my-page.system-resources"), L.T("my-page.network-received"), "NavSystem",
                    () => new PinValue(ByteFormat.Rate(sys.NetReceived.Last), L.T("my-page.all-network-adapters"), Trend(sys.NetReceived), ThemeManager.ColorOf(Metric.Download)));
            case "sys.up":
                return new(id, L.T("my-page.system-resources"), L.T("my-page.network-sent"), "NavSystem",
                    () => new PinValue(ByteFormat.Rate(sys.NetSent.Last), L.T("my-page.all-network-adapters"), Trend(sys.NetSent), ThemeManager.ColorOf(Metric.Upload)));
            case "sys.power":
                return new(id, L.T("my-page.system-resources"), L.T("my-page.estimated-power"), "NavSystem", () => CurrentApp?.Sensors is { HasPower: true } sensors
                    ? new PinValue($"{sensors.Power.Last:0} W", L.T("my-page.processor-and-graphics-card"), Trend(sensors.Power), UiParts.WarnColor)
                    : new PinValue("—", L.T("my-page.no-power-sensors"), null, UiParts.WarnColor));
            case "sys.temp":
                return new(id, L.T("my-page.system-sensors"), L.T("my-page.highest-temperature"), "NavSensors", () => HottestSensor() is { } hot
                    ? new PinValue(DisplayUnits.Temp(hot.Value), hot.Name, null,
                        hot.Value >= 85 ? UiParts.AlertColor : hot.Value >= 70 ? UiParts.WarnColor : UiParts.GoodColor)
                    : new PinValue("—", L.T("my-page.sensors-not-read-yet"), null, UiParts.WarnColor));
            case "net.connections":
                return new(id, L.T("my-page.network-connections-charts"), L.T("my-page.active-connections"), "NavTraffic", () =>
                {
                    var h = CurrentApp?.NetworkHistory.ActiveConnections;
                    return new PinValue(h is null ? "—" : $"{h.Last:0}", "", h is null ? null : Trend(h), ThemeManager.ColorOf(Metric.Cpu));
                });
            case "net.pending":
                return new(id, L.T("my-page.network-protection"), L.T("my-page.to-review"), "NavVetted", () =>
                {
                    var n = _model?.Last?.Alerts.Count(a => a.Status == IntExt.Core.Ipc.VettedStatus.Pending) ?? 0;
                    return new PinValue(n.ToString(), n == 0 ? L.T("my-page.no-destinations-waiting") : L.T("my-page.blacklisted-destinations-waiting"), null,
                        n == 0 ? UiParts.GoodColor : UiParts.AlertColor);
                });
            case "net.lastalert":
                return new(id, L.T("my-page.network-protection"), L.T("my-page.latest-alert"), "NavVetted", () =>
                {
                    var last = _model?.Last?.Alerts.MaxBy(a => a.Time);
                    return last is null
                        ? new PinValue("—", L.T("my-page.no-alerts"), null, UiParts.GoodColor)
                        : new PinValue(last.Time.LocalDateTime.ToString("HH:mm"), $"{last.ProcessName} → {last.Host ?? last.RemoteAddress}", null, UiParts.AlertColor);
                });
        }
        if (id.StartsWith("program:", StringComparison.Ordinal))
        {
            var program = id["program:".Length..];
            return new(id, L.T("my-page.network-traffic-by-program"), program, "NavConnections", () =>
            {
                var rates = _model?.Rates.ProgramRange(program, 120, 60);
                if (rates is not { } r) return new PinValue("—", L.T("my-page.no-traffic-since-app-was-opened"), null, ThemeManager.ColorOf(Metric.Download));
                var sent = r.Sent.Values.Length > 0 ? r.Sent.Values[^1] : 0;
                var received = r.Received.Values.Length > 0 ? r.Received.Values[^1] : 0;
                var trend = r.Sent.Values.Zip(r.Received.Values, (a, b) => a + b).ToArray();
                return new PinValue(ByteFormat.Rate(sent + received), $"↓ {ByteFormat.Rate(received)}  ↑ {ByteFormat.Rate(sent)}", trend, ThemeManager.ColorOf(Metric.Download));
            });
        }
        if (id.StartsWith("sensor:", StringComparison.Ordinal))
        {
            var key = id["sensor:".Length..];
            var parts = key.Split('|');
            var name = parts.Length >= 2 ? $"{parts[1]}" : key;
            var kind = parts.Length >= 3 ? parts[2] : "";
            return new(id, L.T("my-page.system-sensors-2", parts.Length >= 1 ? $" · {parts[0]}" : ""), name, "NavSensors", () =>
            {
                var history = CurrentApp?.Sensors?.History(key);
                if (history is null) return new PinValue("—", L.T("my-page.sensor-not-read"), null, UiParts.WarnColor);
                var unit = SensorGroups.Unit(kind);
                // Un margine alto è una buona notizia: i colori delle temperature lì direbbero il contrario.
                var color = kind == SensorGroups.Temperature && !SensorGroups.IsMarginKey(key)
                    ? history.Last >= 85 ? UiParts.AlertColor : history.Last >= 70 ? UiParts.WarnColor : UiParts.GoodColor
                    : ThemeManager.ColorOf(Metric.Cpu);
                var text = kind == SensorGroups.Temperature ? DisplayUnits.Temp(history.Last) : SensorGroups.WithUnit($"{history.Last:0}", unit);
                return new PinValue(text, parts.Length >= 1 ? parts[0] : "", Trend(history), color);
            });
        }
        return null;
    }

    // ---------------- Linee dei grafici ----------------

    /// <summary>La linea con questo id, o null se non esiste più.</summary>
    public static SeriesSource? Series(string id)
    {
        var sys = SystemPanel.Shared;
        RangeSeries Of(MetricHistory h, int s) => h.Range(s, 300);
        switch (id)
        {
            case "sys.cpu": return new(id, "CPU", SeriesUnit.Percent, ThemeManager.ColorOf(Metric.Cpu), "NavSystem", s => Of(sys.Cpu, s));
            case "sys.memory": return new(id, L.T("my-page.memory"), SeriesUnit.Percent, ThemeManager.ColorOf(Metric.Memory), "NavSystem", s => Of(sys.Memory, s));
            case "sys.disk": return new(id, L.T("my-page.disk"), SeriesUnit.Percent, ThemeManager.ColorOf(Metric.Disk), "NavSystem", s => Of(sys.Disk, s));
            case "sys.down": return new(id, L.T("my-page.received"), SeriesUnit.Rate, ThemeManager.ColorOf(Metric.Download), "NavSystem", s => Of(sys.NetReceived, s));
            case "sys.up": return new(id, L.T("my-page.sent"), SeriesUnit.Rate, ThemeManager.ColorOf(Metric.Upload), "NavSystem", s => Of(sys.NetSent, s));
            case "sys.power":
                return new(id, L.T("my-page.estimated-power"), SeriesUnit.Watt, UiParts.WarnColor, "NavSystem",
                    s => CurrentApp?.Sensors is { HasPower: true } sensors ? Of(sensors.Power, s) : null);
            case "net.connections":
                return new(id, L.T("my-page.active-connections"), SeriesUnit.Count, ThemeManager.ColorOf(Metric.Cpu), "NavTraffic",
                    s => CurrentApp?.NetworkHistory.ActiveConnections is { } h ? Of(h, s) : null);
        }
        if (id.StartsWith("program:", StringComparison.Ordinal))
        {
            var program = id["program:".Length..];
            return new(id, program, SeriesUnit.Rate, ThemeManager.ColorOf(Metric.Download), "NavConnections", s =>
            {
                if (_model?.Rates.ProgramRange(program, s) is not { } r) return null;
                var sum = r.Sent.Values.Zip(r.Received.Values, (a, b) => a + b).ToArray();
                return new RangeSeries(sum, r.Sent.Capacity, StepSeconds: r.Sent.StepSeconds);
            });
        }
        if (id == TemperatureChart.Automatic) return null; // le sue linee arrivano con la prima lettura dei sensori
        if (id.StartsWith("sensor:", StringComparison.Ordinal))
        {
            var key = id["sensor:".Length..];
            var parts = key.Split('|');
            var kind = parts.Length >= 3 ? parts[2] : "";
            var unit = kind == SensorGroups.Temperature ? SeriesUnit.Temperature : kind == SensorGroups.Fan ? SeriesUnit.Rpm : SeriesUnit.Percent;
            // Un sensore che ha già una parentesi nel nome («Core (Tctl/Tdie)») non ne prende una seconda di fila.
            var name = parts.Length < 2 ? key
                : parts[1].TrimEnd().EndsWith(')') ? $"{parts[1]} · {parts[0]}" : $"{parts[1]} ({parts[0]})";
            return new(id, name, unit, ThemeManager.ColorOf(Metric.Cpu), "NavSensors",
                s => CurrentApp?.Sensors?.History(key) is { } h ? Of(h, s) : null);
        }
        return null;
    }

    /// <summary>Il sensore di temperatura più caldo adesso (nome del componente e gradi), o null se non ce ne sono.</summary>
    public static (double Value, string Name)? HottestSensor()
    {
        if (CurrentApp?.Sensors?.Latest is not { } latest) return null;
        var hot = SensorGroups.Main(latest.Sensors).Where(s => s.Kind == SensorGroups.Temperature)
            .MaxBy(s => s.Value!.Value);
        return hot is null ? null : (hot.Value!.Value, hot.Hardware);
    }

    /// <summary>Le linee del grafico Temperature per i sensori di adesso (vedi <see cref="TemperatureChart"/>).</summary>
    public static IReadOnlyList<string> TemperatureKeys() => TemperatureChart.Lines(CurrentApp?.Sensors?.Latest?.Sensors);

    /// <summary>
    /// I grafici nati prima che i sensori si leggessero prendono le loro temperature, in tutte le pagine personali. Finché non
    /// se ne legge nessuna non cambia niente.
    /// </summary>
    public static void ResolveTemperatures()
    {
        var lines = TemperatureKeys();
        if (_settings is null || lines.Contains(TemperatureChart.Automatic)) return;
        var waiting = _settings.MyPages.SelectMany(p => p.Widgets).Where(w => w.Kind == "chart" && TemperatureChart.IsWaiting(w.Ref)).ToList();
        if (waiting.Count == 0) return;
        foreach (var widget in waiting) widget.Ref = TemperatureChart.Resolve(widget.Ref, lines);
        Save();
    }

    /// <summary>Linee che si possono aggiungere a un grafico con questa unità (tutte se null).</summary>
    public static IEnumerable<SeriesSource> SeriesCatalog(SeriesUnit? unit)
    {
        var ids = new List<string> { "sys.cpu", "sys.memory", "sys.disk", "sys.down", "sys.up", "sys.power", "net.connections" };
        ids.AddRange((_model?.Rates.TopPrograms(10, 3600) ?? []).Select(p => "program:" + p));
        if (CurrentApp?.Sensors?.Latest is { } latest)
            ids.AddRange(SensorGroups.UniqueKeys(latest.Sensors)
                .Where(s => SensorGroups.HasHistory(s.Sensor) && s.Sensor.Kind is SensorGroups.Temperature or SensorGroups.Fan)
                .Select(s => "sensor:" + s.Key));
        foreach (var id in ids)
            if (Series(id) is { } s && (unit is null || s.Unit == unit)) yield return s;
    }

    // ---------------- Catalogo ----------------

    /// <summary>Menu del pulsante «Aggiungi riquadro»: mini-panoramiche, grafici, strumenti e valori singoli.</summary>
    public static ContextMenu CatalogMenu()
    {
        // Larghezza minima: la voce più lunga, «Mini-panoramiche», toccava la freccia del suo sottomenu.
        var menu = new ContextMenu { MinWidth = 210 };
        MenuItem Item(string header, Action add, string? tip = null)
        {
            var item = new MenuItem { Header = header, ToolTip = tip };
            item.Click += (_, _) => add();
            return item;
        }

        var overviews = new MenuItem { Header = L.T("my-page.mini-overviews") };
        foreach (var (key, name, tip) in new[]
                 {
                     ("net", L.T("my-page.network"), L.T("my-page.and-connections-to-review-heaviest-program")),
                     ("sys", L.T("my-page.system"), L.T("my-page.cpu-memory-disk-highest-temperature-power")),
                     ("sentinel", L.T("my-page.home-network-sentinel"), L.T("my-page.router-dns-dhcp-link-upnp-ports")),
                     ("lan", L.T("my-page.home-network"), L.T("my-page.devices-online-new-today-to-recognise")),
                     ("wifi", "Wi-Fi", L.T("my-page.network-signal-over-last-hour-band")),
                 })
            overviews.Items.Add(Item(name, () => Add(new MyWidget { Kind = "overview", Ref = key }), tip));
        menu.Items.Add(overviews);

        var charts = new MenuItem { Header = L.T("my-page.charts") };
        void Chart(ItemsControl parent, string header, string refs, string style = "Area") =>
            parent.Items.Add(Item(header, () => Add(new MyWidget { Kind = "chart", Ref = refs, Style = style })));
        Chart(charts, L.T("my-page.total-traffic-and"), "sys.down,sys.up");
        Chart(charts, "CPU", "sys.cpu");
        Chart(charts, L.T("my-page.memory"), "sys.memory");
        Chart(charts, L.T("my-page.disk"), "sys.disk");
        Chart(charts, L.T("my-page.cpu-memory-and-disk-together"), "sys.cpu,sys.memory,sys.disk", "Line");
        Chart(charts, L.T("my-page.active-connections"), "net.connections");
        Chart(charts, L.T("my-page.estimated-power"), "sys.power");
        charts.Items.Add(Item(L.T("my-page.processor-and-graphics-card-temperatures"),
            () => Add(new MyWidget { Kind = "chart", Ref = string.Join(",", TemperatureKeys()), Style = "Line" })));
        var programs = new MenuItem { Header = L.T("my-page.one-programs-traffic") };
        foreach (var p in _model?.Rates.TopPrograms(15, 3600) ?? []) Chart(programs, p, "program:" + p);
        if (programs.Items.Count == 0) programs.Items.Add(new MenuItem { Header = L.T("my-page.no-program-has-had-any-traffic"), IsEnabled = false });
        charts.Items.Add(programs);
        var sensors = new MenuItem { Header = L.T("my-page.one-sensor") };
        foreach (var s in SeriesCatalog(null).Where(s => s.Id.StartsWith("sensor:", StringComparison.Ordinal)))
            Chart(sensors, s.Name, s.Id, "Line");
        if (sensors.Items.Count == 0) sensors.Items.Add(new MenuItem { Header = L.T("my-page.sensors-not-read-yet"), IsEnabled = false });
        charts.Items.Add(sensors);
        menu.Items.Add(charts);

        var tools = new MenuItem { Header = L.T("my-page.tools") };
        tools.Items.Add(Item(L.T("my-page.quick-ping"), () => Add(new MyWidget { Kind = "ping" }),
            L.T("my-page.address-favourites-results-starts-with-button")));
        menu.Items.Add(tools);

        var values = new MenuItem { Header = L.T("my-page.single-values") };
        void Value(ItemsControl parent, string id)
        {
            if (Resolve(id) is not { } source) return;
            var item = new MenuItem { Header = source.Name, IsCheckable = true, IsChecked = IsPinned(id), StaysOpenOnClick = true };
            item.Click += (_, _) => { if (item.IsChecked) Pin(id); else Unpin(id); };
            parent.Items.Add(item);
        }
        foreach (var id in new[] { "sys.cpu", "sys.memory", "sys.disk", "sys.temp", "sys.down", "sys.up", "sys.power", "net.connections", "net.pending", "net.lastalert" })
            Value(values, id);
        var valuePrograms = new MenuItem { Header = L.T("my-page.one-programs-traffic") };
        foreach (var p in _model?.Rates.TopPrograms(15, 3600) ?? []) Value(valuePrograms, "program:" + p);
        if (valuePrograms.Items.Count > 0) values.Items.Add(valuePrograms);
        var valueSensors = new MenuItem { Header = L.T("my-page.sensors") };
        if (CurrentApp?.Sensors?.Latest is { } latest)
            foreach (var group in SensorGroups.UniqueKeys(latest.Sensors)
                         .Where(s => SensorGroups.HasHistory(s.Sensor) && s.Sensor.Kind is SensorGroups.Temperature or SensorGroups.Fan)
                         .GroupBy(s => SensorGroups.ComponentOf(s.Sensor)))
            {
                var sub = new MenuItem { Header = SensorGroups.Label(group.Key) };
                foreach (var (_, key) in group) Value(sub, "sensor:" + key);
                valueSensors.Items.Add(sub);
            }
        if (valueSensors.Items.Count > 0) values.Items.Add(valueSensors);
        menu.Items.Add(values);
        return menu;
    }
}
