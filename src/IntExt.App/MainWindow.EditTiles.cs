using System.Windows.Input;
using IntExt.Core;

namespace IntExt.App;

/// <summary>
/// La mia pagina in «Personalizza». I suoi riquadri non stanno nelle righe delle altre pagine: sono piccoli e tanti, in
/// una griglia a dodici colonne che è la pagina stessa a tenere (<see cref="MyPageView"/>). Pulsante, barra, cornici,
/// linea di inserimento, tastiera e menu sono però gli stessi di ogni pagina. Qui c'è solo quello che cambia: a chi si
/// chiede di spostare, ridimensionare o togliere un riquadro. Togliere non è nascondere: un riquadro tolto resta in
/// basso, fra i «Riquadri tolti», finché non si preme «Fine»; dopo, per riaverlo, lo si aggiunge di nuovo.
/// </summary>
public partial class MainWindow
{
    /// <summary>La mia pagina, mentre la si personalizza; null su tutte le altre pagine.</summary>
    private MyPageView? _myPageEdit;

    private void EnterTilesEdit(MyPageView my)
    {
        _myPageEdit = my;
        my.TilesChanged += TilesChanged;
        my.TilesMoved += QueueCardOrder;
        my.BeginEdit();
    }

    /// <summary>Fine tiene i cambi, che La mia pagina ha già salvato uno per uno; Annulla le fa rimettere i riquadri com'erano.</summary>
    private void LeaveTilesEdit(bool save)
    {
        if (_myPageEdit is not { } my) return;
        _myPageEdit = null;
        my.TilesChanged -= TilesChanged;
        my.TilesMoved -= QueueCardOrder;
        my.EndEdit(save);
    }

    /// <summary>
    /// La pagina ha ricostruito i suoi riquadri (uno tolto o rimesso, un'altra pagina personale, un riquadro aggiunto): le
    /// cornici passano a quelli nuovi, e la tastiera ritrova il riquadro che aveva.
    /// </summary>
    private void TilesChanged()
    {
        if (_editing && _myPageEdit is not null) RefreshEditOverlay();
    }

    /// <summary>Rimette nella pagina un riquadro tolto (dalla lista in basso): diventa quello scelto, così si vede dov'è tornato.</summary>
    private void RestoreTile(string key)
    {
        if (_myPageEdit is not { } my) return;
        _focusAfterRefresh = key;
        if (!my.RestoreTile(key)) _focusAfterRefresh = null;
    }

    private static TileArrow ArrowOf(Key arrow) => arrow switch
    {
        Key.Left => TileArrow.Left,
        Key.Right => TileArrow.Right,
        Key.Up => TileArrow.Up,
        _ => TileArrow.Down,
    };
}
