using System.Buffers.Binary;
using System.Text;
using System.Text.RegularExpressions;

namespace IntExt.Core.Hardware;

/// <summary>Un banco di memoria letto dalle tabelle SMBIOS del firmware.</summary>
public sealed record MemoryModule(long SizeMb, string? Type, int SpeedMts, string? Manufacturer, string? PartNumber);

/// <summary>
/// Nomi leggibili dei componenti (modello del processore, tipo e velocità della memoria) per le intestazioni dei grafici.
/// Solo testo: la lettura vera (registro, firmware) è in IntExt.Windows.
/// </summary>
public static partial class HardwareNames
{
    /// <summary>"Intel(R) Core(TM) Ultra 7 265K" → "Intel Core Ultra 7 265K"; "AMD Ryzen 7 5800X 8-Core Processor" → "AMD Ryzen 7 5800X".</summary>
    public static string? CleanCpu(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var s = raw.Replace("(R)", "", StringComparison.OrdinalIgnoreCase).Replace("(TM)", "", StringComparison.OrdinalIgnoreCase);
        s = CpuNoise().Replace(s, " ");
        s = Spaces().Replace(s, " ").Trim();
        return s.Length == 0 ? null : s;
    }

    /// <summary>
    /// Nome corto della scheda video per legende e riquadri: "NVIDIA GeForce RTX 3060 Ti" → "RTX 3060 Ti",
    /// "Intel(R) Arc(TM) 140V GPU" → "Intel Arc 140V GPU", "AMD Radeon(TM) RX 6600" → "Radeon RX 6600"; al massimo 28 caratteri.
    /// Gli spazi si ricompattano: tolti i marchi restavano due spazi di fila ("AMD Radeon (TM) Graphics").
    /// </summary>
    public static string ShortGpu(string name)
    {
        var s = name.Replace("(R)", "", StringComparison.OrdinalIgnoreCase).Replace("(TM)", "", StringComparison.OrdinalIgnoreCase);
        s = Spaces().Replace(s, " ").Trim();
        if (s.StartsWith("NVIDIA GeForce ", StringComparison.OrdinalIgnoreCase)) s = s["NVIDIA GeForce ".Length..];
        else if (s.StartsWith("AMD Radeon", StringComparison.OrdinalIgnoreCase)) s = s["AMD ".Length..];
        return s.Length > 28 ? s[..28].TrimEnd() + "…" : s;
    }

