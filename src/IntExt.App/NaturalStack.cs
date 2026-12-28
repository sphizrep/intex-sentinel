using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace IntExt.App;

/// <summary>
/// Colonna di contenuti lunghi quanto serve, dentro una pagina che scorre (<see cref="LowWindowScroll"/>): i figli stanno
/// alla loro altezza, come in uno StackPanel, e la pagina viene a sapere quanta ne occorre in tutto
/// (<see cref="FloorStack.FloorOf"/>). Con uno StackPanel semplice la pagina non lo sapeva: la colonna non può chiedere
/// più dello spazio che ha avuto, quindi il contenuto oltre il fondo della finestra restava tagliato e non si poteva
/// scorrere (risultato di «RiR, BGP e DNS» sul portatile, viste «Show route» e «Propagazione», 1.5.1).
/// Va usata per contenuti di lunghezza limitata: un elenco che può crescere senza fine resta una tabella.
/// </summary>
public sealed class NaturalStack : StackPanel
{
    /// <summary>Altezza di tutti i figli visibili, alla larghezza dell'ultima misura (senza il margine della colonna).</summary>
    public double NeededHeight { get; private set; }

    protected override Size MeasureOverride(Size constraint)
    {
        var natural = base.MeasureOverride(new Size(constraint.Width, double.PositiveInfinity));
        if (Math.Abs(natural.Height - NeededHeight) >= 0.5)
        {
            NeededHeight = natural.Height;
            // Il contenuto è cambiato a finestra ferma (una ricerca finita, un'altra vista): la cornice rifà i conti.
            for (var e = VisualTreeHelper.GetParent(this); e is not null; e = VisualTreeHelper.GetParent(e))
                if (e is LowWindowScroll scroll) { scroll.FloorChanged(this); break; }
        }
        return natural;
    }
}
