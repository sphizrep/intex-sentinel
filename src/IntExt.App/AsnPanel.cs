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
        Content = L.T("asn.asn-lookup"), VerticalAlignment = VerticalAlignment.Center,
        ToolTip = L.T("asn.traceroute-shows-network-asn-owner-and"),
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
        _update = Button(L.T("asn.update-asn-database"), () => _ = AsnStore.UpdateAsync());
        _update.ToolTip = L.T("asn.downloads-files-from-iptoasn-com-ripe");
        _delete = Button(L.T("asn.delete-database"), () =>
        {
            if (MessageBox.Show(Window.GetWindow(Card)!, L.T("asn.delete-asn-database-from-this-pc"),
                    "InteX Sentinel", MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK)
                AsnStore.Delete();
        });
        _delete.Margin = new Thickness(8, 0, 0, 0);
        _warning.Foreground = WarnBrush;
        _warning.Margin = new Thickness(0, 6, 0, 0);
        _numbers.Margin = new Thickness(0, 4, 0, 0);
        var sources = Caption(L.T("asn.sources-iptoasn-com-public-domain-ripe"), wrap: true);
        sources.Margin = new Thickness(0, 8, 0, 0);
        var buttons = Inline(_update, _delete);
        buttons.Margin = new Thickness(0, 8, 0, 0);
        var body = new StackPanel();
        var about = Caption(L.T("asn.network-names-in-traceroute"));
        about.TextTrimming = TextTrimming.CharacterEllipsis;
        body.Children.Add(Header(L.T("asn.asn-database"), about, _enabled));
        body.Children.Add(Caption(L.T("asn.last-updated")));
        body.Children.Add(_when);
        body.Children.Add(_age);
        body.Children.Add(_numbers);
        body.Children.Add(_warning);
        body.Children.Add(buttons);
        body.Children.Add(sources);
        Card = UiParts.Card(body);
        Note(Card, "");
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
        _when.Text = available && meta.LastUpdate is { } t ? t.LocalDateTime.ToString("dd/MM/yyyy HH:mm") : L.T("asn.never");
        _age.Text = AsnStore.Updating ? L.T("asn.downloading", AsnStore.Progress)
            : available ? ListFreshness.Age(meta.LastUpdate, now) + (AsnStore.Enabled ? "" : L.T("asn.asn-lookup-off-database-isnt-read"))
            : L.T("asn.database-isnt-on-this-pc-about");
        _numbers.Text = available && meta.Ranges > 0
            ? L.T("asn.networks-asn-address-blocks-mb-on", meta.Networks, meta.Ranges, meta.Bytes / 1024.0 / 1024.0)
            : "";
        var stale = AsnStore.Enabled && !AsnStore.Updating && available && ListFreshness.IsStale(meta.LastUpdate, now);
        var warning = AsnStore.Error ?? (stale ? L.T("asn.database-is-more-than-7-days") : null);
        _warning.Text = warning ?? "";
        _warning.Visibility = warning is null ? Visibility.Collapsed : Visibility.Visible;
        _update.IsEnabled = !AsnStore.Updating;
        _update.Content = AsnStore.Updating ? L.T("asn.updating") : L.T("asn.update-asn-database");
        _delete.IsEnabled = !AsnStore.Updating && available;
    }
}