    [GeneratedRegex(@"\b\d+-Core Processor\b|\bProcessor\b|\bCPU\b|@\s*[\d.,]+\s*GHz", RegexOptions.IgnoreCase)]
    private static partial Regex CpuNoise();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    /// <summary>
    /// Banchi di memoria installati, dai dati SMBIOS grezzi di Windows (GetSystemFirmwareTable 'RSMB':
    /// 8 byte d'intestazione e poi la tabella). Le strutture di tipo 17 sono i banchi; quelli vuoti sono saltati.
    /// </summary>
    public static List<MemoryModule> MemoryModules(byte[] raw)
    {
        var modules = new List<MemoryModule>();
        if (raw.Length < 8) return modules;
        var end = 8 + (int)Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(4)), (uint)(raw.Length - 8));
        var i = 8;
        while (i + 4 <= end)
        {
            int type = raw[i], length = raw[i + 1];
            if (length < 4 || i + length > end) break;

            // Dopo la parte fissa: stringhe terminate da zero, la sezione finisce con un altro zero.
            var strings = new List<string>();
            var j = i + length;
            if (j + 1 < end && raw[j] == 0 && raw[j + 1] == 0) j += 2;
            else
                while (j < end)
                {
                    var start = j;
                    while (j < end && raw[j] != 0) j++;
                    strings.Add(Encoding.ASCII.GetString(raw, start, j - start));
                    j++;
                    if (j < end && raw[j] == 0) { j++; break; }
                }

            if (type == 17 && length >= 0x17 && Module(raw.AsSpan(i, length).ToArray(), strings) is { } module) modules.Add(module);
            if (type == 127) break; // fine tabella
            i = j;
        }
        return modules;
    }

    private static MemoryModule? Module(byte[] s, List<string> strings)
    {
        ushort Word(int at) => at + 2 <= s.Length ? BinaryPrimitives.ReadUInt16LittleEndian(s.AsSpan(at)) : (ushort)0;
        uint Dword(int at) => at + 4 <= s.Length ? BinaryPrimitives.ReadUInt32LittleEndian(s.AsSpan(at)) : 0;
        string? Text(int at)
        {
            if (at >= s.Length || s[at] == 0 || s[at] > strings.Count) return null;
            var t = strings[s[at] - 1].Trim();
            return t.Length == 0 || t.Trim('0', ' ').Length == 0 ||
                   t.Equals("Unknown", StringComparison.OrdinalIgnoreCase) || t.Equals("Undefined", StringComparison.OrdinalIgnoreCase) ||
                   t.StartsWith("NO DIMM", StringComparison.OrdinalIgnoreCase)
                ? null : t;
        }

        var size = Word(0x0C);
        if (size == 0) return null; // banco vuoto
        long sizeMb = size switch
        {
            0xFFFF => 0,
            0x7FFF => Dword(0x1C) & 0x7FFFFFFF,
            _ when (size & 0x8000) != 0 => (size & 0x7FFF) / 1024,
            _ => size,
        };
        // Velocità configurata (quella a cui gira davvero), altrimenti quella massima del banco.
        int Speed(int at, int extendedAt)
        {
            var v = Word(at);
            return v == 0xFFFF ? (int)Dword(extendedAt) : v;
        }
        var speed = Speed(0x20, 0x58);
        if (speed == 0) speed = Speed(0x15, 0x54);
        return new MemoryModule(sizeMb, TypeName(s.Length > 0x12 ? s[0x12] : (byte)0), speed, Text(0x17), Text(0x1A));
    }

    /// <summary>Nome del tipo di memoria SMBIOS (campo "Memory Type").</summary>
    public static string? TypeName(byte code) => code switch
    {
        0x12 => "DDR",
        0x13 => "DDR2",
        0x18 => "DDR3",
        0x1A => "DDR4",
        0x1B => "LPDDR",
        0x1C => "LPDDR2",
        0x1D => "LPDDR3",
        0x1E => "LPDDR4",
        0x22 => "DDR5",
        0x23 => "LPDDR5",
        _ => null,
    };

    /// <summary>"DDR5 · 6000 MT/s · 2 × 16 GB" (le parti sconosciute sono omesse; null se non c'è niente da dire).</summary>
    public static string? MemorySummary(IReadOnlyList<MemoryModule> modules)
    {
        if (modules.Count == 0) return null;
        var parts = new List<string>();
        if (modules.Select(m => m.Type).Where(t => t is not null).GroupBy(t => t).MaxBy(g => g.Count())?.Key is { } type) parts.Add(type);
        var speeds = modules.Select(m => m.SpeedMts).Where(v => v > 0).ToList();
        if (speeds.Count > 0) parts.Add($"{speeds.Min()} MT/s");
        var sizes = modules.Where(m => m.SizeMb > 0).Select(m => m.SizeMb).ToList();
        if (sizes.Count > 0)
        {
            static string Gb(long mb) => mb % 1024 == 0 ? $"{mb / 1024} GB" : $"{mb / 1024.0:0.#} GB".Replace('.', ',');
            parts.Add(sizes.Count > 1 && sizes.Distinct().Count() == 1 ? $"{sizes.Count} × {Gb(sizes[0])}"
                : sizes.Count == 1 ? Gb(sizes[0])
                : L.T("hardware-names.in-modules", Gb(sizes.Sum()), sizes.Count));
        }
        return parts.Count == 0 ? null : string.Join(" · ", parts);
    }

    /// <summary>Numero del disco fisico da un'istanza dei contatori PhysicalDisk ("0 C:" → 0); null se non c'è.</summary>
    public static int? DiskNumber(string? instance)
    {
        if (string.IsNullOrWhiteSpace(instance)) return null;
        var digits = new string(instance.TakeWhile(char.IsDigit).ToArray());
        return int.TryParse(digits, out var n) ? n : null;
    }

    /// <summary>Lettere delle unità di un'istanza PhysicalDisk ("0 C: D:" → "C: D:"), vuoto se non ce ne sono.</summary>
    public static string DiskLetters(string? instance)
    {
        if (string.IsNullOrWhiteSpace(instance)) return "";
        var space = instance.IndexOf(' ');
        return space < 0 ? "" : instance[(space + 1)..].Trim();
    }
}
