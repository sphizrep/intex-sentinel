using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using IntExt.Core;

namespace IntExt.Windows.Firewall;

/// <summary>
/// Blocco diretto dall'app con filtri della Windows Filtering Platform (WFP), il motore su cui lavorano sia il Firewall di
/// Windows sia i firewall di altri prodotti (es. ESET). Serve quando un altro firewall ha preso il posto di quello di Windows:
/// le regole del Firewall di Windows restano nell'elenco ma non sono in vigore, questi filtri sì.
/// <para>
/// Ogni regola dell'app ("IntExtMonitor – Blocca …", "Preventivo …", "Programma …") ha il suo filtro gemello con lo stesso
/// nome, nel sottolivello "IntExtMonitor – Blocco diretto" a priorità massima. I filtri sono "Blocca" non scavalcabili
/// (hard block: un "Consenti" di un altro sottolivello non li annulla) e vivono in una sessione dinamica: Windows li toglie
/// da solo quando il servizio si ferma o viene disinstallato, e il servizio li ricrea all'avvio dalle regole dell'app.
/// Niente driver: solo l'API standard di Windows (fwpuclnt.dll). Richiede l'amministratore (il servizio).
/// </para>
/// </summary>
[SupportedOSPlatform("windows")]
public sealed partial class WfpBlocker : IDisposable
{
    /// <summary>Sottolivello dell'app (fisso, così si riconosce con netsh wfp show filters).</summary>
    public static readonly Guid SubLayerKey = new("7b1f3c52-5d0e-4c7a-9a43-2e8f6b1d4c90");

    public static readonly string SubLayerName = $"{AppIdentity.FirewallRulePrefix} – Blocco diretto";

    private static readonly Guid LayerConnectV4 = new("c38d57d1-05a7-4c33-904f-7fbceee60e82");
    private static readonly Guid LayerConnectV6 = new("4a72393b-319f-44bc-84c3-ba54dcb3b6b4");
    private static readonly Guid LayerRecvAcceptV4 = new("e1cd9fe7-f4b5-4273-96c0-592e487b8650");
    private static readonly Guid LayerRecvAcceptV6 = new("a3b42c97-9f04-4672-b87e-cee9c483257f");
    private static readonly Guid ConditionRemoteAddress = new("b235ae9a-1d64-49b8-a44c-5ff3d9095045");
    private static readonly Guid ConditionAppId = new("d78e1e87-8644-4ea5-9437-d809ecefc971");

    private readonly Lock _lock = new();
    private readonly Dictionary<string, List<ulong>> _filters = new(StringComparer.Ordinal);
    private IntPtr _engine;
    private bool _started;

    /// <summary>Null se i filtri funzionano, altrimenti il motivo (es. servizio non elevato).</summary>
    public string? Problem { get; private set; } = "non avviato";

    /// <summary>Ultimo filtro che non è stato possibile creare o togliere (diagnostica: gli altri restano attivi).</summary>
    public string? LastError { get; private set; }

    /// <summary>Regole dell'app che hanno il filtro gemello attivo.</summary>
    public int Count
    {
        get { lock (_lock) return _filters.Count; }
    }

    public bool Has(string name)
    {
        lock (_lock) return _filters.ContainsKey(name);
    }

