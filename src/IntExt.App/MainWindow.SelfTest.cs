using System.Windows;
using System.Windows.Controls;
using IntExt.Core;

namespace IntExt.App;

/// <summary>Comandi per il collaudo delle righe (App.SelfTestLayout, solo build di prova).</summary>
public partial class MainWindow
{
    internal string SelfTestEnterEdit()
    {
        StartEdit();
        if (_rowsTargets.Count == 0)
            return $"nessuna riga ({(_editPage is { } p ? PageEditor.RowRegions(p).Count : 0)} riquadri; {PageEditor.LastRowsFailure ?? "-"}; {TreeReport(_editPage)})";
        return string.Join("; ", _rowsTargets.Select(t => (t.Board is null ? "pagina" : "grafici") + " " +
                                                          string.Join(" | ", t.Rows.Select(r => $"{r.Columns} col: {string.Join(", ", r.Cards)}"))));
    }

    /// <summary>Quanti riquadri si vedono nell'albero visivo e in quello logico (per capire perché una pagina non ne ha).</summary>
    private static string TreeReport(FrameworkElement? page)
    {
        if (page is null) return "nessuna pagina";
        var cardStyle = Application.Current?.TryFindResource("Card") as Style;
        int visual = 0, borders = 0, cards = 0, otherCards = 0, notFe = 0;
        void Walk(DependencyObject node)
        {
            var n = System.Windows.Media.VisualTreeHelper.GetChildrenCount(node);
            for (var i = 0; i < n; i++)
            {
                var c = System.Windows.Media.VisualTreeHelper.GetChild(node, i);
                visual++;
                if (c is not FrameworkElement) notFe++;
                if (c is Border b)
                {
                    borders++;
                    if (ReferenceEquals(b.Style, cardStyle)) cards++;
                    else if (b.Style is { } st && b.ReadLocalValue(StyleProperty) is not null && st.Setters.Count > 3 && b.Child is not null) otherCards++;
                }
                Walk(c);
            }
        }
        Walk(page);
        int logical = 0;
        void WalkLogical(object node)
        {
            if (node is Border { Style: var s } && ReferenceEquals(s, cardStyle)) logical++;
            if (node is DependencyObject d)
                foreach (var c in LogicalTreeHelper.GetChildren(d)) WalkLogical(c);
        }
        WalkLogical(page);
        var content = (page as ContentControl)?.Content;
        return $"{page.GetType().Name}/{content?.GetType().Name} visibile {page.IsVisible}: visivi {visual} (non FE {notFe}), bordi {borders}, " +
               $"riquadri {cards} (altri stili {otherCards}), riquadri logici {logical}, regioni {PageEditor.Regions(page).Count}";
    }

    /// <summary>Mette l'ultimo riquadro in una riga nuova in cima e dà alla riga seguente una colonna in più.</summary>
    internal string SelfTestChangeRows()
    {
        if (_rowsTargets.FirstOrDefault() is not { } t || t.Rows.Count == 0) return "niente";
        var last = t.Rows[^1].Cards[^1];
        RowsChange(t, r =>
        {
            RowLayout.MoveToNewRow(r, last, 0);
            if (r.Count > 1) RowLayout.SetColumns(r, 1, Math.Min(RowLayout.MaxColumns, r[1].Cards.Count + 1));
        });
        t.Panel.UpdateLayout();
        return string.Join(" | ", t.Rows.Select(r => $"{r.Columns} col: {string.Join(", ", r.Cards)}")) + " · " + t.Panel.DebugReport();
    }

    internal void SelfTestFinish(bool save) => FinishEdit(save);

    /// <summary>Gli elementi di un tipo che in questo momento sono a schermo nella finestra, nell'ordine dell'albero visivo.</summary>
    internal List<T> SelfTestVisible<T>() where T : FrameworkElement
    {
        var found = new List<T>();
        void Walk(DependencyObject node)
        {
            var count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(node);
            for (var i = 0; i < count; i++)
            {
                var child = System.Windows.Media.VisualTreeHelper.GetChild(node, i);
                if (child is UIElement { IsVisible: false }) continue;
                if (child is T match) found.Add(match);
                Walk(child);
            }
        }
        Walk(this);
        return found;
    }

    /// <summary>Per le foto di Impostazioni: scorre la sezione aperta fino in fondo. False se sta tutta nella finestra.</summary>
    internal bool SelfTestScrollSettingsToEnd() => (SettingsPage.Content as SettingsView)?.SelfTestScrollToEnd() == true;

    internal void SelfTestReset()
    {
        StartEdit();
        ResetEditedPage();
        FinishEdit(save: true);
    }
}
