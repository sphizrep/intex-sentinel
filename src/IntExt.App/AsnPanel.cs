using System.Windows;
using System.Windows.Controls;
using IntExt.Core.Blacklists;
using IntExt.Core.NetOps;
using static IntExt.App.UiParts;

namespace IntExt.App;

/// <summary>
/// Net-Ops · Sentinella · Database ASN: interruttore «Ricerca ASN», data dell'ultimo aggiornamento, avviso oltre 7 giorni
/// (senza scaricare nulla), «Aggiorna database ASN» ed «Elimina database». Si scarica solo col pulsante.
/// </summary>
public sealed class AsnPanel
{
    private readonly CheckBox _enabled = new()
    {
        Content = "Ricerca ASN", VerticalAlignment = VerticalAlignment.Center,
        ToolTip = "Accesa: il traceroute mostra la rete (ASN), il titolare e il Paese di ogni passaggio, letti dal database sul PC.\n" +
                  "Spenta: niente colonna né riga del percorso, il database non viene letto e l'avviso dei 7 giorni non compare.",
    };
    private readonly TextBlock _when = Big();
    private readonly TextBlock _age = Caption("", wrap: true);
    private readonly TextBlock _numbers = Caption("", wrap: true);
    private readonly TextBlock _warning = Caption("", wrap: true);
    private readonly Button _update;
    private readonly Button _delete;

    public Border Card { get; }

    public AsnPanel()
    {
        _enabled.IsChecked = AsnStore.Enabled;
        _enabled.Click += (_, _) => AsnStore.Enabled = _enabled.IsChecked == true;
        // Sulla pagina il pulsante in evidenza è uno solo, «Aggiorna tutto»: quelli dei riquadri sono normali.
        _update = Button("Aggiorna database ASN", () => _ = AsnStore.UpdateAsync());
        _update.ToolTip = "Scarica adesso iptoasn.com (blocchi IP → reti), i nomi delle reti del RIPE e i file dei 5 registri (RIR).\n" +
                          "Circa 20 MB di download. Si scaricano file interi uguali per tutti: nessun indirizzo esce dal PC.";
        _delete = Button("Elimina database", () =>
        {
            if (MessageBox.Show(Window.GetWindow(Card)!, "Eliminare il database ASN dal PC? Si può riscaricare con «Aggiorna database ASN».",
                    "InteX Sentinel", MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK)
                AsnStore.Delete();
        });
        _delete.Margin = new Thickness(8, 0, 0, 0);
        _warning.Foreground = WarnBrush;
        _warning.Margin = new Thickness(0, 6, 0, 0);
        _numbers.Margin = new Thickness(0, 4, 0, 0);
        var sources = Caption("Fonti: iptoasn.com (blocchi IP → ASN dalle tabelle BGP, pubblico dominio), RIPE NCC asn.txt (titolari) e i file " +
                              "«delegated» di RIPE NCC, ARIN, APNIC, LACNIC e AFRINIC (registro e Paese). Il confronto con gli indirizzi del " +
                              "traceroute avviene sul PC: nessun indirizzo viene inviato.", wrap: true);
        sources.Margin = new Thickness(0, 8, 0, 0);
        var buttons = Inline(_update, _delete);
        buttons.Margin = new Thickness(0, 8, 0, 0);
        var body = new StackPanel();
        var about = Caption("nomi delle reti nel traceroute");
        about.TextTrimming = TextTrimming.CharacterEllipsis;
        body.Children.Add(Header("Database ASN", about, _enabled));
        body.Children.Add(Caption("Ultimo aggiornamento"));
        body.Children.Add(_when);
        body.Children.Add(_age);
        body.Children.Add(_numbers);
        body.Children.Add(_warning);
        body.Children.Add(buttons);
        body.Children.Add(sources);
        Card = UiParts.Card(body);
        Note(Card, "Si aggiorna solo quando premi «Aggiorna database ASN»: nessun download automatico.");
        AsnStore.Changed += Reload;
        Card.Unloaded += (_, _) => AsnStore.Changed -= Reload;
        Card.Loaded += (_, _) => { AsnStore.Changed -= Reload; AsnStore.Changed += Reload; Reload(); };
        Reload();
    }

    public void Reload()
    {
        var meta = AsnStore.Meta;
        var now = DateTimeOffset.Now;
        _enabled.IsChecked = AsnStore.Enabled;
        var available = AsnStore.Available;
        _when.Text = available && meta.LastUpdate is { } t ? t.LocalDateTime.ToString("dd/MM/yyyy HH:mm") : "mai";
        _age.Text = AsnStore.Updating ? $"Download in corso: {AsnStore.Progress}…"
            : available ? ListFreshness.Age(meta.LastUpdate, now) + (AsnStore.Enabled ? "" : " · Ricerca ASN spenta: il database non viene letto")
            : "Il database non è sul PC: premi «Aggiorna database ASN» per scaricarlo (circa 20 MB).";
        _numbers.Text = available && meta.Ranges > 0
            ? $"{meta.Networks:N0} reti (ASN) · {meta.Ranges:N0} blocchi di indirizzi · {meta.Bytes / 1024.0 / 1024.0:0.#} MB su disco"
            : "";
        var stale = AsnStore.Enabled && !AsnStore.Updating && available && ListFreshness.IsStale(meta.LastUpdate, now);
        var warning = AsnStore.Error ?? (stale ? "Il database ha più di 7 giorni: le reti cambiate di recente potrebbero avere il nome vecchio. " +
                                                 "Nulla è stato scaricato: premi «Aggiorna database ASN» quando vuoi." : null);
        _warning.Text = warning ?? "";
        _warning.Visibility = warning is null ? Visibility.Collapsed : Visibility.Visible;
        _update.IsEnabled = !AsnStore.Updating;
        _update.Content = AsnStore.Updating ? "Aggiornamento in corso…" : "Aggiorna database ASN";
        _delete.IsEnabled = !AsnStore.Updating && available;
    }
}
