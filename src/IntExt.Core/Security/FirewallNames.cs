namespace IntExt.Core.Security;

/// <summary>Frasi sui firewall di altri prodotti.</summary>
public static class FirewallNames
{
    /// <summary>«il firewall di Norton…», ma solo «ESET Firewall…» se il prodotto si chiama già firewall.</summary>
    public static string TakenOver(IReadOnlyCollection<string> products) =>
        products.Any(p => p.Contains("firewall", StringComparison.OrdinalIgnoreCase))
            ? L.T("firewall-health.has-taken-over-from", string.Join(", ", products))
            : L.T("firewall-health.s-firewall-has-taken-over-from", string.Join(", ", products));
}