    /// <summary>Apre la sessione dinamica e crea il sottolivello. Idempotente; false (con <see cref="Problem"/>) se non riesce.</summary>
    public bool Start()
    {
        lock (_lock)
        {
            if (_started) return true;
            // Attesa delle transazioni: il Firewall di Windows (anche le regole create un attimo prima) e altri prodotti
            // scrivono nel motore con transazioni; senza un'attesa esplicita un filtro può fallire mentre una è in corso.
            var session = new FwpmSession0 { Flags = SessionFlagDynamic, TxnWaitTimeoutInMSec = TxnWaitMs };
            var size = Marshal.SizeOf<FwpmSession0>();
            var sessionPtr = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.StructureToPtr(session, sessionPtr, false);
                var rc = FwpmEngineOpen0(null, RpcCAuthnWinnt, IntPtr.Zero, sessionPtr, out _engine);
                if (rc != 0)
                {
                    Problem = $"impossibile aprire il motore del firewall (errore 0x{rc:X8})";
                    return false;
                }
            }
            finally
            {
                Marshal.FreeHGlobal(sessionPtr);
            }

            var rc2 = AddSubLayer();
            if (rc2 != 0 && rc2 != ErrorAlreadyExists)
            {
                Problem = $"impossibile creare il sottolivello dei filtri (errore 0x{rc2:X8})";
                _ = FwpmEngineClose0(_engine);
                _engine = IntPtr.Zero;
                return false;
            }
            _started = true;
            Problem = null;
            return true;
        }
    }

    /// <summary>
    /// Crea il sottolivello nella sessione di questo oggetto. È un oggetto della sessione dinamica che lo crea per prima:
    /// se un'altra istanza (es. una prova in parallelo) l'aveva creato e poi ha chiuso la sua sessione, sparisce con lei.
    /// </summary>
    private uint AddSubLayer()
    {
        using var strings = new Allocations();
        var sublayer = new FwpmSubLayer0
        {
            SubLayerKey = SubLayerKey,
            DisplayData = new FwpmDisplayData0
            {
                Name = strings.String(SubLayerName),
                Description = strings.String($"Blocchi di {AppIdentity.DisplayName}: tolti da Windows quando il servizio si ferma."),
            },
            Weight = 0xFFFF,
        };
        return FwpmSubLayerAdd0(_engine, ref sublayer, IntPtr.Zero);
    }

    /// <summary>
    /// Crea (o sostituisce) il filtro gemello della regola <paramref name="name"/>: blocca gli indirizzi remoti indicati
    /// (IP, prefissi CIDR o intervalli "primo – ultimo", IPv4 e IPv6), oppure tutto il traffico del programma
    /// <paramref name="program"/>, nella direzione indicata. Le voci non valide o troppo larghe vengono saltate.
    /// </summary>
    public void Set(string name, IReadOnlyCollection<string> remoteAddresses, string? program, bool outbound)
    {
        if (!Start()) return;
        lock (_lock)
        {
            // Un filtro vecchio che Windows non ha tolto resta fra quelli della regola: se ne riprova la rimozione più avanti.
            var ids = RemoveLocked(name) ? [] : _filters[name];
            using var mem = new Allocations();
            IntPtr appId = IntPtr.Zero;
            if (program is not null)
            {
                if (FwpmGetAppIdFromFileName0(program, out appId) != 0 || appId == IntPtr.Zero) return; // programma non trovato
                mem.Track(appId, wfp: true);
            }

            if (program is not null && remoteAddresses.Count == 0)
            {
                var condition = new FwpmFilterCondition0
                {
                    FieldKey = ConditionAppId,
                    MatchType = MatchEqual,
                    Value = new FwpValue0 { Type = DataByteBlob, Pointer = appId },
                };
                foreach (var layer in Layers(outbound, v6: false).Concat(Layers(outbound, v6: true)))
                    if (Add(name, layer, [condition], mem) is { } id) ids.Add(id);
            }
            else
            {
                foreach (var v6 in new[] { false, true })
                {
                    var conditions = remoteAddresses
                        .Select(a => AddressCondition(a, v6, mem))
                        .OfType<FwpmFilterCondition0>()
                        .ToList();
                    if (conditions.Count == 0) continue;
                    if (appId != IntPtr.Zero)
                        conditions.Add(new FwpmFilterCondition0
                        {
                            FieldKey = ConditionAppId, MatchType = MatchEqual,
                            Value = new FwpValue0 { Type = DataByteBlob, Pointer = appId },
                        });
                    foreach (var layer in Layers(outbound, v6))
                        if (Add(name, layer, conditions, mem) is { } id) ids.Add(id);
                }
            }
            if (ids.Count > 0) _filters[name] = ids;
        }
    }

    /// <summary>
    /// Toglie il filtro gemello della regola. False se Windows non l'ha tolto e il blocco è ancora attivo: il filtro resta
    /// nell'elenco, così chi riprova lo ritrova, e il motivo è in <see cref="LastError"/>.
    /// </summary>
    public bool Remove(string name)
    {
        lock (_lock) return RemoveLocked(name);
    }

    private bool RemoveLocked(string name)
    {
        if (!_filters.Remove(name, out var ids) || _engine == IntPtr.Zero) return true;
        var left = new List<ulong>();
        foreach (var id in ids)
        {
            var rc = FwpmFilterDeleteById0(_engine, id);
            // Come alla creazione: un solo nuovo tentativo se una transazione altrui non si è chiusa in tempo.
            if (rc == ErrorTimeout) rc = FwpmFilterDeleteById0(_engine, id);
            if (rc == 0 || rc == ErrorFilterNotFound) continue;
            LastError = $"filtro \"{name}\" non tolto (errore 0x{rc:X8})";
            if (StillActive(rc)) left.Add(id);
        }
        if (left.Count == 0) return true;
        _filters[name] = left;
        return false;
    }

    /// <summary>
    /// Dopo una cancellazione non riuscita il filtro è ancora attivo solo se a rifiutarla è stato il motore del firewall
    /// (codici 0x8032xxxx, o accesso negato). Con ogni altro errore il collegamento al motore è perso, e con la sessione
    /// dinamica Windows ha già tolto anche i filtri.
    /// </summary>
    public static bool StillActive(uint deleteError) =>
        deleteError == ErrorAccessDenied ||
        (deleteError >> 16 == 0x8032 && deleteError is not (ErrorFilterNotFound or ErrorSessionAborted));

    private static IEnumerable<Guid> Layers(bool outbound, bool v6) =>
        [outbound ? (v6 ? LayerConnectV6 : LayerConnectV4) : (v6 ? LayerRecvAcceptV6 : LayerRecvAcceptV4)];

    private ulong? Add(string name, Guid layer, IReadOnlyList<FwpmFilterCondition0> conditions, Allocations mem)
    {
        var conditionSize = Marshal.SizeOf<FwpmFilterCondition0>();
        var array = mem.Alloc(conditionSize * conditions.Count);
        for (var i = 0; i < conditions.Count; i++)
            Marshal.StructureToPtr(conditions[i], array + i * conditionSize, false);
        var filter = new FwpmFilter0
        {
            FilterKey = Guid.NewGuid(),
            DisplayData = new FwpmDisplayData0
            {
                Name = mem.String(name),
                Description = mem.String($"Creato da {AppIdentity.DisplayName} (blocco diretto, gemello della regola del Firewall di Windows con lo stesso nome)."),
            },
            Flags = FilterFlagClearActionRight, // hard block: non scavalcabile da altri sottolivelli
            LayerKey = layer,
            SubLayerKey = SubLayerKey,
            Weight = new FwpValue0 { Type = DataEmpty },
            NumFilterConditions = (uint)conditions.Count,
            FilterCondition = array,
            Action = new FwpmAction0 { Type = ActionBlock },
        };
        var rc = FwpmFilterAdd0(_engine, ref filter, IntPtr.Zero, out var id);
        // Un solo nuovo tentativo: sottolivello sparito con la sessione di un'altra istanza (si ricrea nella nostra),
        // oppure una transazione altrui che non si è chiusa in tempo.
        if ((rc == ErrorSubLayerNotFound && AddSubLayer() is 0 or ErrorAlreadyExists) || rc == ErrorTimeout)
            rc = FwpmFilterAdd0(_engine, ref filter, IntPtr.Zero, out id);
        if (rc != 0)
        {
            LastError = $"filtro \"{name}\" non creato (errore 0x{rc:X8})";
            return null;
        }
        return id;
    }

    /// <summary>Condizione "indirizzo remoto" per la famiglia richiesta, o null se la voce è dell'altra famiglia o non valida.</summary>
    private static FwpmFilterCondition0? AddressCondition(string text, bool v6, Allocations mem)
    {
        if (!TryParseRemote(text, out var first, out var last, out var prefix)) return null;
        if ((first.AddressFamily == AddressFamily.InterNetworkV6) != v6) return null;
        if (prefix is { } p)
        {
            if (!v6)
            {
                if (p == 32)
                    return new FwpmFilterCondition0 { FieldKey = ConditionRemoteAddress, MatchType = MatchEqual,
                        Value = new FwpValue0 { Type = DataUInt32, Pointer = checked((IntPtr)(long)ToUInt32(first)) } };
                var mask = mem.Alloc(8);
                Marshal.WriteInt32(mask, 0, unchecked((int)ToUInt32(first)));
                Marshal.WriteInt32(mask, 4, unchecked((int)(p == 0 ? 0u : uint.MaxValue << (32 - p))));
                return new FwpmFilterCondition0 { FieldKey = ConditionRemoteAddress, MatchType = MatchEqual,
                    Value = new FwpValue0 { Type = DataV4AddrMask, Pointer = mask } };
            }
            var bytes = first.GetAddressBytes();
            if (p == 128)
            {
                var array16 = mem.Alloc(16);
                Marshal.Copy(bytes, 0, array16, 16);
                return new FwpmFilterCondition0 { FieldKey = ConditionRemoteAddress, MatchType = MatchEqual,
                    Value = new FwpValue0 { Type = DataByteArray16, Pointer = array16 } };
            }
            var v6mask = mem.Alloc(17);
            Marshal.Copy(bytes, 0, v6mask, 16);
            Marshal.WriteByte(v6mask, 16, (byte)p);
            return new FwpmFilterCondition0 { FieldKey = ConditionRemoteAddress, MatchType = MatchEqual,
                Value = new FwpValue0 { Type = DataV6AddrMask, Pointer = v6mask } };
        }

        // Intervallo qualsiasi: FWP_RANGE0 con due FWP_VALUE0.
        var range = mem.Alloc(32);
        if (!v6)
        {
            Marshal.WriteInt32(range, 0, DataUInt32);
            Marshal.WriteInt64(range, 8, ToUInt32(first));
            Marshal.WriteInt32(range, 16, DataUInt32);
            Marshal.WriteInt64(range, 24, ToUInt32(last));
        }
        else
        {
            var low = mem.Alloc(16);
            var high = mem.Alloc(16);
            Marshal.Copy(first.GetAddressBytes(), 0, low, 16);
            Marshal.Copy(last.GetAddressBytes(), 0, high, 16);
            Marshal.WriteInt32(range, 0, DataByteArray16);
            Marshal.WriteIntPtr(range, 8, low);
            Marshal.WriteInt32(range, 16, DataByteArray16);
            Marshal.WriteIntPtr(range, 24, high);
        }
        return new FwpmFilterCondition0 { FieldKey = ConditionRemoteAddress, MatchType = MatchRange,
            Value = new FwpValue0 { Type = DataRange, Pointer = range } };
    }

    /// <summary>Più larghi di così non si bloccano mai (protezione contro una voce sbagliata che isolerebbe il PC).</summary>
    public const int MinPrefixV4 = 8, MinPrefixV6 = 16;

    /// <summary>
    /// Legge una voce come la scrive l'app o come la restituisce il Firewall di Windows: "1.2.3.4", "1.2.3.0/24",
    /// "1.2.3.0/255.255.255.0", "2001:db8::/32", "1.2.3.4-1.2.3.9" o "1.2.3.4 – 1.2.3.9". Rifiuta le voci più larghe di
    /// /8 (IPv4) o /16 (IPv6) e quelle non pubbliche nel loro insieme ("*", "LocalSubnet", …).
    /// </summary>
    public static bool TryParseRemote(string text, out IPAddress first, out IPAddress last, out int? prefix)
    {
        first = last = IPAddress.None;
        prefix = null;
        text = text.Trim();
        var dash = text.IndexOfAny(['-', '–']);
        if (dash > 0)
        {
            if (!IPAddress.TryParse(text[..dash].Trim(), out var a) || !IPAddress.TryParse(text[(dash + 1)..].Trim(), out var b)) return false;
            (a, b) = (Normalize(a), Normalize(b));
            if (a.AddressFamily != b.AddressFamily) return false;
            var bits = a.AddressFamily == AddressFamily.InterNetwork ? 32 : 128;
            if (Compare(a, b) > 0 || CommonPrefix(a, b) < (bits == 32 ? MinPrefixV4 : MinPrefixV6)) return false;
            (first, last) = (a, b);
            return true;
        }
        var slash = text.IndexOf('/');
        var addressText = slash > 0 ? text[..slash] : text;
        if (!IPAddress.TryParse(addressText, out var ip)) return false;
        ip = Normalize(ip);
        var max = ip.AddressFamily == AddressFamily.InterNetwork ? 32 : 128;
        var length = max;
        if (slash > 0)
        {
            var suffix = text[(slash + 1)..];
            if (IPAddress.TryParse(suffix, out var mask) && suffix.Contains('.') && ip.AddressFamily == AddressFamily.InterNetwork)
            {
                var m = ToUInt32(mask);
                length = System.Numerics.BitOperations.PopCount(m);
                if (length > 0 && m != uint.MaxValue << (32 - length)) return false; // maschera non contigua
            }
            else if (!int.TryParse(suffix, out length) || length < 0 || length > max) return false;
        }
        if (length < (max == 32 ? MinPrefixV4 : MinPrefixV6)) return false;
        var bytes = ip.GetAddressBytes();
        for (var i = length; i < max; i++) bytes[i / 8] &= (byte)~(0x80 >> (i % 8)); // indirizzo di rete
        first = new IPAddress(bytes);
        var lastBytes = first.GetAddressBytes();
        for (var i = length; i < max; i++) lastBytes[i / 8] |= (byte)(0x80 >> (i % 8));
        last = new IPAddress(lastBytes);
        prefix = length;
        return true;
    }

    private static IPAddress Normalize(IPAddress a) => a.IsIPv4MappedToIPv6 ? a.MapToIPv4() : a;

    private static uint ToUInt32(IPAddress a)
    {
        var b = a.GetAddressBytes();
        return (uint)(b[0] << 24 | b[1] << 16 | b[2] << 8 | b[3]);
    }

    private static int Compare(IPAddress a, IPAddress b)
    {
        var (x, y) = (a.GetAddressBytes(), b.GetAddressBytes());
        for (var i = 0; i < x.Length; i++)
            if (x[i] != y[i]) return x[i].CompareTo(y[i]);
        return 0;
    }

    private static int CommonPrefix(IPAddress a, IPAddress b)
    {
        var (x, y) = (a.GetAddressBytes(), b.GetAddressBytes());
        var n = 0;
        while (n < x.Length * 8 && ((x[n / 8] >> (7 - n % 8)) & 1) == ((y[n / 8] >> (7 - n % 8)) & 1)) n++;
        return n;
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _filters.Clear();
            if (_engine != IntPtr.Zero) _ = FwpmEngineClose0(_engine); // sessione dinamica: Windows toglie i filtri
            _engine = IntPtr.Zero;
            _started = false;
            Problem = "fermato";
        }
    }

    /// <summary>Memoria non gestita da liberare alla fine di una chiamata.</summary>
    private sealed class Allocations : IDisposable
    {
        private readonly List<(IntPtr Ptr, bool Wfp)> _items = new();

        public IntPtr Alloc(int size)
        {
            var p = Marshal.AllocHGlobal(size);
            for (var i = 0; i < size; i++) Marshal.WriteByte(p, i, 0);
            _items.Add((p, false));
            return p;
        }

        public IntPtr String(string s)
        {
            var p = Marshal.StringToHGlobalUni(s);
            _items.Add((p, false));
            return p;
        }

        public void Track(IntPtr p, bool wfp) => _items.Add((p, wfp));

        public void Dispose()
        {
            foreach (var (p, wfp) in _items)
            {
                if (wfp)
                {
                    var copy = p;
                    FwpmFreeMemory0(ref copy);
                }
                else Marshal.FreeHGlobal(p);
            }
            _items.Clear();
        }
    }

    // ---------- Interop (fwpuclnt.dll), strutture x64 come in fwpmtypes.h ----------

    private const uint RpcCAuthnWinnt = 10;
    private const uint SessionFlagDynamic = 0x1;
    private const uint FilterFlagClearActionRight = 0x8;
    private const uint ActionBlock = 0x1001; // FWP_ACTION_BLOCK = 0x1 | FWP_ACTION_FLAG_TERMINATING
    private const uint ErrorAlreadyExists = 0x80320009; // FWP_E_ALREADY_EXISTS
    private const uint ErrorSubLayerNotFound = 0x80320007; // FWP_E_SUBLAYER_NOT_FOUND
    private const uint ErrorAccessDenied = 5;
    private const uint ErrorFilterNotFound = 0x80320003; // FWP_E_FILTER_NOT_FOUND
    private const uint ErrorSessionAborted = 0x80320010; // FWP_E_SESSION_ABORTED
    private const uint ErrorTimeout = 0x80320012; // FWP_E_TIMEOUT
    private const uint TxnWaitMs = 5000;
    private const int MatchEqual = 0, MatchRange = 5;
    private const int DataEmpty = 0, DataUInt32 = 3, DataByteArray16 = 11, DataByteBlob = 12,
        DataV4AddrMask = 0x100, DataV6AddrMask = 0x101, DataRange = 0x102;

    [StructLayout(LayoutKind.Sequential)]
    private struct FwpmDisplayData0
    {
        public IntPtr Name;
        public IntPtr Description;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FwpByteBlob
    {
        public uint Size;
        public IntPtr Data;
    }

    /// <summary>FWP_VALUE0 e FWP_CONDITION_VALUE0: tipo e unione a 8 byte (valore o puntatore).</summary>
    [StructLayout(LayoutKind.Explicit, Size = 16)]
    private struct FwpValue0
    {
        [FieldOffset(0)] public int Type;
        [FieldOffset(8)] public IntPtr Pointer;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FwpmFilterCondition0
    {
        public Guid FieldKey;
        public int MatchType;
        public FwpValue0 Value;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FwpmAction0
    {
        public uint Type;
        public Guid FilterType;
    }

    [StructLayout(LayoutKind.Explicit, Size = 16)]
    private struct ContextUnion
    {
        [FieldOffset(0)] public ulong RawContext;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FwpmFilter0
    {
        public Guid FilterKey;
        public FwpmDisplayData0 DisplayData;
        public uint Flags;
        public IntPtr ProviderKey;
        public FwpByteBlob ProviderData;
        public Guid LayerKey;
        public Guid SubLayerKey;
        public FwpValue0 Weight;
        public uint NumFilterConditions;
        public IntPtr FilterCondition;
        public FwpmAction0 Action;
        public ContextUnion Context;
        public IntPtr Reserved;
        public ulong FilterId;
        public FwpValue0 EffectiveWeight;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FwpmSession0
    {
        public Guid SessionKey;
        public FwpmDisplayData0 DisplayData;
        public uint Flags;
        public uint TxnWaitTimeoutInMSec;
        public uint ProcessId;
        public IntPtr Sid;
        public IntPtr Username;
        public int KernelMode;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FwpmSubLayer0
    {
        public Guid SubLayerKey;
        public FwpmDisplayData0 DisplayData;
        public uint Flags;
        public IntPtr ProviderKey;
        public FwpByteBlob ProviderData;
        public ushort Weight;
    }

    [LibraryImport("fwpuclnt.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint FwpmEngineOpen0(string? serverName, uint authnService, IntPtr authIdentity, IntPtr session, out IntPtr engineHandle);

    [LibraryImport("fwpuclnt.dll")]
    private static partial uint FwpmEngineClose0(IntPtr engineHandle);

    [LibraryImport("fwpuclnt.dll")]
    private static partial uint FwpmSubLayerAdd0(IntPtr engineHandle, ref FwpmSubLayer0 subLayer, IntPtr sd);

    [LibraryImport("fwpuclnt.dll")]
    private static partial uint FwpmFilterAdd0(IntPtr engineHandle, ref FwpmFilter0 filter, IntPtr sd, out ulong id);

    [LibraryImport("fwpuclnt.dll")]
    private static partial uint FwpmFilterDeleteById0(IntPtr engineHandle, ulong id);

    [LibraryImport("fwpuclnt.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint FwpmGetAppIdFromFileName0(string fileName, out IntPtr appId);

    [LibraryImport("fwpuclnt.dll")]
    private static partial void FwpmFreeMemory0(ref IntPtr p);

    /// <summary>Dimensioni delle strutture (per i test: devono coincidere con quelle di Windows x64).</summary>
    public static (int Filter, int Condition, int Session, int SubLayer) Sizes() =>
        (Marshal.SizeOf<FwpmFilter0>(), Marshal.SizeOf<FwpmFilterCondition0>(), Marshal.SizeOf<FwpmSession0>(), Marshal.SizeOf<FwpmSubLayer0>());
}
