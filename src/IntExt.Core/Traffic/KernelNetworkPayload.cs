using System.Buffers.Binary;
using System.Net;

namespace IntExt.Core.Traffic;

/// <summary>
/// Campi iniziali degli eventi di invio/ricezione del provider Microsoft-Windows-Kernel-Network, letti dai byte grezzi
/// (così non dipendiamo dalla decodifica del manifest): PID, size, daddr, saddr, dport, sport.
/// Indirizzi e porte sono in ordine di rete; PID e size nell'ordine nativo (little-endian).
/// </summary>
public readonly record struct KernelNetworkPayload(
    int ProcessId, int Size, IPAddress Destination, IPAddress Source, int DestinationPort, int SourcePort)
{
    /// <param name="allowEmpty">True per gli eventi di connessione (tentativo, accettazione, chiusura), che non portano byte.</param>
    public static bool TryParse(ReadOnlySpan<byte> data, bool ipv6, out KernelNetworkPayload payload, bool allowEmpty = false)
    {
        payload = default;
        var addressSize = ipv6 ? 16 : 4;
        var needed = 8 + 2 * addressSize + 4;
        if (data.Length < needed) return false;
        var pid = BinaryPrimitives.ReadInt32LittleEndian(data);
        var size = BinaryPrimitives.ReadInt32LittleEndian(data[4..]);
        if (size <= 0 && !allowEmpty) return false;
        if (pid < 0) return false;
        var daddr = new IPAddress(data.Slice(8, addressSize));
        var saddr = new IPAddress(data.Slice(8 + addressSize, addressSize));
        var dport = BinaryPrimitives.ReadUInt16BigEndian(data[(8 + 2 * addressSize)..]);
        var sport = BinaryPrimitives.ReadUInt16BigEndian(data[(10 + 2 * addressSize)..]);
        payload = new KernelNetworkPayload(pid, size, daddr, saddr, dport, sport);
        return true;
    }
}
