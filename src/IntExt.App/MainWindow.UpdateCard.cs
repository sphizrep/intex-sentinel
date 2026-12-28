using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media.Effects;
using IntExt.Core.Updates;

namespace IntExt.App;

/// <summary>
/// Riquadro «È uscita la versione …» in basso a destra, sopra ogni pagina. Mostra la versione trovata dall'ultimo controllo
/// (<see cref="StartupUpdateCheck"/>) e non contatta GitHub: resta finché non la si installa, la si salta o si preme «Più tardi».
/// </summary>
public partial class MainWindow
{
    private Border? _updateCard;
    private TextBlock? _updateCardTitle;
    private Version? _updateOffered;

    /// <summary>A ogni fotografia: così segue anche la notifica di Windows, Impostazioni e un controllo appena finito.</summary>
    private void RefreshUpdateCard()
    {
        var current = UpdateWindow.CurrentVersion();
        // In «Personalizza» lascia libero il fondo della finestra, dove sta la lista dei riquadri nascosti.
        var offer = _settings.CheckUpdatesAtStart && !_editing
            ? UpdateNotice.ToOffer(_settings.AvailableVersion, current, _settings.SkippedVersion) : null;
        if (offer == StartupUpdateCheck.Postponed) offer = null;
        if (offer == _updateOffered) return;
        _updateOffered = offer;
        if (offer is null)
        {
            _updateCard!.Visibility = Visibility.Collapsed;
            return;
        }
        _updateCard ??= BuildUpdateCard(current);
        _updateCardTitle!.Text = $"È uscita la versione {offer}";
        AutomationProperties.SetName(_updateCard, _updateCardTitle.Text);
        _updateCard.Visibility = Visibility.Visible;
    }

    private Border BuildUpdateCard(Version current)
    {
        var icon = new TextBlock { Text = "\uE896", FontSize = 22, Margin = new Thickness(0, 2, 14, 0), VerticalAlignment = VerticalAlignment.Top };
        icon.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
        icon.SetResourceReference(TextBlock.ForegroundProperty, "AppAccentBrush");
        DockPanel.SetDock(icon, Dock.Left);

        _updateCardTitle = UiParts.Title("");
        var detail = UiParts.Caption($"Hai la {current}. Nulla si scarica finché non lo chiedi tu.", wrap: true);
        detail.Margin = new Thickness(0, 4, 0, 0);

        var buttons = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        void Add(string text, Action click, bool accent = false)
        {
            var button = UiParts.Button(text, click, accent: accent);
            button.Margin = new Thickness(0, 4, 8, 0);
            buttons.Children.Add(button);
        }
        Add("Aggiorna…", () => UpdateWindow.Open(this), accent: true);
        Add("Più tardi", () =>
        {
            StartupUpdateCheck.Postponed = _updateOffered;
            RefreshUpdateCard();
        });
        Add("Salta questa versione", () =>
        {
            _settings.SkippedVersion = _updateOffered?.ToString();
            _settings.Save();
            RefreshUpdateCard();
        });

        var text = new StackPanel();
        text.Children.Add(_updateCardTitle);
        text.Children.Add(detail);
        text.Children.Add(buttons);
        var dock = new DockPanel();
        dock.Children.Add(icon);
        dock.Children.Add(text);

        var card = new Border
        {
            Child = dock, Width = 430, Padding = new Thickness(18, 14, 12, 14), Margin = new Thickness(0, 0, 24, 14),
            CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
            Effect = new DropShadowEffect { BlurRadius = 24, ShadowDepth = 3, Opacity = 0.5 },
        };
        card.SetResourceReference(Border.BackgroundProperty, "AppCardBrush");
        card.SetResourceReference(Border.BorderBrushProperty, "AppAccentBrush");
        AutomationProperties.SetLiveSetting(card, AutomationLiveSetting.Polite);
        Grid.SetRow(card, 1);
        Panel.SetZIndex(card, 40);
        ((Grid)PagesHost.Parent).Children.Add(card);
        return card;
    }
}
