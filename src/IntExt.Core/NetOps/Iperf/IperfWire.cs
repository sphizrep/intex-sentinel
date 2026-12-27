using System.Buffers.Binary;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace IntExt.Core.NetOps.Iperf;

/// <summary>
/// Il protocollo di iperf3 (ESnet, licenza BSD) riscritto in C#: stati del canale di controllo, «cookie» di 37 byte,
/// parametri e risultati in JSON preceduti dalla lunghezza, intestazione dei pacchetti UDP. Così l'app parla con un
/// <c>iperf3 -s</c> qualunque (e un <c>iperf3 -c</c> qualunque parla con «Ricevi test») senza portarsi dietro iperf3.exe.
/// Riferimento: src/iperf_api.c, iperf_udp.c, iperf_client_api.c del progetto esnet/iperf.
/// </summary>
public static class IperfWire
{
    public const int DefaultPort = 5201;
    public const int CookieSize = 37;
    public const int TcpBlockSize = 128 * 1024;
    public const int UdpBlockSize = 1460;
    /// <summary>Testo JSON più lungo accettato dall'altra parte (i risultati di iperf3 stanno in pochi KB).</summary>
    public const int MaxJsonBytes = 1 << 20;

    // Stati del canale di controllo (un byte con segno).
    public const sbyte TestStart = 1, TestRunning = 2, TestEnd = 4, ParamExchange = 9, CreateStreams = 10, ServerTerminate = 11,
        ClientTerminate = 12, ExchangeResults = 13, DisplayResults = 14, IperfStart = 15, IperfDone = 16, AccessDenied = -1, ServerError = -2;

    // Codici di errore di iperf3 usati qui (i_errno).
    public const int ErrDuration = 5, ErrStreams = 6, ErrBlockSize = 7, ErrUnimplemented = 13, ErrUdpBlockSize = 20, ErrAuth = 142;

    /// <summary>Messaggio UDP di «connessione» del client e risposta del server, come li scrive iperf3 su un PC little-endian.</summary>
    public const int UdpConnectMsg = 0x36373839, UdpConnectReply = 0x39383736, LegacyUdpConnectReply = 987654321;

    private const string CookieAlphabet = "abcdefghijklmnopqrstuvwxyz234567";

    /// <summary>
    /// Cookie come lo crea iperf3: 36 caratteri casuali dell'alfabeto base32 e lo zero finale. Con un codice di abbinamento
    /// comincia con <see cref="IperfPairing.CookiePrefix"/>, così l'altro InteX sa che può chiederlo; il codice non c'è dentro.
    /// </summary>
    public static byte[] MakeCookie(bool pairing = false)
    {
        var text = new char[CookieSize - 1];
        var random = RandomNumberGenerator.GetBytes(text.Length);
        for (var i = 0; i < text.Length; i++) text[i] = CookieAlphabet[random[i] & 31];
        if (pairing) IperfPairing.CookiePrefix.CopyTo(text);
        var bytes = new byte[CookieSize];
        Encoding.ASCII.GetBytes(text, 0, text.Length, bytes, 0);
        return bytes;
    }

    /// <summary>Codice di abbinamento di 6 cifre, mostrato dal PC che riceve.</summary>
    public static string NewPairingCode() => RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("000000", CultureInfo.InvariantCulture);

    /// <summary>Solo le cifre ("482 913" = "482913").</summary>
    public static string NormalizeCode(string? code) => new((code ?? "").Where(char.IsAsciiDigit).ToArray());

    public static bool IsValidCode(string? code) => NormalizeCode(code).Length == 6;

    /// <summary>"482913" → "482 913", più facile da leggere e dettare.</summary>
    public static string ShowCode(string code) => code.Length == 6 ? code[..3] + " " + code[3..] : code;

    // ---------------- Parametri ----------------

