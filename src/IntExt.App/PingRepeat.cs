using System.Net;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using IntExt.Core.NetOps;
using IntExt.Windows.NetOps;

namespace IntExt.App;

/// <summary>
/// Ping ripetuto ogni 5, 15 o 60 minuti, condiviso dal riquadro Ping di La mia pagina e dalla scheda Ping del Net-Ops Center:
/// stesse scelte, stessa regola (spento di base, prova solo con la finestra della dashboard aperta, mai con l'app chiusa
/// nell'area di notifica), stesso giro di ping e ogni prova nel Registro.
/// <para>
/// Quello del Net-Ops Center gira qui (<see cref="StartNetOps"/>), non nella pagina: continua anche mentre guardi un'altra
/// pagina della dashboard, e riparte dopo un riavvio dell'app (la scelta è salvata nelle impostazioni).
/// </para>
/// </summary>
public static class PingRepeat
{
    public static readonly (string Label, int Minutes)[] Choices =
        [("Solo col pulsante", 0), ("Ogni 5 minuti", 5), ("Ogni 15 minuti", 15), ("Ogni 60 minuti", 60)];

    public const string Tip = "Ripete la prova da sola mentre la finestra della dashboard è aperta (non con l'app chiusa nell'area di notifica).\n" +
                              "Spenta di base: il ping parte solo quando premi il pulsante. Ogni prova finisce nel Registro.";

    /// <summary>Scelta "Solo col pulsante / Ogni 5, 15, 60 minuti" con <paramref name="minutes"/> già selezionato.</summary>
    /// <remarks>Larga 160: a 130 e a 140 la prima voce, «Solo col pulsante», usciva tagliata.</remarks>
    public static ComboBox Combo(int minutes, double width = 160)
    {
        var box = new ComboBox { Width = width, ToolTip = Tip, VerticalAlignment = VerticalAlignment.Center };
        foreach (var (label, m) in Choices) box.Items.Add(new ComboBoxItem { Content = label, Tag = m });
        box.SelectedIndex = Math.Max(0, Array.FindIndex(Choices, c => c.Minutes == minutes));
        return box;
    }

    public static int MinutesOf(ComboBox box) => box.SelectedItem is ComboBoxItem { Tag: int m } ? m : 0;

    /// <summary>True se la finestra della dashboard che contiene <paramref name="host"/> è aperta (non chiusa nell'area di notifica).</summary>
    public static bool DashboardOpen(FrameworkElement? host) => host is not null && Window.GetWindow(host) is { IsVisible: true };

    /// <summary>
    /// Un giro di ping verso <paramref name="ip"/>: uno al secondo, oppure (rapido) uno dopo l'altro con l'attesa data.
    /// <paramref name="reply"/> riceve ogni risposta appena arriva. Restituisce i tempi (null = perso).
    /// </summary>
    public static async Task<List<double?>> RunAsync(IPAddress ip, int count, bool rapid, int rapidTimeoutMs, Action<int, PingResult>? reply, CancellationToken cancel)
    {
        var replies = new List<double?>();
        for (var i = 1; i <= count && !cancel.IsCancellationRequested; i++)
        {
            var started = DateTimeOffset.Now;
            var result = rapid ? await NetProbes.PingOnceAsync(ip, i, timeoutMs: rapidTimeoutMs) : await NetProbes.PingOnceAsync(ip, i);
            replies.Add(result.Ms);
            reply?.Invoke(i, result);
            if (i < count && !rapid)
            {
                var wait = TimeSpan.FromSeconds(1) - (DateTimeOffset.Now - started);
                if (wait > TimeSpan.Zero) await Task.Delay(wait, cancel);
            }
        }
        return replies;
    }

    /// <summary>Riga del Registro per un giro di ping (null se non è partito nessun pacchetto).</summary>
    public static NetOpsEntry? Entry(string target, IReadOnlyList<double?> replies, string options)
    {
        var stats = PingStats.Of(replies);
        if (stats.Sent == 0) return null;
        return new NetOpsEntry
        {
            Time = DateTimeOffset.Now, Tool = NetTool.Ping, Target = target,
            Summary = stats.Received == 0 ? "nessuna risposta" : $"{NetTarget.Ms(stats.Avg)} medi, {stats.LossPercent:0.#}% persi",
            Ok = stats.Received > 0 && stats.LossPercent < 10, Options = options,
            AvgMs = stats.Avg, LossPercent = stats.LossPercent, MinMs = stats.Min, MaxMs = stats.Max,
        };
    }

