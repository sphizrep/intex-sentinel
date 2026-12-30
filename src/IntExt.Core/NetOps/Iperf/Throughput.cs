using System.Globalization;
using System.Net;

namespace IntExt.Core.NetOps.Iperf;

/// <summary>
/// Una prova di throughput chiesta dall'utente. Reverse = il server manda e questo PC riceve (iperf3 -R).
/// PairingCode: il codice di 6 cifre mostrato da un altro InteX in «Ricevi test» (null verso un iperf3 normale).
/// </summary>
public sealed record ThroughputRequest(IPAddress Address, int Port = IperfWire.DefaultPort, bool Udp = false, bool Reverse = false,
    int Seconds = 10, int Streams = 1, long UdpBitsPerSecond = 100_000_000, string? PairingCode = null)
{
    /// <summary>Memoria (byte) che il server deve usare per ogni connessione, come iperf3 -w; 0 = quella che sceglie da sé.</summary>
    public int Window { get; init; }

    public const int MaxSeconds = 60;
    public const int MaxStreams = 16;

    /// <summary>Opzioni in una riga, per il registro ("TCP · PC → server · 10 s · 4 flussi").</summary>
    public string OptionsText => (Udp ? $"UDP {IperfWire.Mbps(UdpBitsPerSecond).Replace(" Mbit/s", "", StringComparison.Ordinal)} Mbit/s" : "TCP") +
                                 (Reverse ? L.T("throughput.receive") : L.T("throughput.send")) + $" · {Seconds} s" + (Streams > 1 ? L.T("throughput.streams", Streams) : "");
}

/// <summary>Un secondo della prova: velocità misurata su questo PC (byte mandati o ricevuti in quel secondo).</summary>
public sealed record ThroughputSample(int Second, double BitsPerSecond);

/// <summary>
/// Esito di una prova di throughput, salvato nel registro degli Strumenti. Mbps è la velocità media misurata da chi riceve
/// (il server se questo PC manda, questo PC se riceve), come la riga «receiver» di iperf3.
/// </summary>
public sealed class ThroughputResult
{
    public bool Udp { get; set; }
    public bool Reverse { get; set; }
    public int Seconds { get; set; }
    public int Streams { get; set; } = 1;
    public int Port { get; set; } = IperfWire.DefaultPort;
    public double UdpMbps { get; set; }
    /// <summary>Etichetta scelta dall'utente (es. "camera", "salotto via Wi-Fi").</summary>
    public string? Label { get; set; }
    /// <summary>"iperf3" oppure "InteX · NOME-PC" se l'altra parte è un InteX in «Ricevi test».</summary>
    public string? Peer { get; set; }
    /// <summary>True se la prova l'ha lanciata l'altro PC verso questo («Ricevi test»).</summary>
    public bool Received { get; set; }

    /// <summary>Nome del dispositivo all'altro capo (nome del PC dichiarato da InteX, o quello in Rete di casa); null nelle prove fino alla 1.1.2.</summary>
    public string? DeviceName { get; set; }

    /// <summary>MAC del dispositivo all'altro capo, se è tra i Dispositivi della Rete di casa: lo riconosce anche se cambia IP.</summary>
    public string? DeviceMac { get; set; }

    public double Mbps { get; set; }
    public double PeakMbps { get; set; }
    public double MinMbps { get; set; }
    public long Bytes { get; set; }
    public double DurationSeconds { get; set; }
    public double? JitterMs { get; set; }
    public long? LostPackets { get; set; }
    public long? Packets { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public double? LossPercent => Packets is > 0 && LostPackets is { } lost ? Math.Clamp(lost * 100.0 / Packets.Value, 0, 100) : null;
    /// <summary>Velocità di ogni secondo (Mbit/s) misurata su questo PC, per il grafico della prova riaperta.</summary>
    public double[] PerSecond { get; set; } = [];

    [System.Text.Json.Serialization.JsonIgnore]
    public string Summary
    {
        get
        {
            var it = L.Culture;
            // Picco solo se ci sono i secondi: le prove ricevute fino alla 1.1.0 non li salvavano (era «picco 0,0»).
            var text = IperfWire.FormatMbps(Mbps) + (Udp || PerSecond.Length == 0 ? "" : L.T("throughput.peak", IperfWire.FormatMbps(PeakMbps)));
            if (Udp && JitterMs is { } j) text += $" · jitter {j.ToString(j < 10 ? "0.00" : "0.0", it)} ms";
            if (Udp && LossPercent is { } l) text += L.T("throughput.lost", l.ToString("0.##", it));
            return text;
        }
    }

    [System.Text.Json.Serialization.JsonIgnore]
    public string OptionsText => new ThroughputRequest(IPAddress.Loopback, Port, Udp, Reverse, Seconds, Streams, (long)(UdpMbps * 1e6)).OptionsText +
                                 (Received ? L.T("throughput.received") : "");
}

/// <summary>Perché una prova non è partita: chi ha più server o più porte sa se conviene provarne un'altra.</summary>
public enum ThroughputFailure { Other, Busy, Refused, Unreachable }

/// <summary>Errore di una prova di throughput, già scritto per l'utente.</summary>
public sealed class ThroughputException(string message, Exception? inner = null) : Exception(message, inner)
{
    public ThroughputFailure Failure { get; init; }
}
