namespace IntExt.Core.Charts;

/// <summary>
/// Aspetto di un grafico scelto dall'utente con il tasto destro: tipo (linee, aree, colonne), serie nascoste,
/// linee della media e del picco, griglia e asse. Si salva a ogni scelta (UiSettings.Charts, per chiave del
/// grafico); i colori delle serie stanno a parte, con gli altri colori. Lo spessore delle linee è uno solo per
/// tutti i grafici (<see cref="GlobalLineWidth"/>).
/// </summary>
public sealed class ChartLook
{
    /// <summary>"Line", "Area" o "Bars"; null = il tipo scelto nella pagina (o quello del grafico).</summary>
    public string? Style { get; set; }

    /// <summary>Serie nascoste, per nome (quello di <see cref="L.SavedName"/>, uguale in ogni lingua).</summary>
    public List<string> Hidden { get; set; } = new();

    /// <summary>Linea tratteggiata alla media di ogni serie mostrata.</summary>
    public bool Average { get; set; }

    /// <summary>Linea punteggiata al valore più alto di ogni serie mostrata.</summary>
    public bool Peak { get; set; }

    /// <summary>True = niente linee della griglia (restano le etichette della scala).</summary>
    public bool HideGrid { get; set; }

    /// <summary>True = niente legenda (dove il grafico ne ha una).</summary>
    public bool HideLegend { get; set; }

    /// <summary>True = niente valori scritti accanto alle barre (grafici a barre orizzontali).</summary>
    public bool HideValues { get; set; }

    /// <summary>
    /// Asse verticale scelto col tasto destro: null = da zero al massimo dei dati (come sempre), "Fit" = stretto sui dati
    /// (minimo e massimo arrotondati), "Manual" = da <see cref="AxisMin"/> a <see cref="AxisMax"/>.
    /// </summary>
    public string? Axis { get; set; }

    /// <summary>Minimo e massimo dell'asse manuale, nell'unità del grafico (es. millisecondi).</summary>
    public double? AxisMin { get; set; }
    public double? AxisMax { get; set; }

    /// <summary>Grafici di prove (latenza storica): true = niente fascia fra minimo e massimo di ogni prova.</summary>
    public bool HideRange { get; set; }

    /// <summary>Grafici di prove (latenza storica): true = niente linea di tendenza.</summary>
    public bool HideTrend { get; set; }

    /// <summary>
    /// Grafici di prove (latenza storica): true = l'asse del tempo copre sempre tutto il periodo scelto; false (normale) = si
    /// stringe sul tratto in cui ci sono prove.
    /// </summary>
    public bool FullPeriod { get; set; }

    public bool IsHidden(string series) => Hidden.Contains(L.SavedName(series), StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Mostra o nasconde una serie. Non si può nascondere l'ultima serie visibile fra <paramref name="all"/>:
    /// in quel caso non cambia nulla e restituisce false.
    /// </summary>
    public bool SetHidden(string series, bool hidden, IEnumerable<string> all)
    {
        if (!hidden)
        {
            return Hidden.RemoveAll(h => string.Equals(h, L.SavedName(series), StringComparison.OrdinalIgnoreCase)) > 0;
        }
        if (IsHidden(series)) return false;
        var visible = all.Count(s => !IsHidden(s));
        if (visible <= 1) return false;
        Hidden.Add(L.SavedName(series));
        return true;
    }

    /// <summary>
    /// Spessore scelto in Impostazioni › Aspetto per tutti i grafici, in pixel; 0 = quello normale di ogni grafico.
    /// Fino alla 1.2.8 ogni grafico poteva avere anche uno spessore suo dal tasto destro: ora vale questo per tutti.
    /// </summary>
    public static double GlobalLineWidth { get; set; }

    /// <summary>Spessore effettivo delle linee: quello di Impostazioni, altrimenti il normale del grafico.</summary>
    public static double LineWidth(double normal = 2) =>
        GlobalLineWidth > 0 ? Math.Clamp(GlobalLineWidth, 0.5, 6) : normal;

    /// <summary>True se è tutto come all'inizio (niente da salvare). Si calcola: nel file delle impostazioni non va.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsDefault =>
        Style is null && Hidden.Count == 0 && !Average && !Peak && !HideGrid && !HideLegend && !HideValues &&
        Axis is null && !HideRange && !HideTrend && !FullPeriod;

    public ChartLook Clone() => new()
    {
        Style = Style, Hidden = new List<string>(Hidden), Average = Average, Peak = Peak, HideGrid = HideGrid,
        HideLegend = HideLegend, HideValues = HideValues, Axis = Axis, AxisMin = AxisMin, AxisMax = AxisMax,
        HideRange = HideRange, HideTrend = HideTrend, FullPeriod = FullPeriod,
    };

    /// <summary>Media e picco dei valori (ignora i NaN); null se non ce ne sono.</summary>
    public static (double Average, double Peak)? Stats(IEnumerable<double> values)
    {
        double sum = 0, peak = double.MinValue;
        var n = 0;
        foreach (var v in values)
        {
            if (double.IsNaN(v)) continue;
            sum += v;
            peak = Math.Max(peak, v);
            n++;
        }
        return n == 0 ? null : (sum / n, peak);
    }
}
