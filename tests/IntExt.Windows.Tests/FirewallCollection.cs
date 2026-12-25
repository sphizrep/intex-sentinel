namespace IntExt.Windows.Tests;

/// <summary>
/// Prove che toccano il motore del firewall (regole del Firewall di Windows e filtri WFP): mai in parallelo tra loro.
/// Il sottolivello dei filtri appartiene alla sessione WFP che lo crea per prima; due prove insieme potevano trovarlo
/// sparito a metà, o scontrarsi con una transazione dell'altra.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class FirewallCollection
{
    public const string Name = "Firewall";
}
