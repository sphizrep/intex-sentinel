using System.Runtime.Versioning;
using Microsoft.Win32;

namespace IntExt.Windows.Security;

/// <summary>
/// Stato di Smart App Control (Windows 11). Quando è attivo, Windows avvia solo programmi firmati con un certificato
/// riconosciuto da Microsoft o noti al suo servizio di reputazione: l'installer di InteX Sentinel, firmato con il
/// certificato personale, viene bloccato senza che l'app possa farci nulla. Lettura del registro, nessuna modifica.
/// </summary>
[SupportedOSPlatform("windows")]
public static class SmartAppControl
{
    public enum State { Unknown, Off, On, Evaluation }

    public static State Read()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\CI\Policy");
            return key?.GetValue("VerifiedAndReputablePolicyState") switch
            {
                0 => State.Off,
                1 => State.On,
                2 => State.Evaluation,
                _ => State.Unknown,
            };
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return State.Unknown;
        }
    }
}
