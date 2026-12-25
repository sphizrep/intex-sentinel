namespace IntExt.Core.Processes;

/// <summary>Classi di priorità di Windows, dalla più bassa alla più alta.</summary>
public enum ProcessPriority { Idle, BelowNormal, Normal, AboveNormal, High, RealTime }

public static class ProcessPriorities
{
    /// <summary>Le priorità che si possono scegliere dall'app: "Tempo reale" è esclusa perché può bloccare il PC.</summary>
    public static readonly IReadOnlyList<ProcessPriority> Selectable =
        [ProcessPriority.Idle, ProcessPriority.BelowNormal, ProcessPriority.Normal, ProcessPriority.AboveNormal, ProcessPriority.High];

    public static bool IsSelectable(ProcessPriority p) => Selectable.Contains(p);

    /// <summary>Dalla priorità base del processo (4, 6, 8, 10, 13, 24) alla sua classe.</summary>
    public static ProcessPriority FromBasePriority(int basePriority) => basePriority switch
    {
        < 5 => ProcessPriority.Idle,
        < 7 => ProcessPriority.BelowNormal,
        < 9 => ProcessPriority.Normal,
        < 12 => ProcessPriority.AboveNormal,
        < 16 => ProcessPriority.High,
        _ => ProcessPriority.RealTime,
    };

    public static string Label(ProcessPriority p) => p switch
    {
        ProcessPriority.Idle => "Bassa",
        ProcessPriority.BelowNormal => "Sotto il normale",
        ProcessPriority.Normal => "Normale",
        ProcessPriority.AboveNormal => "Sopra il normale",
        ProcessPriority.High => "Alta",
        _ => "Tempo reale",
    };
}
