using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using IntExt.Core.Blacklists;
using IntExt.Core.Geo;
using static IntExt.App.UiParts;

namespace IntExt.App;

/// <summary>
/// Net-Ops · Sentinella · Database geografico: interruttore «Mappa e posizione delle destinazioni», dettaglio Città o Paese,
/// data dell'ultimo aggiornamento, avviso oltre 35 giorni (senza scaricare nulla), «Aggiorna database geografico» ed «Elimina database».
/// </summary>
public sealed class GeoPanel
{
    private readonly CheckBox _enabled = new()
    {
        Content = L.T("geo.map-and-location-destinations"), VerticalAlignment = VerticalAlignment.Center,
        ToolTip = L.T("geo.map-and-country-column-show-where"),
    };
    private readonly RadioButton _city = new() { Content = L.T("geo.city-db-ip-city-lite"), GroupName = "geoKind", Margin = new Thickness(0, 4, 0, 0) };
    private readonly RadioButton _country = new() { Content = L.T("geo.country-db-ip-country-lite"), GroupName = "geoKind", Margin = new Thickness(0, 4, 0, 0) };
    private readonly TextBlock _when = Big();
    private readonly TextBlock _age = Caption("", wrap: true);
    private readonly TextBlock _numbers = Caption("", wrap: true);
    private readonly TextBlock _warning = Caption("", wrap: true);
    private readonly Button _update;
    private readonly Button _delete;

    public Border Card { get; }

    public GeoPanel()
    {
        _enabled.Click += (_, _) => GeoStore.Enabled = _enabled.IsChecked == true;
        _city.ToolTip = L.T("geo.lines-to-cities-about-120-mb");
        _country.ToolTip = L.T("geo.country-only-about-8-mb-to");
        _city.Checked += (_, _) => GeoStore.WantedKind = GeoPrecision.City;
        _country.Checked += (_, _) => GeoStore.WantedKind = GeoPrecision.Country;
        // Sulla pagina il pulsante in evidenza è uno solo, «Aggiorna tutto»: quelli dei riquadri sono normali.
        _update = Button(L.T("geo.update-geographic-database"), () => _ = GeoStore.UpdateAsync());
        _update.ToolTip = L.T("geo.downloads-this-months-file-from-db");
        _delete = Button(L.T("geo.delete-database"), () =>
        {
            if (MessageBox.Show(Window.GetWindow(Card)!, L.T("geo.delete-geographic-database-from-this-pc"),
                    "InteX Sentinel", MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK)
                GeoStore.Delete();
        });
        _delete.Margin = new Thickness(8, 0, 0, 0);
        _warning.Foreground = WarnBrush;
        _warning.Margin = new Thickness(0, 6, 0, 0);
        _numbers.Margin = new Thickness(0, 4, 0, 0);
        // Spazi non separabili: il collegamento va a capo intero, mai spezzato a metà.
        var link = new Hyperlink(new Run(GeoSources.Attribution.Replace(' ', '\u00A0'))) { NavigateUri = GeoSources.AttributionUrl };
        link.RequestNavigate += (_, e) => Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
        var sources = Caption(L.T("geo.source-db-ip-lite-db-ip"), wrap: true);
        sources.Inlines.Add(link);
        sources.Margin = new Thickness(0, 8, 0, 0);
        var buttons = Inline(_update, _delete);
        buttons.Margin = new Thickness(0, 8, 0, 0);
        var kind = new StackPanel { Margin = new Thickness(0, 6, 0, 8) };
        kind.Children.Add(Caption(L.T("geo.detail")));
        kind.Children.Add(_city);
        kind.Children.Add(_country);
        var body = new StackPanel();
        // L'interruttore a destra del titolo, come nel riquadro del database ASN.
        // Nella finestra stretta la frase accanto al titolo finisce con i puntini, invece di essere tagliata a metà.
        var about = Caption(L.T("geo.location-destinations-on-map"));
        about.TextTrimming = TextTrimming.CharacterEllipsis;
        body.Children.Add(Header(L.T("geo.geographic-database"), about, _enabled));
        body.Children.Add(kind);
        body.Children.Add(Caption(L.T("geo.last-updated")));
        body.Children.Add(_when);
        body.Children.Add(_age);
        body.Children.Add(_numbers);
        body.Children.Add(_warning);
        body.Children.Add(buttons);
        body.Children.Add(sources);
        Card = UiParts.Card(body);
        Note(Card, "");
        GeoStore.Changed += Reload;
        Card.Unloaded += (_, _) => GeoStore.Changed -= Reload;
        Card.Loaded += (_, _) => { GeoStore.Changed -= Reload; GeoStore.Changed += Reload; Reload(); };
        Reload();
    }

    public void Reload()
    {
        if (!Card.Dispatcher.CheckAccess()) { Card.Dispatcher.BeginInvoke(Reload); return; }
        var meta = GeoStore.Meta;
        var now = DateTimeOffset.Now;
        var on = GeoStore.Enabled;
        _enabled.IsChecked = on;
        _city.IsChecked = GeoStore.WantedKind == GeoPrecision.City;
        _country.IsChecked = GeoStore.WantedKind == GeoPrecision.Country;
        _city.IsEnabled = _country.IsEnabled = on && !GeoStore.Updating;
        var available = GeoStore.AvailableKind;
        _when.Text = available is not null && meta.LastUpdate is { } t ? t.LocalDateTime.ToString("dd/MM/yyyy HH:mm") : L.T("geo.never");
        var wanted = GeoStore.WantedKind;
        _age.Text = GeoStore.Updating ? L.T("geo.downloading", GeoStore.Progress)
            : available is null ? L.T("geo.database-isnt-on-this-pc", GeoSources.DownloadSize(wanted))
            : ListFreshness.Age(meta.LastUpdate, now) + (on ? "" : L.T("geo.map-off-database-isnt-read"))
              + (available != wanted ? L.T("geo.this-pc-has-version-press-update", available == GeoPrecision.City ? L.T("geo.city") : L.T("geo.country")) : "");
        _numbers.Text = available is not null && meta.Bytes > 0
            ? L.T("geo.mb-on-disk", available == GeoPrecision.City ? L.T("geo.cities") : L.T("geo.countries"), meta.Bytes / 1024.0 / 1024.0, meta.BuildTime is { } b ? L.T("geo.db-ip-file-from", b.LocalDateTime) : "")
            : "";
        var stale = on && !GeoStore.Updating && available is not null && meta.LastUpdate is { } last && now - last > GeoSources.StaleAfter;
        var warning = GeoStore.Error ?? (stale ? L.T("geo.database-is-more-than-35-days") : null);
        _warning.Text = warning ?? "";
        _warning.Visibility = warning is null ? Visibility.Collapsed : Visibility.Visible;
        _update.IsEnabled = on && !GeoStore.Updating;
        _update.Content = GeoStore.Updating ? L.T("geo.updating") : L.T("geo.update-geographic-database");
        _delete.IsEnabled = !GeoStore.Updating && available is not null;
    }
}