    /// <summary>Parametri della prova (il client li manda al server dopo PARAM_EXCHANGE).</summary>
    public static string ParamsJson(ThroughputRequest r)
    {
        var o = new JsonObject();
        if (r.Udp) o["udp"] = true; else o["tcp"] = true;
        o["omit"] = 0;
        if (int.TryParse(Environment.GetEnvironmentVariable("INTEX_WINDOW"), out var win) && win > 0) o["window"] = win;
        o["time"] = r.Seconds;
        o["num"] = 0;
        o["blockcount"] = 0;
        o["parallel"] = r.Streams;
        if (r.Reverse) o["reverse"] = true;
        o["len"] = r.Udp ? UdpBlockSize : TcpBlockSize;
        // In iperf3 la velocità UDP vale per ogni flusso: si divide quella totale scelta dall'utente.
        if (r.Udp) o["bandwidth"] = Math.Max(1, r.UdpBitsPerSecond / r.Streams);
        o["pacing_timer"] = 1000;
        o["client_version"] = "3.16";
        return o.ToJsonString();
    }

    /// <summary>Parametri ricevuti da un client (lato «Ricevi test»).</summary>
    public sealed record ServerParams(bool Udp, bool Reverse, bool Bidirectional, int Seconds, int Streams, int BlockSize, long BitsPerSecond);

