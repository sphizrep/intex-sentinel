using System.Windows;
using System.Windows.Controls;
using IntExt.Core.NetOps;

namespace IntExt.App;

/// <summary>
/// Mini finestra di una RiR Query passata (doppio clic nel Registro): i dati salvati allora, senza contattare Internet.
/// «Cerca di nuovo» rimanda alla scheda RiR Query con il testo già scritto.
/// </summary>
public sealed class RirResultWindow : Window
{
    /// <summary>La vista dentro la finestra (per il collaudo della build, che ne fotografa le tre parti).</summary>
    internal RirResultView View { get; }

    public RirResultWindow(RirResult result, Window? owner, Action<string>? searchAgain)
    {
        if (owner is not null)
        {
            Owner = owner;
            Icon = owner.Icon;
        }
        Title = $"{result.Query} · RiR Query del {result.Time.LocalDateTime:dd/MM/yyyy HH:mm}";
        SetResourceReference(BackgroundProperty, "AppPageBrush");
        Width = 1100;
        Height = 760;
        MinWidth = 640;
        MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var view = new RirResultView();
        View = view;
        view.Show(result, saved: true);
        view.Prefill = text => { searchAgain?.Invoke(text); };
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        if (searchAgain is not null)
        {
            var again = UiParts.Button("Cerca di nuovo", () => searchAgain(result.Query));
            again.ToolTip = "Apre la scheda RiR Query con lo stesso testo: la ricerca parte solo quando premi «Cerca».";
            DockPanel.SetDock(again, Dock.Right);
            header.Children.Add(again);
        }
        header.Children.Add(new TextBlock { Text = result.Query, FontSize = 20, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        var body = new DockPanel { Margin = new Thickness(18) };
        DockPanel.SetDock(header, Dock.Top);
        body.Children.Add(header);
        body.Children.Add(new ScrollViewer { Content = view, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = body;
    }
}
