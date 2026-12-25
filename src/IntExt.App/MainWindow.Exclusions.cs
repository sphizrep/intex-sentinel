using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using IntExt.Core.Connections;

namespace IntExt.App;

/// <summary>
/// Elenco degli indirizzi esclusi dalla tabella connessioni: ognuno ha una spunta per attivarlo o
/// disattivarlo senza perderlo, si possono aggiungere più indirizzi insieme e togliere quelli che non servono.
/// </summary>
public partial class MainWindow
{
    private Popup? _exclusionsPopup;
    private StackPanel? _exclusionsRows;

    private void ExclusionsButton_Click(object sender, RoutedEventArgs e)
    {
        _exclusionsPopup ??= BuildExclusionsPopup();
        RefreshExclusionRows();
        _exclusionsPopup.IsOpen = true;
    }

    /// <summary>Aggiunge uno o più indirizzi (anche separati da virgola) e aggiorna il filtro.</summary>
    private void AddExclusions(string text)
    {
        if (ExclusionList.Add(_settings.ExcludedAddresses, text) == 0) return;
        SaveExclusions();
    }

    private void SaveExclusions()
    {
        _settings.Save();
        ApplyConnectionFilter();
        RefreshExclusionRows();
    }

    private Popup BuildExclusionsPopup()
    {
        var panel = new StackPanel { Width = 340 };
        panel.Children.Add(new TextBlock
        {
            Text = "Indirizzi esclusi dalla tabella",
            FontWeight = FontWeights.SemiBold,
            FontSize = 14,
        });
        var hint = new TextBlock
        {
            Text = "Togli la spunta per mostrare di nuovo un indirizzo senza cancellarlo.",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 8),
            FontSize = 12,
        };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        panel.Children.Add(hint);

        _exclusionsRows = new StackPanel();
        panel.Children.Add(new ScrollViewer
        {
            Content = _exclusionsRows,
            MaxHeight = 260,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        });

        var bulk = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        bulk.Children.Add(SmallButton("Attiva tutti", () => SetAllExclusions(true)));
        bulk.Children.Add(SmallButton("Disattiva tutti", () => SetAllExclusions(false)));
        panel.Children.Add(bulk);

        var add = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        var box = new TextBox
        {
            MinHeight = 30,
            VerticalContentAlignment = VerticalAlignment.Center,
            ToolTip = "Uno o più indirizzi separati da virgola. Esempi: 127.0.0.1, ::1, 192.168., 10.0.0.0/8",
        };
        var addButton = SmallButton("Aggiungi", () => { AddExclusions(box.Text); box.Clear(); box.Focus(); });
        addButton.Margin = new Thickness(6, 0, 0, 0);
        DockPanel.SetDock(addButton, Dock.Right);
        box.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            AddExclusions(box.Text);
            box.Clear();
            e.Handled = true;
        };
        add.Children.Add(addButton);
        add.Children.Add(box);
        panel.Children.Add(add);
        var example = new TextBlock { Text = "Esempi: 127.0.0.1, ::1, 192.168., 10.0.0.0/8", FontSize = 11, Margin = new Thickness(0, 4, 0, 0) };
        example.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        panel.Children.Add(example);

        var border = new Border
        {
            Child = panel,
            Padding = new Thickness(14),
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1),
        };
        border.SetResourceReference(Border.BackgroundProperty, "AppCardBrush");
        border.SetResourceReference(Border.BorderBrushProperty, "AppCardStrokeBrush");

        return new Popup
        {
            Child = border,
            PlacementTarget = ExclusionsButton,
            Placement = PlacementMode.Bottom,
            StaysOpen = false,
            AllowsTransparency = true,
            PopupAnimation = PopupAnimation.Fade,
        };
    }

    private void RefreshExclusionRows()
    {
        if (_exclusionsRows is null) return;
        _exclusionsRows.Children.Clear();
        if (_settings.ExcludedAddresses.Count == 0)
        {
            var empty = new TextBlock { Text = "Nessun indirizzo escluso.", FontStyle = FontStyles.Italic, Margin = new Thickness(0, 2, 0, 2) };
            empty.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
            _exclusionsRows.Children.Add(empty);
            return;
        }
        foreach (var entry in _settings.ExcludedAddresses.ToList())
        {
            var row = new DockPanel { Margin = new Thickness(0, 1, 0, 1) };
            var remove = new Button
            {
                Content = "",
                Padding = new Thickness(6, 2, 6, 2),
                ToolTip = $"Togli {entry.Pattern} dall'elenco",
                Background = System.Windows.Media.Brushes.Transparent,
                BorderThickness = new Thickness(0),
            };
            remove.SetResourceReference(Control.FontFamilyProperty, "IconFont");
            remove.Click += (_, _) =>
            {
                _settings.ExcludedAddresses.Remove(entry);
                SaveExclusions();
            };
            DockPanel.SetDock(remove, Dock.Right);
            var check = new CheckBox { Content = entry.Pattern, IsChecked = entry.Enabled, VerticalAlignment = VerticalAlignment.Center };
            check.Click += (_, _) =>
            {
                entry.Enabled = check.IsChecked == true;
                _settings.Save();
                ApplyConnectionFilter();
            };
            row.Children.Add(remove);
            row.Children.Add(check);
            _exclusionsRows.Children.Add(row);
        }
    }

    private void SetAllExclusions(bool enabled)
    {
        foreach (var entry in _settings.ExcludedAddresses) entry.Enabled = enabled;
        SaveExclusions();
    }

    private static Button SmallButton(string text, Action click)
    {
        var b = new Button { Content = text, Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 0, 6, 0) };
        b.Click += (_, _) => click();
        return b;
    }
}
