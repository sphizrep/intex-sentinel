using System.ComponentModel;

namespace IntExt.App;

/// <summary>
/// Base delle righe di tabelle che cambiano da sole (connessioni, processi, programmi):
/// RowSync le segna come "nuove" per qualche secondo quando compaiono e come "sparite" poco prima di toglierle,
/// così l'occhio vede cosa è cambiato senza che la tabella salti.
/// </summary>
public abstract class LiveRow : INotifyPropertyChanged
{
    private bool _isNew, _isGone;

    /// <summary>Comparsa da pochi secondi.</summary>
    public bool IsNew
    {
        get => _isNew;
        set
        {
            if (_isNew == value) return;
            _isNew = value;
            Raise(nameof(IsNew));
        }
    }

    /// <summary>Non esiste più: resta attenuata per qualche secondo, poi esce dalla tabella.</summary>
    public bool IsGone
    {
        get => _isGone;
        set
        {
            if (_isGone == value) return;
            _isGone = value;
            Raise(nameof(IsGone));
        }
    }

    protected void Raise(string property) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));

    /// <summary>Tutte le proprietà sono cambiate (nuovi dati per la stessa riga).</summary>
    protected void RaiseAll() => Raise(string.Empty);

    public event PropertyChangedEventHandler? PropertyChanged;
}
