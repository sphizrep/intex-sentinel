namespace IntExt.Core.Security;

/// <summary>
/// Errori di PIN contati per tutta la vita dell'app, non della finestra: chiuderla e riaprirla non azzera l'attesa. È un freno
/// per chi prova codici a mano; un programma già in esecuzione con il tuo utente non passa dal PIN.
/// </summary>
/// <param name="now">Tempo che scorre sempre in avanti, così spostare l'orologio di Windows non serve.</param>
public sealed class PinAttempts(Func<TimeSpan> now)
{
    /// <summary>Errori ammessi prima della prima attesa.</summary>
    public const int Free = 5;

    /// <summary>L'attesa cresce di un secondo a ogni errore, fino a questo massimo.</summary>
    public static readonly TimeSpan MaxWait = TimeSpan.FromMinutes(1);

    private int _failures;
    private TimeSpan _until;

    public static PinAttempts Shared { get; } = new(() => TimeSpan.FromMilliseconds(Environment.TickCount64));

    /// <summary>Quanto manca al prossimo tentativo (zero se si può provare subito).</summary>
    public TimeSpan Wait => _until - now() is var left && left > TimeSpan.Zero ? left : TimeSpan.Zero;

    public void Failed()
    {
        _failures++;
        if (_failures < Free) return;
        var wait = TimeSpan.FromSeconds(_failures);
        _until = now() + (wait < MaxWait ? wait : MaxWait);
    }

    /// <summary>PIN giusto, oppure PIN nuovo impostato dopo la conferma di Windows.</summary>
    public void Reset()
    {
        _failures = 0;
        _until = TimeSpan.Zero;
    }
}
