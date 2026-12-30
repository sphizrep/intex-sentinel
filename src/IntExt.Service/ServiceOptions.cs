using System.Security.Principal;
using IntExt.Core;

namespace IntExt.Service;

/// <summary>
/// Opzioni da riga di comando del servizio. L'installazione passa <c>--allowed-sid</c> con il SID dell'utente
/// che potrà parlare con il servizio; se manca (avvio manuale in console) vale l'utente corrente.
/// </summary>
public sealed record ServiceOptions(SecurityIdentifier AllowedUser)
{
    public const string AllowedSidSwitch = "--allowed-sid";

    public static ServiceOptions Parse(string[] args)
    {
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], AllowedSidSwitch, StringComparison.OrdinalIgnoreCase))
                return new ServiceOptions(new SecurityIdentifier(args[i + 1]));
        }
        using var me = WindowsIdentity.GetCurrent();
        return new ServiceOptions(me.User ?? throw new InvalidOperationException(L.T("service-options.current-user-has-no-sid")));
    }

    /// <summary>Argomenti non gestiti da noi, da passare all'host .NET (che non conosce --service).</summary>
    public static string[] HostArgs(string[] args)
    {
        var rest = new List<string>();
        for (var i = 0; i < args.Length; i++)
        {
            if (string.Equals(args[i], AppIdentity.ServiceSwitch, StringComparison.OrdinalIgnoreCase)) continue;
            if (string.Equals(args[i], AllowedSidSwitch, StringComparison.OrdinalIgnoreCase)) { i++; continue; }
            rest.Add(args[i]);
        }
        return rest.ToArray();
    }
}
