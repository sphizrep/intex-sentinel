using IntExt.Core.Sensors;

namespace IntExt.Core.Disks;

/// <summary>
/// Una sola soglia per la temperatura dei dischi. Fino alla 1.3.0 erano due numeri separati: «Temperatura: attenzione
/// da» nella pagina Dischi (salute del disco, controllata ogni 30 minuti) e «Dischi: temperatura oltre» nella pagina
/// Sensori (avviso in tempo reale e allarme della Panoramica). Chi alzava la prima continuava a ricevere l'allarme
/// della seconda. Il numero resta salvato in tutti e due i posti, così il file delle impostazioni non cambia forma, ma
/// è sempre lo stesso: lo si allinea quando si leggono le impostazioni e a ogni modifica, da una pagina o dall'altra.
/// Della regola dei Sensori restano solo suoi la spunta e i secondi, che riguardano l'avviso in tempo reale.
/// </summary>
public static class DiskTemperatureLimit
{
    /// <summary>Valore consigliato, lo stesso nelle due pagine.</summary>
    public const int Suggested = 65;

    public const int Min = 30;
    public const int Max = 100;

    /// <summary>La regola dei Sensori che riguarda la temperatura dei dischi.</summary>
    public static bool IsRule(SensorThresholdRule rule) =>
        rule is { Component: SensorGroups.Storage, Kind: SensorGroups.Temperature, Below: false };

    /// <summary>Il numero scritto nella casella dei Sensori può essere la soglia dei dischi? (Lì si può scrivere di tutto.)</summary>
    public static bool IsValid(double value) => value is >= Min and <= Max;

    /// <summary>
    /// Impostazioni appena lette da un file (all'avvio o importate): se i due numeri sono diversi ne resta uno. Vale
    /// quello che è stato cambiato rispetto al valore consigliato; se sono stati cambiati tutti e due, il più alto: non
    /// si può sapere quale sia stato scritto per ultimo, e tra i due sbagli possibili un allarme che arriva un po' dopo
    /// pesa meno di uno che torna a suonare dopo che la soglia era stata alzata (il difetto da cui si parte).
    /// Una regola dei Sensori a zero, che vuol dire «spenta», diventa una regola senza spunta con il numero dei dischi.
    /// Senza una regola per i dischi non c'è niente da allineare.
    /// </summary>
    public static DiskHealthThresholds Unify(IEnumerable<SensorThresholdRule> rules, DiskHealthThresholds disks)
    {
        var mine = rules.Where(IsRule).ToList();
        if (mine.Count == 0) return disks;

        var fromDisks = Math.Clamp(disks.TemperatureWarningC, Min, Max);
        var set = mine.FirstOrDefault(r => r.Value > 0);
        var value = fromDisks;
        if (set is not null)
        {
            var fromSensors = Whole(set.Value);
            value = fromSensors == fromDisks || fromSensors == Suggested ? fromDisks
                : fromDisks == Suggested ? fromSensors
                : Math.Max(fromSensors, fromDisks);
        }
        foreach (var rule in mine)
        {
            if (rule.Value <= 0) rule.Enabled = false;
            rule.Value = value;
        }
        return disks with { TemperatureWarningC = value };
    }

    /// <summary>Dopo una modifica nella pagina Dischi: lo stesso numero va nella regola dei Sensori.</summary>
    public static void FromDisks(IEnumerable<SensorThresholdRule> rules, DiskHealthThresholds disks)
    {
        var value = Math.Clamp(disks.TemperatureWarningC, Min, Max);
        foreach (var rule in rules.Where(IsRule)) rule.Value = value;
    }

    /// <summary>Dopo una modifica nella pagina Sensori: lo stesso numero va nelle soglie dei dischi.</summary>
    public static DiskHealthThresholds FromSensors(IEnumerable<SensorThresholdRule> rules, DiskHealthThresholds disks) =>
        rules.FirstOrDefault(r => IsRule(r) && r.Value > 0) is { } rule
            ? disks with { TemperatureWarningC = Whole(rule.Value) }
            : disks;

    /// <summary>La soglia dei dischi è un numero intero di gradi, tra il minimo e il massimo.</summary>
    public static int Whole(double value) => (int)Math.Clamp(Math.Round(value, MidpointRounding.AwayFromZero), Min, Max);
}
