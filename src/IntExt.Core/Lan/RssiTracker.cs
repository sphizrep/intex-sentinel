namespace IntExt.Core.Lan;

/// <summary>
/// Tiene vivi i dBm del Wi-Fi. Molte schede rinnovano l'RSSI che Windows espone (e quello dell'elenco degli access point)
/// solo a ogni scansione, cioè ogni minuto o più, mentre la qualità in % della connessione si aggiorna di continuo.
/// Quando l'RSSI resta fermo ma la qualità cambia, i dBm si ricavano dalla qualità (scala di Windows: 0% = −100,
/// 100% = −50) corretta dello scarto misurato all'ultimo RSSI vero, e la lettura viene segnata come stimata.
/// </summary>
public sealed class RssiTracker
{
    /// <summary>Scarto massimo accettato tra RSSI vero e dBm dalla qualità (oltre, la scheda usa una scala diversa).</summary>
    public const int MaxOffset = 15;

    private string? _bssid;
    private int? _lastRaw;
    private int? _qualityAtRaw;
    private int _offset;

    /// <summary>Corregge la lettura sul posto: <see cref="WifiReading.Rssi"/> viene stimato se è fermo e la qualità no.</summary>
    public void Apply(WifiReading r)
    {
        if (!r.Connected || r.Rssi is not { } raw)
        {
            Reset();
            return;
        }
        if (r.Bssid != _bssid)
        {
            Reset();
            _bssid = r.Bssid;
        }
        if (r.Quality is not { } quality)
        {
            _lastRaw = raw;
            _qualityAtRaw = null;
            return;
        }
        var fromQuality = quality / 2 - 100;
        if (raw != _lastRaw || _qualityAtRaw is null)
        {
            // RSSI nuovo: lo si usa così com'è e si misura lo scarto rispetto alla qualità.
            _lastRaw = raw;
            _qualityAtRaw = quality;
            _offset = Math.Clamp(raw - fromQuality, -MaxOffset, MaxOffset);
            return;
        }
        if (quality == _qualityAtRaw) return;
        r.Rssi = Math.Clamp(fromQuality + _offset, -110, -1);
        r.RssiEstimated = true;
    }

    private void Reset()
    {
        _bssid = null;
        _lastRaw = null;
        _qualityAtRaw = null;
        _offset = 0;
    }
}
