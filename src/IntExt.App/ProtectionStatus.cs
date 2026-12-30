using System.Windows.Media;
using IntExt.Core.Ipc;

namespace IntExt.App;

/// <summary>Stato della protezione in una parola e un colore: lo stesso nel chip in alto della dashboard e nel mini pannello dell'icona.</summary>
internal static class ProtectionStatus
{
    public static (Color Color, string Text) Of(bool serviceConnected, Snapshot? s)
    {
        if (s is null) return serviceConnected ? (Color.FromRgb(0xF5, 0x9E, 0x0B), L.T("protection-status.waiting-for-service")) : (Color.FromRgb(0xE8, 0x11, 0x23), L.T("protection-status.service-not-running"));
        return (serviceConnected, s.Elevated, s.Blacklists.Any(b => b.Ranges > 0)) switch
        {
            (true, true, _) when s.BlockingIneffective => (Color.FromRgb(0xE8, 0x11, 0x23), L.T("protection-status.blocks-not-working")),
            (false, _, _) => (Color.FromRgb(0xE8, 0x11, 0x23), L.T("protection-status.service-not-running")),
            (true, false, _) => (Color.FromRgb(0xF5, 0x9E, 0x0B), L.T("protection-status.service-without-privileges")),
            // Le liste non si scaricano più da sole (0.20.0): senza liste lo si dice, non "in download".
            (true, true, false) => (Color.FromRgb(0xF5, 0x9E, 0x0B), L.T("protection-status.lists-not-downloaded")),
            _ => (Color.FromRgb(0x10, 0xB9, 0x81), L.T("protection-status.protection-on")),
        };
    }
}
