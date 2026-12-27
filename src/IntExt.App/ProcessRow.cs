using System.Globalization;
using IntExt.Core;
using IntExt.Core.Ipc;
using IntExt.Core.Processes;

namespace IntExt.App;

/// <summary>Una riga della pagina Processi: testi pronti per le colonne, numeri per l'ordinamento.</summary>
public sealed class ProcessRow(ProcessDto dto) : LiveRow, ISearchable
{
    private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");
    private ProcessDto _dto = dto;

    public static string KeyOf(ProcessDto d) => $"{d.ProcessId}:{d.CreateTime}";

    public ProcessDto Dto => _dto;
    public string Name => _dto.Name;
    public int Pid => _dto.ProcessId;
    public string User => _dto.User ?? "";
    public string? Path => _dto.Path;

    public double Cpu => _dto.CpuPercent;
    public string CpuText => _dto.CpuPercent < 0.05 ? "0" : _dto.CpuPercent.ToString(_dto.CpuPercent < 10 ? "0.0" : "0", It) + " %";

    /// <summary>GPU del processo come in Gestione attività: il motore più occupato della scheda video che usa di più.</summary>
    public double Gpu => GpuPanel.Shared.ProcessUsage(_dto.ProcessId);
    public string GpuText => Gpu < 0.05 ? "0" : Gpu.ToString(Gpu < 10 ? "0.0" : "0", It) + " %";

    public long Memory => _dto.PrivateBytes;
    public string MemoryText => ByteFormat.Format(_dto.PrivateBytes);

    public double Disk => _dto.DiskReadPerSecond + _dto.DiskWritePerSecond;
    public string DiskText => Disk < 1 ? "0" : ByteFormat.Rate(Disk);

    public double Network => _dto.NetSentPerSecond + _dto.NetReceivedPerSecond;
    public string NetworkText => Network < 1 ? (_dto.Connections > 0 ? "0" : "") : ByteFormat.Rate(Network);

    public int Connections => _dto.Connections;
    public int PriorityOrder => (int)_dto.Priority;
    public string PriorityText => ProcessPriorities.Label(_dto.Priority);
    public bool IsProtected => _dto.ProtectedReason is not null;

    /// <summary>
    /// Evidenziata quando usa molta CPU. Non «CPU inutilizzata» (PID 0): misura il tempo libero, e a PC fermo sta sempre sopra
    /// il 50%, quindi restava evidenziata proprio quando non lavora nessuno.
    /// </summary>
    public bool IsBusy => _dto.ProcessId != 0 && _dto.CpuPercent >= 50;

    public string ToolTipText =>
        string.Join("\n", new[]
        {
            $"{Name} · PID {Pid}" + (_dto.User is null ? "" : $" · {_dto.User}"),
            _dto.Path ?? "Percorso non leggibile (processo di sistema o protetto)",
            $"Memoria privata {ByteFormat.Format(_dto.PrivateBytes)} · in uso (working set) {ByteFormat.Format(_dto.WorkingSet)}",
            $"GPU {GpuText}",
            $"Disco: lettura {ByteFormat.Rate(_dto.DiskReadPerSecond)} · scrittura {ByteFormat.Rate(_dto.DiskWritePerSecond)}",
            $"Rete: invio {ByteFormat.Rate(_dto.NetSentPerSecond)} · ricezione {ByteFormat.Rate(_dto.NetReceivedPerSecond)} · {Counted.Of(_dto.Connections, "connessione", "connessioni")}",
            $"{_dto.Threads} thread · {_dto.Handles} handle · priorità {PriorityText}",
            _dto.ProtectedReason is { } r ? "Protetto: " + r : null,
        }.Where(s => s is not null));

    public string SearchText => $"{Name} {Pid} {User} {Path}";

    public void Update(ProcessDto dto)
    {
        if (dto == _dto) return;
        _dto = dto;
        RaiseAll();
    }
}
