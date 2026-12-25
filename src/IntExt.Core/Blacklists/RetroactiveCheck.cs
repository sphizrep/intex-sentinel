using System.Net;
using IntExt.Core.NetControl;

namespace IntExt.Core.Blacklists;

/// <summary>
/// Controllo retroattivo: dopo il download di una lista, quali destinazioni dello storico del traffico ci sono entrate.
/// Contano solo le liste che avvisano o bloccano (non quelle spente o in "solo nota").
/// </summary>
public static class RetroactiveCheck
{
    public sealed record Finding(HistoryContact Contact, string Address, IReadOnlyList<ListHit> Hits);

    public static List<Finding> Find(IEnumerable<HistoryContact> contacts, BlacklistMatcher matcher, string listId)
    {
        var result = new List<Finding>();
        foreach (var c in contacts)
        {
            if (!IPAddress.TryParse(c.Remote, out var ip)) continue;
            var hits = matcher.Hits(ip, c.Host);
            if (!hits.Any(h => h.Id == listId && h.Mode is ListMode.Alert or ListMode.AutoBlock)) continue;
            result.Add(new Finding(c, ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4().ToString() : ip.ToString(), hits));
        }
        return result.OrderByDescending(f => f.Contact.LastHour).ToList();
    }
}
