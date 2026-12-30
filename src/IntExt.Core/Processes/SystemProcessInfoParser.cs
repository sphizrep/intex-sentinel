using System.Buffers.Binary;
using System.Text;

namespace IntExt.Core.Processes;

/// <summary>
/// Legge il buffer restituito da NtQuerySystemInformation(SystemProcessInformation) su Windows a 64 bit.
/// Una sola chiamata dà tutti i processi, anche quelli di sistema protetti, senza aprirli uno per uno.
/// </summary>
/// <remarks>
/// Layout di SYSTEM_PROCESS_INFORMATION (x64, 0x100 byte): offset dei campi usati qui sotto.
/// Il nome (UNICODE_STRING) punta dentro lo stesso buffer: per trovarlo serve l'indirizzo iniziale del buffer.
/// </remarks>
public static class SystemProcessInfoParser
{
    public const int EntrySize = 0x100;

    public const int NextEntryOffset = 0x00;
    public const int NumberOfThreadsOffset = 0x04;
    public const int CreateTimeOffset = 0x20;
    public const int UserTimeOffset = 0x28;
    public const int KernelTimeOffset = 0x30;
    public const int ImageNameLengthOffset = 0x38;
    public const int ImageNameBufferOffset = 0x40;
    public const int BasePriorityOffset = 0x48;
    public const int ProcessIdOffset = 0x50;
    public const int ParentProcessIdOffset = 0x58;
    public const int HandleCountOffset = 0x60;
    public const int SessionIdOffset = 0x64;
    public const int WorkingSetOffset = 0x90;
    public const int PrivatePageCountOffset = 0xC8;
    public const int ReadTransferOffset = 0xE8;
    public const int WriteTransferOffset = 0xF0;

    /// <summary>Nome mostrato per il System Idle Process (PID 0): il tempo in cui la CPU non lavora.</summary>
    public static string IdleProcessName => L.T("system-process-info-parser.unused-cpu");

    public static IReadOnlyList<ProcessSample> Parse(ReadOnlySpan<byte> buffer, long bufferAddress)
    {
        var result = new List<ProcessSample>();
        var offset = 0;
        while (offset >= 0 && offset + EntrySize <= buffer.Length)
        {
            var e = buffer.Slice(offset, EntrySize);
            var pid = (int)BinaryPrimitives.ReadInt64LittleEndian(e[ProcessIdOffset..]);
            var name = ReadName(buffer, e, bufferAddress) ?? pid switch
            {
                0 => IdleProcessName,
                _ => $"({pid})",
            };
            result.Add(new ProcessSample(
                pid,
                (int)BinaryPrimitives.ReadInt64LittleEndian(e[ParentProcessIdOffset..]),
                name,
                BinaryPrimitives.ReadInt64LittleEndian(e[CreateTimeOffset..]),
                BinaryPrimitives.ReadInt64LittleEndian(e[UserTimeOffset..]) + BinaryPrimitives.ReadInt64LittleEndian(e[KernelTimeOffset..]),
                BinaryPrimitives.ReadInt64LittleEndian(e[WorkingSetOffset..]),
                BinaryPrimitives.ReadInt64LittleEndian(e[PrivatePageCountOffset..]),
                BinaryPrimitives.ReadInt64LittleEndian(e[ReadTransferOffset..]),
                BinaryPrimitives.ReadInt64LittleEndian(e[WriteTransferOffset..]),
                BinaryPrimitives.ReadInt32LittleEndian(e[BasePriorityOffset..]),
                (int)BinaryPrimitives.ReadUInt32LittleEndian(e[NumberOfThreadsOffset..]),
                (int)BinaryPrimitives.ReadUInt32LittleEndian(e[HandleCountOffset..]),
                (int)BinaryPrimitives.ReadUInt32LittleEndian(e[SessionIdOffset..])));

            var next = (int)BinaryPrimitives.ReadUInt32LittleEndian(e[NextEntryOffset..]);
            if (next == 0) break;
            offset += next;
        }
        return result;
    }

    private static string? ReadName(ReadOnlySpan<byte> buffer, ReadOnlySpan<byte> entry, long bufferAddress)
    {
        var length = BinaryPrimitives.ReadUInt16LittleEndian(entry[ImageNameLengthOffset..]);
        var pointer = BinaryPrimitives.ReadInt64LittleEndian(entry[ImageNameBufferOffset..]);
        if (length == 0 || pointer == 0) return null;
        var start = pointer - bufferAddress;
        if (start < 0 || start + length > buffer.Length) return null;
        return Encoding.Unicode.GetString(buffer.Slice((int)start, length));
    }
}
