using System.Windows.Media;

namespace IntExt.App;

/// <summary>
/// Stati delle connessioni in italiano, con il colore del loro pallino (stile del mockup). Il nome tecnico
/// (ESTABLISHED, TIME_WAIT…) resta nel suggerimento, nella ricerca e nel filtro "Stati".
/// </summary>
public static class ConnectionStates
{
    public static readonly Color Live = Color.FromRgb(0x2B, 0xD9, 0x9A);
    public static readonly Color Idle = Color.FromRgb(0x8B, 0x97, 0xAB);
    public static readonly Color Moving = Color.FromRgb(0xF5, 0xA5, 0x24);
    public static readonly Color Closed = Color.FromRgb(0x6B, 0x75, 0x87);

    public static (string Text, Color Tone) Of(string state) => (state ?? "").ToUpperInvariant() switch
    {
        "ESTABLISHED" => ("Stabilita", Live),
        "LISTENING" or "LISTEN" => ("In ascolto", Idle),
        "" or "UDP" => ("UDP aperta", Idle),
        "SYN_SENT" or "SYN_RECEIVED" => ("In apertura", Moving),
        "FIN_WAIT_1" or "FIN_WAIT_2" or "CLOSING" or "LAST_ACK" => ("In chiusura", Moving),
        "CLOSE_WAIT" => ("Chiusa dall'altro lato", Moving),
        "TIME_WAIT" => ("Appena chiusa", Closed),
        "CLOSED" or "DELETE_TCB" => ("Chiusa", Closed),
        var other => (other, Idle),
    };
}
