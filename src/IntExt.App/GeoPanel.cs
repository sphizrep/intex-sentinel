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
        Content = "Mappa e posizione delle destinazioni", VerticalAlignment = VerticalAlignment.Center,
        ToolTip = "Accesa: la mappa di Rete › Panoramica e la colonna Paese di Rete · Connessioni mostrano dove si trovano le destinazioni, lette dal file sul PC.\n" +
                  "Spenta: niente mappa né colonna Paese, il file non viene letto né scaricato e l'avviso dei 35 giorni non compare.",
    };
    private readonly RadioButton _city = new() { Content = "Città · DB-IP City Lite", GroupName = "geoKind", Margin = new Thickness(0, 4, 0, 0) };
    private readonly RadioButton _country = new() { Content = "Paese · DB-IP Country Lite", GroupName = "geoKind", Margin = new Thickness(0, 4, 0, 0) };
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
        _city.ToolTip = "Linee verso le città, con posizione approssimata. Download circa 120 MB, circa 130 MB sul disco.\n" +
                        "Il file resta sul disco e si legge a pezzi: pochi MB di memoria.";
        _country.ToolTip = "Solo il Paese (le linee vanno al centro del Paese). Download circa 8 MB, circa 16 MB sul disco.";
        _city.Checked += (_, _) => GeoStore.WantedKind = GeoPrecision.City;
        _country.Checked += (_, _) => GeoStore.WantedKind = GeoPrecision.Country;
        // Sulla pagina il pulsante in evidenza è uno solo, «Aggiorna tutto»: quelli dei riquadri sono normali.
        _update = Button("Aggiorna database geografico", () => _ = GeoStore.UpdateAsync());
        _update.ToolTip = "Scarica adesso il file del mese da DB-IP (download.db-ip.com). È un file intero uguale per tutti:\n" +
                          "nessun indirizzo esce dal PC, il confronto avviene qui.";
        _delete = Button("Elimina database", () =>
        {
            if (MessageBox.Show(Window.GetWindow(Card)!, "Eliminare il database geografico dal PC? Si può riscaricare con «Aggiorna database geografico».",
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
        var sources = Caption("Fonte: DB-IP Lite (db-ip.com), aggiornata dal fornitore una volta al mese, licenza CC BY 4.0. " +
                              "Il confronto con gli indirizzi avviene sul PC: nessun indirizzo viene inviato. ", wrap: true);
        sources.Inlines.Add(link);
        sources.Margin = new Thickness(0, 8, 0, 0);
        var buttons = Inline(_update, _delete);
        buttons.Margin = new Thickness(0, 8, 0, 0);
        var kind = new StackPanel { Margin = new Thickness(0, 6, 0, 8) };
        kind.Children.Add(Caption("Dettaglio"));
        kind.Children.Add(_city);
        kind.Children.Add(_country);
        var body = new StackPanel();
        // L'interruttore a destra del titolo, come nel riquadro del database ASN.
        // Nella finestra stretta la frase accanto al titolo finisce con i puntini, invece di essere tagliata a metà.
        var about = Caption("posizione delle destinazioni sulla mappa");
        about.TextTrimming = TextTrimming.CharacterEllipsis;
        body.Children.Add(Header("Database geografico", about, _enabled));
        body.Children.Add(kind);
        body.Children.Add(Caption("Ultimo aggiornamento"));
        body.Children.Add(_when);
        body.Children.Add(_age);
        body.Children.Add(_numbers);
        body.Children.Add(_warning);
        body.Children.Add(buttons);
        body.Children.Add(sources);
        Card = UiParts.Card(body);
        Note(Card, "Si aggiorna solo quando premi «Aggiorna database geografico»: nessun download automatico.");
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
        _when.Text = available is not null && meta.LastUpdate is { } t ? t.LocalDateTime.ToString("dd/MM/yyyy HH:mm") : "mai";
        var wanted = GeoStore.WantedKind;
        _age.Text = GeoStore.Updating ? $"Download in corso: {GeoStore.Progress}…"
            : available is null ? $"Il database non è sul PC: premi «Aggiorna database geografico» per scaricarlo ({GeoSources.DownloadSize(wanted)}). " +
                                  "Intanto la mappa usa il Paese della rete (database ASN), meno preciso."
            : ListFreshness.Age(meta.LastUpdate, now) + (on ? "" : " · mappa spenta: il database non viene letto")
              + (available != wanted ? $" · sul PC c'è la versione {(available == GeoPrecision.City ? "città" : "Paese")}: premi «Aggiorna» per passare a quella scelta" : "");
        _numbers.Text = available is not null && meta.Bytes > 0
            ? $"{(available == GeoPrecision.City ? "Città" : "Paesi")} · {meta.Bytes / 1024.0 / 1024.0:0.#} MB sul disco" +
              (meta.BuildTime is { } b ? $" · file di DB-IP del {b.LocalDateTime:dd/MM/yyyy}" : "")
            : "";
        var stale = on && !GeoStore.Updating && available is not null && meta.LastUpdate is { } last && now - last > GeoSources.StaleAfter;
        var warning = GeoStore.Error ?? (stale ? "Il database ha più di 35 giorni: alcune posizioni potrebbero essere vecchie. " +
                                                 "Nulla è stato scaricato: premi «Aggiorna database geografico» quando vuoi." : null);
        _warning.Text = warning ?? "";
        _warning.Visibility = warning is null ? Visibility.Collapsed : Visibility.Visible;
        _update.IsEnabled = on && !GeoStore.Updating;
        _update.Content = GeoStore.Updating ? "Aggiornamento in corso…" : "Aggiorna database geografico";
        _delete.IsEnabled = !GeoStore.Updating && available is not null;
    }
}