    public static ServerParams ParseParams(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        bool Flag(string name) => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
        long Number(string name, long fallback, long max = int.MaxValue) =>
            root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d) ? (long)Within(d, -1, max) : fallback;
        var udp = Flag("udp");
        return new ServerParams(udp, Flag("reverse"), Flag("bidirectional"), (int)Number("time", 10), (int)Number("parallel", 1),
            (int)Number("len", udp ? UdpBlockSize : TcpBlockSize), Math.Max(0, Number("bandwidth", udp ? 1_000_000 : 0, MaxBitsPerSecond)));
    }

    // ---------------- Risultati ----------------

    /// <summary>Totali di un flusso, come li scambiano client e server a fine prova.</summary>
    public sealed record StreamTotals(int Id, long Bytes, double JitterSeconds, long Errors, long Packets, double Seconds);

    // I numeri arrivano dall'altro PC: «1e999» diventerebbe infinito, che non si può salvare nel registro, e totali enormi
    // sommati uscirebbero dai limiti. Una prova vera sta molto sotto questi valori.
    private const long MaxTotal = 1L << 50, MaxBitsPerSecond = 1L << 40;
    private const double MaxSeconds = 86_400;
    private const int MaxResultStreams = 128;

    private static double Within(double value, double min, double max) => double.IsNaN(value) ? min : Math.Clamp(value, min, max);

    /// <summary>I risultati di una parte. <paramref name="sender"/>: questa parte ha mandato i dati.</summary>
    public static string ResultsJson(bool sender, IEnumerable<StreamTotals> streams)
    {
        var list = new JsonArray();
        foreach (var s in streams)
        {
            list.Add(new JsonObject
            {
                ["id"] = s.Id, ["bytes"] = s.Bytes, ["retransmits"] = -1, ["jitter"] = s.JitterSeconds, ["errors"] = s.Errors,
                ["omitted_errors"] = 0, ["packets"] = s.Packets, ["omitted_packets"] = 0, ["start_time"] = 0, ["end_time"] = s.Seconds,
            });
        }
        return new JsonObject
        {
            ["cpu_util_total"] = 0, ["cpu_util_user"] = 0, ["cpu_util_system"] = 0,
            ["sender_has_retransmits"] = sender ? 0 : -1, ["streams"] = list,
        }.ToJsonString();
    }

    public static IReadOnlyList<StreamTotals> ParseResults(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var list = new List<StreamTotals>();
        if (!doc.RootElement.TryGetProperty("streams", out var streams) || streams.ValueKind != JsonValueKind.Array) return list;
        foreach (var s in streams.EnumerateArray())
        {
            if (list.Count >= MaxResultStreams) break;
            if (s.ValueKind != JsonValueKind.Object) continue;
            double N(string name, double max) => s.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d) ? Within(d, 0, max) : 0;
            list.Add(new StreamTotals((int)N("id", int.MaxValue), (long)N("bytes", MaxTotal), N("jitter", MaxSeconds), (long)N("errors", MaxTotal),
                (long)N("packets", MaxTotal), Math.Max(0, N("end_time", MaxSeconds) - N("start_time", MaxSeconds))));
        }
        return list;
    }

    /// <summary>Numeri dei flussi come li assegna iperf3: 1, poi 3, 4, 5… (una stranezza storica che client e server devono rispettare).</summary>
    public static int StreamId(int index) => index == 0 ? 1 : index + 2;

    // ---------------- Pacchetti UDP ----------------

    /// <summary>Scrive l'intestazione del pacchetto UDP: secondi e microsecondi dell'invio, numero del pacchetto (32 bit).</summary>
    public static void WriteUdpHeader(Span<byte> packet, DateTimeOffset sent, uint count)
    {
        var unix = sent.ToUnixTimeMilliseconds();
        var micros = (sent.UtcTicks % TimeSpan.TicksPerSecond) / 10;
        BinaryPrimitives.WriteUInt32BigEndian(packet, (uint)(unix / 1000));
        BinaryPrimitives.WriteUInt32BigEndian(packet[4..], (uint)micros);
        BinaryPrimitives.WriteUInt32BigEndian(packet[8..], count);
    }

    /// <summary>Legge l'intestazione: momento dell'invio (secondi Unix con decimali) e numero del pacchetto.</summary>
    public static (double SentSeconds, long Count) ReadUdpHeader(ReadOnlySpan<byte> packet) =>
        (BinaryPrimitives.ReadUInt32BigEndian(packet) + BinaryPrimitives.ReadUInt32BigEndian(packet[4..]) / 1e6,
         BinaryPrimitives.ReadUInt32BigEndian(packet[8..]));

    public static double UnixSeconds(DateTimeOffset t) => (t.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) / (double)TimeSpan.TicksPerSecond;

    public static byte[] Int32Bytes(int value)
    {
        var b = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(b, value);
        return b;
    }

    // ---------------- Messaggi ----------------

    /// <summary>Errore del server iperf3 in parole semplici.</summary>
    public static string ServerErrorText(int code) => code switch
    {
        ErrAuth => "il PC che riceve ha rifiutato il codice di abbinamento. Controlla le 6 cifre e che tutti e due i PC abbiano InteX 1.2.8 o successivo",
        ErrDuration => "durata non accettata dal server",
        ErrStreams => "troppi flussi paralleli per il server",
        ErrBlockSize or ErrUdpBlockSize => "dimensione dei pacchetti non accettata dal server",
        ErrUnimplemented => "il server non supporta questa modalità",
        _ => $"il server ha risposto con l'errore iperf3 n. {code}",
    };

    public static string Mbps(double bitsPerSecond) => FormatMbps(bitsPerSecond / 1e6);

    /// <summary>"942 Mbit/s", "38,4 Mbit/s", "1,25 Gbit/s".</summary>
    public static string FormatMbps(double mbps)
    {
        var it = CultureInfo.GetCultureInfo("it-IT");
        if (mbps >= 1000) return (mbps / 1000).ToString("0.00", it) + " Gbit/s";
        return (mbps >= 100 ? mbps.ToString("0", it) : mbps.ToString("0.0", it)) + " Mbit/s";
    }

    /// <summary>Indirizzi permessi: solo la rete di casa e questo PC (stessa regola dell'analisi delle porte).</summary>
    public static bool IsAllowedPeer(IPAddress address) => NetTarget.ScopeOf(address) is TargetScope.Local or TargetScope.Loopback;
}

/// <summary>
/// Jitter e pacchetti persi di un flusso UDP, calcolati come iperf3 (RFC 1889: media mobile delle differenze dei tempi di
/// transito; un buco nella numerazione conta come perso, un pacchetto fuori ordine ne restituisce uno).
/// </summary>
public sealed class UdpReceiveStats
{
    private double _prevTransit;
    private bool _first = true;

    public long HighestCount { get; private set; }
    public long Lost { get; private set; }
    public long OutOfOrder { get; private set; }
    public long Received { get; private set; }
    public double JitterSeconds { get; private set; }

    public void Add(long count, double sentSeconds, double arrivalSeconds)
    {
        Received++;
        if (count >= HighestCount + 1)
        {
            if (count > HighestCount + 1) Lost += count - 1 - HighestCount;
            HighestCount = count;
        }
        else
        {
            OutOfOrder++;
            if (Lost > 0) Lost--;
        }
        var transit = arrivalSeconds - sentSeconds;
        if (_first) { _prevTransit = transit; _first = false; }
        var d = Math.Abs(transit - _prevTransit);
        _prevTransit = transit;
        JitterSeconds += (d - JitterSeconds) / 16.0;
    }
}
