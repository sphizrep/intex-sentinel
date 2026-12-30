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
    private Grid? _updateCard;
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
        _updateCardTitle!.Text = L.T("main.version-is-out", offer);
        AutomationProperties.SetName(_updateCard, _updateCardTitle.Text);
        _updateCard.Visibility = Visibility.Visible;
    }

    /// <summary>Il riquadro, per le foto di prova; null se non è a schermo.</summary>
    internal FrameworkElement? SelfTestUpdateCard => _updateCard is { IsVisible: true } card ? card : null;

    private Grid BuildUpdateCard(Version current)
    {
        var icon = new TextBlock { Text = "\uE896", FontSize = 22, Margin = new Thickness(0, 2, 14, 0), VerticalAlignment = VerticalAlignment.Top };
        icon.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
        icon.SetResourceReference(TextBlock.ForegroundProperty, "AppAccentBrush");
        DockPanel.SetDock(icon, Dock.Left);

        _updateCardTitle = UiParts.Title("");
        var detail = UiParts.Caption(L.T("main.you-have", current), wrap: true);
        detail.Margin = new Thickness(0, 4, 0, 0);

        var buttons = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        void Add(string text, Action click, bool accent = false)
        {
            var button = UiParts.Button(text, click, accent: accent);
            button.Margin = new Thickness(0, 4, 8, 0);
            buttons.Children.Add(button);
        }
        Add(L.T("main.update"), () => UpdateWindow.Open(this), accent: true);
        Add(L.T("main.later"), () =>
        {
            StartupUpdateCheck.Postponed = _updateOffered;
            RefreshUpdateCard();
        });
        Add(L.T("main.skip-this-version"), () =>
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
        };
        card.SetResourceReference(Border.BackgroundProperty, "AppCardBrush");
        card.SetResourceReference(Border.BorderBrushProperty, "AppAccentBrush");
        var layers = UiParts.Shadowed(card, new DropShadowEffect { BlurRadius = 24, ShadowDepth = 3, Opacity = 0.5 });
        AutomationProperties.SetLiveSetting(layers, AutomationLiveSetting.Polite);
        Grid.SetRow(layers, 1);
        Panel.SetZIndex(layers, 40);
        ((Grid)PagesHost.Parent).Children.Add(layers);
        return layers;
    }
}
