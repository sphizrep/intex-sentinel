using System.ComponentModel;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace IntExt.App;

/// <summary>
/// Numeri che "rotolano" (miglioria 6 approvata il 10/12): quando un valore grande cambia, il testo scorre dal numero
/// vecchio a quello nuovo in 0,4 secondi invece di saltare. Vale per i testi del tipo "1.234", "12,5 KB/s", "67 °C":
/// numero all'italiana più un'eventuale unità uguale prima e dopo; tutto il resto cambia subito come prima.
/// </summary>
internal static partial class RollingNumber
{
    private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");
    private static readonly TimeSpan Duration = TimeSpan.FromMilliseconds(400);

    [GeneratedRegex(@"^(-?\d{1,3}(?:\.\d{3})*|-?\d+)(?:,(\d+))?(.*)$")]
    private static partial Regex Number();

    private sealed class State
    {
        public string Shown = "";
        public bool Writing;
        public DispatcherTimer? Timer;
    }

    private static readonly DependencyProperty StateProperty = DependencyProperty.RegisterAttached(
        "RollingState", typeof(State), typeof(RollingNumber));

    /// <summary>Fa rotolare i numeri di questo testo (da chiamare una volta, su testi che restano a schermo).</summary>
    public static void Attach(TextBlock text)
    {
        if (text.GetValue(StateProperty) is State) return;
        var state = new State { Shown = text.Text ?? "" };
        text.SetValue(StateProperty, state);
        var descriptor = DependencyPropertyDescriptor.FromProperty(TextBlock.TextProperty, typeof(TextBlock));
        EventHandler changed = (_, _) => OnChanged(text, state);
        descriptor.AddValueChanged(text, changed);
        // AddValueChanged tiene il testo in una tabella statica finché non lo si toglie: alla chiusura della dashboard
        // va tolto, altrimenti tutta la finestra resterebbe in memoria.
        UiScope.OnEnd(() =>
        {
            state.Timer?.Stop();
            descriptor.RemoveValueChanged(text, changed);
        });
    }

    private static void OnChanged(TextBlock text, State state)
    {
        if (state.Writing) return;
        var target = text.Text ?? "";
        var from = state.Shown;
        state.Timer?.Stop();
        if (Accessibility.ReducedMotion || !Parse(from, out var a, out _, out var unitA) ||
            !Parse(target, out var b, out var decimals, out var unitB) || unitA != unitB || a.CompareTo(b) == 0 || !text.IsVisible)
        {
            state.Shown = target;
            return;
        }
        var start = DateTime.UtcNow;
        state.Timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(16) };
        state.Timer.Tick += (_, _) =>
        {
            var t = Math.Min(1, (DateTime.UtcNow - start).TotalMilliseconds / Duration.TotalMilliseconds);
            var eased = 1 - Math.Pow(1 - t, 3);
            var shown = t >= 1 ? target : Format(a + (b - a) * eased, decimals, unitB, target);
            state.Writing = true;
            text.Text = shown;
            state.Writing = false;
            state.Shown = shown;
            if (t >= 1) state.Timer?.Stop();
        };
        // Il primo passo riscrive subito il valore di partenza, poi scorre verso quello nuovo.
        state.Writing = true;
        text.Text = from;
        state.Writing = false;
        state.Timer.Start();
    }

    private static bool Parse(string s, out double value, out int decimals, out string unit)
    {
        value = 0;
        decimals = 0;
        unit = "";
        var m = Number().Match(s.Trim());
        if (!m.Success) return false;
        var whole = m.Groups[1].Value.Replace(".", "");
        var frac = m.Groups[2].Success ? m.Groups[2].Value : "";
        decimals = frac.Length;
        unit = m.Groups[3].Value;
        return double.TryParse(frac.Length > 0 ? $"{whole}.{frac}" : whole, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }

    private static string Format(double v, int decimals, string unit, string target)
    {
        // Separatore delle migliaia solo se il valore finale lo usa (es. "3.125 RPM").
        var thousands = Number().Match(target.Trim()).Groups[1].Value.Contains('.');
        var format = (thousands ? "#,0" : "0") + (decimals > 0 ? "." + new string('0', decimals) : "");
        return v.ToString(format, It) + unit;
    }
}
