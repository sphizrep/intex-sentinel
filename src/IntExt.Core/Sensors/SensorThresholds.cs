using System.Text.Json.Serialization;
using IntExt.Core.Ipc;

namespace IntExt.Core.Sensors;

/// <summary>
/// Una soglia sui sensori: scatta se un sensore del componente resta oltre il valore (o sotto, per le ventole ferme)
/// per almeno Seconds secondi.
/// </summary>
public sealed class SensorThresholdRule
{
    /// <summary>Componente (vedi <see cref="SensorGroups"/>): CPU, GPU, Scheda madre, Dischi, Ventole.</summary>
    public string Component { get; set; } = SensorGroups.Cpu;
    /// <summary>Tipo di sensore: Temperatura o Ventola.</summary>
    public string Kind { get; set; } = SensorGroups.Temperature;
    /// <summary>True = avvisa quando il valore scende sotto la soglia (ventola ferma o troppo lenta).</summary>
    public bool Below { get; set; }
    public bool Enabled { get; set; } = true;
    public double Value { get; set; }
    public int Seconds { get; set; } = 30;

    /// <summary>
    /// Soglie consigliate, tutte modificabili. Sono volutamente prudenti: sotto i limiti a cui i componenti
    /// iniziano a rallentare per proteggersi (circa 95-100 °C per le CPU, 85-90 °C per le GPU, 70 °C per gli SSD).
    /// </summary>
    public static List<SensorThresholdRule> Suggested() =>
    [
        new() { Component = SensorGroups.Cpu, Value = 90, Seconds = 30 },
        new() { Component = SensorGroups.Gpu, Value = 85, Seconds = 30 },
        new() { Component = SensorGroups.Motherboard, Value = 80, Seconds = 60 },
        new() { Component = SensorGroups.Storage, Value = IntExt.Core.Disks.DiskTemperatureLimit.Suggested, Seconds = 60 },
        new() { Component = SensorGroups.Fans, Kind = SensorGroups.Fan, Below = true, Value = 300, Seconds = 30, Enabled = false },
    ];

    // Valori calcolati: non vanno nel file delle impostazioni.
    [JsonIgnore]
    public string Label => Kind == SensorGroups.Temperature
        ? L.T("sensor-thresholds.temperature-above", SensorGroups.Label(Component))
        : Below ? L.T("sensor-thresholds.speed-below", SensorGroups.Label(Component)) : L.T("sensor-thresholds.speed-above", SensorGroups.Label(Component));

    [JsonIgnore]
    public string Unit => SensorGroups.Unit(Kind);

    public string Describe() =>
        L.T("sensor-thresholds.for-over-s", Label, Value, Unit, Seconds);
}

public sealed record SensorAlert(SensorThresholdRule Rule, SensorDto Sensor, double Value, DateTimeOffset Since)
{
    public string Title => Rule.Kind == SensorGroups.Temperature
        ? L.T("sensor-thresholds.high-temperature", SensorGroups.Label(Rule.Component))
        : Rule.Below ? L.T("sensor-thresholds.fan-stopped-or-too-slow") : L.T("sensor-thresholds.fan-running-very-fast");

    public string Text =>
        L.T("sensor-thresholds.for-over-s-threshold", Sensor.Name, Sensor.Hardware, Value, Rule.Unit, Rule.Seconds, Rule.Value);
}

/// <summary>
/// Controlla le soglie a ogni lettura. Un avviso scatta una volta quando il sensore resta oltre la soglia per la
/// durata richiesta; si riarma quando rientra, e comunque non prima di <see cref="Cooldown"/>.
/// <see cref="Active"/> dice invece quali allarmi sono in corso adesso, con le soglie di adesso.
/// </summary>
public sealed class SensorThresholdMonitor
{
    private readonly Dictionary<(SensorThresholdRule, string), DateTimeOffset> _beyond = new();
    private readonly Dictionary<(SensorThresholdRule, string), DateTimeOffset> _fired = new();
    private readonly HashSet<string> _spun = new();
    private DateTimeOffset? _last;

    public TimeSpan Cooldown { get; init; } = TimeSpan.FromMinutes(10);

    /// <summary>
    /// Allarmi in corso all'ultima lettura: i sensori che sono oltre la soglia da almeno il tempo della regola, che la
    /// notifica sia appena partita o no. Quando il valore rientra, la soglia viene alzata o la regola spenta, alla
    /// lettura seguente l'allarme non c'è più; l'avviso già dato resta negli elenchi di chi lo ha ricevuto.
    /// </summary>
    public IReadOnlyList<SensorAlert> Active { get; private set; } = [];

    /// <summary>Senza letture (servizio fermo) non si sa più nulla: nessun allarme resta acceso a vuoto.</summary>
    public void Unknown() => Active = [];

    public List<SensorAlert> Check(DateTimeOffset now, IEnumerable<SensorThresholdRule> rules, IEnumerable<SensorDto> sensors)
    {
        // Orologio del PC portato indietro (ora legale, correzione a mano): i momenti ricordati finirebbero nel futuro,
        // e per tutta la durata del salto un sensore oltre soglia non avviserebbe e non risulterebbe in allarme.
        // Si spostano indietro della stessa misura, così i tempi già trascorsi restano quelli.
        if (_last is { } last && now < last)
        {
            var jump = now - last;
            foreach (var key in _beyond.Keys.ToList()) _beyond[key] += jump;
            foreach (var key in _fired.Keys.ToList()) _fired[key] += jump;
        }
        _last = now;

        var alerts = new List<SensorAlert>();
        var ongoing = new List<SensorAlert>();
        var active = new HashSet<(SensorThresholdRule, string)>();
        var readings = SensorGroups.Main(sensors);

        // Una ventola conta per "ferma" solo se in questa sessione ha girato: i connettori vuoti segnano sempre 0.
        foreach (var s in readings.Where(s => s.Kind == SensorGroups.Fan && s.Value > 0))
            _spun.Add(SensorGroups.Key(s));

        foreach (var rule in rules.Where(r => r.Enabled && r.Value > 0))
        {
            foreach (var s in readings)
            {
                if (s.Kind != rule.Kind || SensorGroups.ComponentOf(s) != rule.Component) continue;
                var value = (double)s.Value!.Value;
                var key = (rule, SensorGroups.Key(s));
                var beyond = rule.Below ? value < rule.Value && _spun.Contains(key.Item2) : value > rule.Value;
                if (!beyond) continue;
                active.Add(key);
                if (!_beyond.TryGetValue(key, out var since)) _beyond[key] = since = now;
                if (now - since < TimeSpan.FromSeconds(rule.Seconds)) continue;
                var alert = new SensorAlert(rule, s, value, since);
                ongoing.Add(alert);
                if (_fired.TryGetValue(key, out var fired) && now - fired < Cooldown) continue;
                _fired[key] = now;
                alerts.Add(alert);
            }
        }
        foreach (var key in _beyond.Keys.Where(k => !active.Contains(k)).ToList()) _beyond.Remove(key);
        foreach (var key in _fired.Keys.Where(k => now - _fired[k] >= Cooldown).ToList()) _fired.Remove(key);
        Active = ongoing;
        return alerts;
    }
}
