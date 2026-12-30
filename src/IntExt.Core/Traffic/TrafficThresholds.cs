using System.Text.Json.Serialization;

namespace IntExt.Core.Traffic;

public enum ThresholdKind
{
    /// <summary>Un singolo programma invia più di Value byte/s.</summary>
    ProgramUpload,
    /// <summary>Un singolo programma riceve più di Value byte/s.</summary>
    ProgramDownload,
    /// <summary>Il traffico totale in uscita supera Value % della velocità di upload della linea.</summary>
    TotalUpload,
    /// <summary>Il traffico totale in entrata supera Value % della velocità di download della linea.</summary>
    TotalDownload,
}

/// <summary>Una soglia di traffico: scatta se il valore resta sopra la soglia per almeno Seconds secondi.</summary>
public sealed class ThresholdRule
{
    public ThresholdKind Kind { get; set; }
    public bool Enabled { get; set; } = true;
    /// <summary>Byte/s per le soglie per programma, percentuale (1-100) per quelle sul totale.</summary>
    public double Value { get; set; }
    public int Seconds { get; set; } = 30;

    /// <summary>Calcolato dal tipo: non va nel file delle impostazioni.</summary>
    [JsonIgnore]
    public bool IsPercent => Kind is ThresholdKind.TotalUpload or ThresholdKind.TotalDownload;

    /// <summary>Soglie consigliate: le stesse proposte all'utente, tutte modificabili.</summary>
    public static List<ThresholdRule> Suggested() =>
    [
        new() { Kind = ThresholdKind.ProgramUpload, Value = 1 * ByteFormat.MB, Seconds = 30, Enabled = true },
        new() { Kind = ThresholdKind.ProgramDownload, Value = 10 * ByteFormat.MB, Seconds = 60, Enabled = false },
        new() { Kind = ThresholdKind.TotalUpload, Value = 80, Seconds = 60, Enabled = true },
        new() { Kind = ThresholdKind.TotalDownload, Value = 80, Seconds = 60, Enabled = true },
    ];

    public string Describe() => Kind switch
    {
        ThresholdKind.ProgramUpload => L.T("traffic-thresholds.program-sends-more-than-for-over", ByteFormat.Rate(Value), Seconds),
        ThresholdKind.ProgramDownload => L.T("traffic-thresholds.program-receives-more-than-for-over", ByteFormat.Rate(Value), Seconds),
        ThresholdKind.TotalUpload => L.T("traffic-thresholds.total-upload-above-connection-for-over", Value, Seconds),
        _ => L.T("traffic-thresholds.total-download-above-connection-for-over", Value, Seconds),
    };
}

/// <summary>Velocità della connessione a Internet indicata dall'utente, in Mbit/s (0 = non indicata).</summary>
public sealed class LineSpeed
{
    public double DownloadMbps { get; set; }
    public double UploadMbps { get; set; }

    public static double ToBytesPerSecond(double mbps) => mbps * 1_000_000 / 8;
}

public sealed record ThresholdAlert(ThresholdRule Rule, string? Program, double Rate, double Limit, DateTimeOffset Since, DateTimeOffset At)
{
    public string Title => Rule.Kind switch
    {
        ThresholdKind.ProgramUpload => L.T("traffic-thresholds.is-sending-lot-data", Program),
        ThresholdKind.ProgramDownload => L.T("traffic-thresholds.is-receiving-lot-data", Program),
        ThresholdKind.TotalUpload => L.T("traffic-thresholds.upload-almost-at-connections-limit"),
        _ => L.T("traffic-thresholds.download-almost-at-connections-limit"),
    };

    public string Text => Rule.IsPercent
        ? L.T("traffic-thresholds.for-s-threshold-connection", ByteFormat.Rate(Rate), (int)Math.Round((At - Since).TotalSeconds), ByteFormat.Rate(Limit), Rule.Value)
        : L.T("traffic-thresholds.for-over-s-threshold", ByteFormat.Rate(Rate), Rule.Seconds, ByteFormat.Rate(Limit));
}

/// <summary>
/// Controlla le soglie a ogni campione. Una soglia scatta una volta quando il valore resta sopra per la
/// durata richiesta; si riarma dopo che è tornato sotto, e comunque non prima di <see cref="Cooldown"/>.
/// </summary>
public sealed class ThresholdMonitor
{
    private readonly Dictionary<(ThresholdKind, string), DateTimeOffset> _above = new();
    private readonly Dictionary<(ThresholdKind, string), DateTimeOffset> _fired = new();
    private DateTimeOffset? _last;

    public TimeSpan Cooldown { get; init; } = TimeSpan.FromMinutes(10);

    public List<ThresholdAlert> Check(
        DateTimeOffset now,
        IEnumerable<ThresholdRule> rules,
        LineSpeed line,
        IReadOnlyDictionary<string, (double Sent, double Received)> programRates,
        double totalSent,
        double totalReceived)
    {
        // Tempo tornato indietro (orologio del PC corretto): i momenti ricordati finirebbero nel futuro e per tutta la
        // durata del salto nessuna soglia scatterebbe. Si spostano della stessa misura, come per i sensori.
        if (_last is { } before && now < before)
        {
            var jump = now - before;
            foreach (var key in _above.Keys.ToList()) _above[key] += jump;
            foreach (var key in _fired.Keys.ToList()) _fired[key] += jump;
        }
        _last = now;

        var alerts = new List<ThresholdAlert>();
        var active = new HashSet<(ThresholdKind, string)>();
        foreach (var rule in rules.Where(r => r.Enabled && r.Value > 0))
        {
            switch (rule.Kind)
            {
                case ThresholdKind.ProgramUpload:
                case ThresholdKind.ProgramDownload:
                    foreach (var (program, rates) in programRates)
                    {
                        var rate = rule.Kind == ThresholdKind.ProgramUpload ? rates.Sent : rates.Received;
                        Evaluate(rule, program, rate, rule.Value);
                    }
                    break;
                case ThresholdKind.TotalUpload when line.UploadMbps > 0:
                    Evaluate(rule, "", totalSent, LineSpeed.ToBytesPerSecond(line.UploadMbps) * rule.Value / 100);
                    break;
                case ThresholdKind.TotalDownload when line.DownloadMbps > 0:
                    Evaluate(rule, "", totalReceived, LineSpeed.ToBytesPerSecond(line.DownloadMbps) * rule.Value / 100);
                    break;
            }
        }
        foreach (var key in _above.Keys.Where(k => !active.Contains(k)).ToList()) _above.Remove(key);
        foreach (var key in _fired.Keys.Where(k => now - _fired[k] >= Cooldown).ToList()) _fired.Remove(key);
        return alerts;

        void Evaluate(ThresholdRule rule, string program, double rate, double limit)
        {
            if (rate <= limit) return;
            var key = (rule.Kind, program);
            active.Add(key);
            if (!_above.TryGetValue(key, out var since)) _above[key] = since = now;
            if (now - since < TimeSpan.FromSeconds(rule.Seconds)) return;
            if (_fired.TryGetValue(key, out var last) && now - last < Cooldown) return;
            _fired[key] = now;
            alerts.Add(new ThresholdAlert(rule, program.Length == 0 ? null : program, rate, limit, since, now));
        }
    }
}
