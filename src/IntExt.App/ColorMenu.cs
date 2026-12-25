using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace IntExt.App;

/// <summary>
/// Voci di menu per scegliere un colore: una palette pronta, "Altro colore…" (finestra di Windows) e il ritorno
/// al colore automatico. Usate dalle schede di Risorse e dai sensori nel grafico di Sensori.
/// </summary>
public static class ColorMenu
{
    public static readonly (string Name, string Hex)[] Choices =
    [
        ("Blu", "#3987E5"), ("Azzurro", "#38BDF8"), ("Verde acqua", "#199E70"), ("Verde", "#4CAF50"),
        ("Giallo", "#E3B341"), ("Ambra", "#C98500"), ("Arancione", "#F0883E"), ("Rosso", "#EB6263"),
        ("Rosa", "#E24D8B"), ("Viola", "#9085E9"),
    ];

    /// <summary>Voci con il colore attuale in grassetto; <paramref name="set"/> riceve null per tornare al colore automatico.</summary>
    public static IEnumerable<object> Items(Color current, bool custom, Action<Color?> set, string resetLabel)
    {
        foreach (var (name, hex) in Choices)
        {
            var color = (Color)ColorConverter.ConvertFromString(hex);
            var item = new MenuItem { Header = name, Icon = Swatch(color), FontWeight = color == current ? FontWeights.SemiBold : FontWeights.Normal };
            item.Click += (_, _) => set(color);
            yield return item;
        }
        yield return new Separator();
        var other = new MenuItem { Header = "Altro colore…", Icon = Swatch(current) };
        other.Click += (_, _) =>
        {
            using var dialog = new System.Windows.Forms.ColorDialog
            {
                FullOpen = true,
                Color = System.Drawing.Color.FromArgb(current.R, current.G, current.B),
            };
            if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                set(Color.FromRgb(dialog.Color.R, dialog.Color.G, dialog.Color.B));
        };
        yield return other;
        var reset = new MenuItem { Header = resetLabel, IsEnabled = custom };
        reset.Click += (_, _) => set(null);
        yield return reset;
    }

    /// <summary>Colore salvato come "#RRGGBB"; null se manca o non è valido.</summary>
    public static Color? Parse(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex)) return null;
        try { return (Color)ColorConverter.ConvertFromString(hex); }
        catch (FormatException) { return null; }
    }

    public static string ToHex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    public static Rectangle Swatch(Color color) =>
        new() { Width = 14, Height = 14, RadiusX = 4, RadiusY = 4, Fill = new SolidColorBrush(color) };
}
