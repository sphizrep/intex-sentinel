using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace IntExt.App;

/// <summary>
/// Casella "Cerca…" con lente e testo suggerito; Esc la svuota. La larghezza piena si dà con <c>MaxWidth</c>: la casella
/// la prende quando c'è posto e nella riga del titolo di un riquadro stretto si accorcia fino a <c>MinWidth</c>
/// (<see cref="HeaderRow"/>), invece di togliere il posto al titolo come con una larghezza fissa.
/// </summary>
public sealed class SearchField : Grid
{
    private readonly TextBlock _hint;

    /// <summary>Larghezza concessa dalla riga del titolo quando manca il posto; infinito = quella piena.</summary>
    internal double Limit { get; set; } = double.PositiveInfinity;

    public SearchField()
    {
        MinWidth = 110; // lente, «Cerca…» e qualche lettera
        Box = new TextBox
        {
            // Casella a pillola (stile del mockup): angoli tondi pieni.
            Resources = { ["ControlCornerRadius"] = new CornerRadius(16) },
            MinHeight = 30,
            VerticalContentAlignment = VerticalAlignment.Center,
            Padding = new Thickness(28, 4, 6, 4),
            ToolTip = L.T("search-field.search-every-column-esc-to-clear"),
        };
        var icon = new TextBlock
        {
            Text = "",
            FontSize = 12,
            Margin = new Thickness(10, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
            Opacity = 0.6,
        };
        icon.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
        _hint = new TextBlock
        {
            Text = L.T("search-field.search"),
            Margin = new Thickness(30, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
            Opacity = 0.55,
        };
        Children.Add(Box);
        Children.Add(icon);
        Children.Add(_hint);

        Box.TextChanged += (_, _) =>
        {
            _hint.Visibility = Box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            Changed?.Invoke();
        };
        Box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && Box.Text.Length > 0)
            {
                Box.Clear();
                e.Handled = true;
            }
        };
    }

    /// <summary>
    /// Larga quanto le viene concesso (il sistema ha già tenuto conto di MinWidth e MaxWidth): da sola una casella di
    /// testo vuota chiederebbe solo il suo minimo.
    /// </summary>
    protected override Size MeasureOverride(Size constraint)
    {
        var size = base.MeasureOverride(constraint);
        var width = Math.Min(constraint.Width, Limit);
        return double.IsInfinity(width) ? size : new Size(width, size.Height);
    }

    public TextBox Box { get; }

    public string Text => Box.Text.Trim();

    public event Action? Changed;
}
