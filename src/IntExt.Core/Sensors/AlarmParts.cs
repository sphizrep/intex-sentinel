namespace IntExt.Core.Sensors;

/// <summary>
/// I pezzi del PC a cui si riferiscono gli allarmi dei sensori in corso. La Panoramica di Sistema colora di rosso solo
/// questi: nella 1.3.0 il rosso andava al componente più impegnato, qualunque fosse l'avviso (una RAM al 20% rossa
/// perché un disco era caldo).
/// </summary>
[Flags]
public enum AlarmParts
{
    None = 0,
    Cpu = 1,
    Gpu = 2,
    Disk = 4,
    Board = 8,
    Fans = 16,
}

public static class OverviewAlarm
{
    /// <summary>Il pezzo a cui si riferisce una regola: le ventole per le regole sui giri, altrimenti il componente.</summary>
    public static AlarmParts PartOf(SensorThresholdRule rule) => rule.Kind == SensorGroups.Fan
        ? AlarmParts.Fans
        : rule.Component switch
        {
            SensorGroups.Cpu => AlarmParts.Cpu,
            SensorGroups.Gpu => AlarmParts.Gpu,
            SensorGroups.Storage => AlarmParts.Disk,
            SensorGroups.Motherboard => AlarmParts.Board,
            SensorGroups.Fans => AlarmParts.Fans,
            _ => AlarmParts.None, // memoria, alimentatore, altro: nel disegno non c'è un pezzo da accendere per loro
        };

    /// <summary>Tutti i pezzi con un allarme in corso.</summary>
    public static AlarmParts Parts(IEnumerable<SensorAlert> active) =>
        active.Aggregate(AlarmParts.None, (parts, alert) => parts | PartOf(alert.Rule));

    /// <summary>
    /// Una riga per dire che cosa è in allarme: il titolo dell'avviso se è uno solo, i componenti messi insieme se sono
    /// tutti di temperatura («Dischi e CPU: temperatura alta»), altrimenti quanti sono. Vuota senza allarmi.
    /// </summary>
    public static string Headline(IEnumerable<SensorAlert> active)
    {
        var alerts = active.ToList();
        var titles = alerts.Select(a => a.Title).Distinct().ToList();
        if (titles.Count <= 1) return titles.FirstOrDefault() ?? "";
        if (alerts.All(a => a.Rule.Kind == SensorGroups.Temperature))
        {
            var parts = alerts.Select(a => SensorGroups.Label(a.Rule.Component)).Distinct().ToList();
            return $"{string.Join(", ", parts.Take(parts.Count - 1))} e {parts[^1]}: temperatura alta";
        }
        return Counted.Of(titles.Count, "allarme dei sensori", "allarmi dei sensori");
    }
}
