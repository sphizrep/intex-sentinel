using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace IntExt.App;

/// <summary>Casella "Cerca…" con lente e testo suggerito; Esc la svuota.</summary>
public sealed class SearchField : Grid
{
    private readonly TextBlock _hint;

    public SearchField()
    {
        Box = new TextBox
        {
            // Casella a pillola (stile del mockup): angoli tondi pieni.
            Resources = { ["ControlCornerRadius"] = new CornerRadius(16) },
            MinHeight = 30,
            VerticalContentAlignment = VerticalAlignment.Center,
            Padding = new Thickness(28, 4, 6, 4),
            ToolTip = "Cerca in tutte le colonne (Esc per svuotare)",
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
            Text = "Cerca…",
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

    public TextBox Box { get; }

    public string Text => Box.Text.Trim();

    public event Action? Changed;
}