    // ================= Ping ripetuto del Net-Ops Center =================

    /// <summary>Pacchetti di ogni prova ripetuta del Net-Ops Center (come il "10 ping" predefinito della scheda).</summary>
    public const int NetOpsCount = 10;

    private static readonly DispatcherTimer Timer = new() { Interval = TimeSpan.FromSeconds(20) };
    private static FrameworkElement? _host;
    private static DateTimeOffset? _next;
    private static bool _running;

    /// <summary>Scatta quando cambia lo stato (prossimo orario, prova in corso): la scheda Ping aggiorna la sua riga.</summary>
    private static readonly ScopedEvent<Action> NetOpsChangedEvent = new();
    public static event Action? NetOpsChanged { add => NetOpsChangedEvent.Add(value); remove => NetOpsChangedEvent.Remove(value); }

    /// <summary>Avvia il controllo del ping ripetuto del Net-Ops Center (una volta, dalla finestra principale).</summary>
    public static void StartNetOps(FrameworkElement host)
    {
        _host = host;
        // Dashboard chiusa davvero (1.0): niente riferimento statico alla finestra, il controllo riparte alla prossima apertura.
        UiScope.OnEnd(() =>
        {
            if (!ReferenceEquals(_host, host)) return;
            _host = null;
            Timer.Stop();
        });
        if (NetOpsMinutes > 0) _next = DateTimeOffset.Now.AddMinutes(NetOpsMinutes);
        Timer.Tick -= OnTick;
        Timer.Tick += OnTick;
        Timer.Start();
    }

    public static int NetOpsMinutes => UiSettings.Current?.NetOpsPingRepeatMinutes ?? 0;
    public static string? NetOpsTarget => UiSettings.Current?.NetOpsPingRepeatTarget;

    /// <summary>Accende (minuti &gt; 0, verso <paramref name="target"/>) o spegne il ping ripetuto del Net-Ops Center.</summary>
    public static void SetNetOps(int minutes, string? target)
    {
        if (UiSettings.Current is not { } settings) return;
        settings.NetOpsPingRepeatMinutes = minutes;
        if (target is not null) settings.NetOpsPingRepeatTarget = target;
        settings.Save();
        _next = minutes > 0 ? DateTimeOffset.Now.AddMinutes(minutes) : null;
        NetOpsChangedEvent.Handlers?.Invoke();
    }

    /// <summary>"8.8.8.8 ogni 5 min, prossimo alle 14:20" (vuoto se spento).</summary>
    public static string NetOpsText() =>
        NetOpsMinutes > 0 && NetOpsTarget is { } t && _next is { } due
            ? $"{t} ogni {NetOpsMinutes} min, " + (_running ? "in corso…" : $"prossimo alle {due.ToLocalTime():HH:mm}")
            : "";

    private static async void OnTick(object? sender, EventArgs e)
    {
        NetOpsChangedEvent.Handlers?.Invoke();
        var minutes = NetOpsMinutes;
        if (minutes <= 0 || _running || _next is not { } due || DateTimeOffset.Now < due) return;
        if (!DashboardOpen(_host)) return; // chiusa nell'area di notifica: nessuna prova
        _next = DateTimeOffset.Now.AddMinutes(minutes);
        if (NetTarget.Parse(NetOpsTarget ?? "", out _) is not { } target) return;
        _running = true;
        NetOpsChangedEvent.Handlers?.Invoke();
        try
        {
            using var cancel = new CancellationTokenSource(TimeSpan.FromMinutes(2));
            var ip = target.Address ?? await NetProbes.ResolveAsync(target, cancel.Token);
            if (ip is null)
            {
                NetOpsLogStore.AddFromOutside(new NetOpsEntry
                {
                    Time = DateTimeOffset.Now, Tool = NetTool.Ping, Target = target.Text, Ok = false,
                    Summary = $"il nome {target.HostName} non si traduce in un indirizzo", Options = $"ping ripetuto (ogni {minutes} min)",
                }, target.Text);
                return;
            }
            var replies = await RunAsync(ip, NetOpsCount, rapid: false, 0, null, cancel.Token);
            if (Entry(target.Text, replies, $"{replies.Count} ping (ogni {minutes} min)") is { } entry)
                NetOpsLogStore.AddFromOutside(entry, target.Text);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            CrashLog.Write("Net-Ops Center: ping ripetuto", ex);
        }
        finally
        {
            _running = false;
            NetOpsChangedEvent.Handlers?.Invoke();
        }
    }
}
