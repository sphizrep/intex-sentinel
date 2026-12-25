using System.Net;
using IntExt.Core.NetOps;

namespace IntExt.Core.Tests.NetOps;

public class BgpRoutesTests
{
    // Forma della risposta «looking-glass» di RIPE Stat (campi come nella documentazione ufficiale, dati inventati).
    private const string LookingGlassJson = """
    {"data":{"latest_time":"2026-12-18T20:14:00","rrcs":[
      {"rrc":"RRC00","location":"Amsterdam, Netherlands","peers":[
        {"asn_origin":"3333","as_path":"1299 3333","community":"1299:30000","last_updated":"2026-12-15T10:00:00","prefix":"193.0.0.0/21","peer":"80.91.255.62","origin":"IGP","next_hop":"80.91.255.62","latest_time":"2026-12-18T20:13:00"},
        {"asn_origin":"3333","as_path":"1299 3333","community":"","last_updated":"2026-12-16T10:00:00","prefix":"193.0.0.0/21","peer":"80.91.255.63","origin":"IGP","next_hop":"80.91.255.63"},
        {"asn_origin":"3333","as_path":"3356 1299 3333","community":"3356:2","last_updated":"2026-12-06T10:00:00","prefix":"193.0.0.0/21","peer":"4.68.4.1","origin":"IGP","next_hop":"4.68.4.1"}]},
      {"rrc":"RRC10","location":"Milan, Italy","peers":[
        {"asn_origin":"3333","as_path":"1267 1299 3333","community":"1299:30000 1267:150","last_updated":"2026-12-18T05:41:00","prefix":"193.0.0.0/21","peer":"217.29.66.65","origin":"IGP","next_hop":"217.29.66.65"},
        {"asn_origin":"3333","as_path":"2914 1103 3333 3333","community":"","last_updated":"2026-11-07T10:00:00","prefix":"193.0.0.0/21","peer":"217.29.66.70","origin":"IGP","next_hop":"217.29.66.70"},
        {"asn_origin":"3333","as_path":"6939 {64512,64513} 1257 3333","last_updated":"2026-12-15T10:00:00","prefix":"193.0.0.0/21","peer":"217.29.66.71"},
        {"as_path":"","prefix":"193.0.0.0/21","peer":"217.29.66.72"}]}
    ]}}
    """;

    private static BgpSnapshot Snapshot()
    {
        var (routes, locations, time) = RirParsers.LookingGlass(LookingGlassJson);
        return BgpRoutes.Group(routes, locations, time);
    }

    [Fact]
    public void LookingGlass_reads_paths_collectors_and_details()
    {
        var (routes, locations, time) = RirParsers.LookingGlass(LookingGlassJson);
        Assert.Equal(6, routes.Count); // il router senza percorso è scartato
        Assert.Equal("Amsterdam", locations["rrc00"]);
        Assert.Equal("Milan", locations["rrc10"]);
        Assert.Equal(2026, time!.Value.Year);
        var windtre = routes.Single(r => r.Path[0] == 1267);
        Assert.Equal([1267, 1299, 3333], windtre.Path);
        Assert.Equal("rrc10", windtre.Rrc);
        Assert.Equal("217.29.66.65", windtre.NextHop);
        Assert.Equal(["1299:30000", "1267:150"], windtre.Communities);
        Assert.Equal([6939, 1257, 3333], routes.Single(r => r.Path[0] == 6939).Path); // l'insieme {…} si salta
    }

    [Fact]
    public void LookingGlass_tolerates_missing_or_odd_data()
    {
        Assert.Empty(RirParsers.LookingGlass("""{"data":{}}""").Routes);
        Assert.Empty(RirParsers.LookingGlass("""{"status":"error"}""").Routes);
        var (routes, _, _) = RirParsers.LookingGlass("""{"data":{"rrcs":[{"rrc":"RRC01","peers":[{"as_path":[174,"3333"],"prefix":"193.0.0.0/21"}]}]}}""");
        Assert.Equal([174, 3333], Assert.Single(routes).Path);
    }

    [Fact]
    public void Group_merges_equal_paths_most_seen_first()
    {
        var s = Snapshot();
        Assert.Equal("193.0.0.0/21", s.Prefix);
        Assert.Equal(6, s.Peers);
        Assert.Equal(5, s.DistinctPaths);
        Assert.Equal([1299, 3333], s.Paths[0].Path);
        Assert.Equal(2, s.Paths[0].Peers);
        Assert.Equal(new BgpSeen("rrc00", 2), Assert.Single(s.Paths[0].Seen));
        Assert.Equal(16, s.Paths[0].LastChange!.Value.Day); // il cambio più recente del gruppo
        Assert.Equal([3333], s.Origins);
        var prepended = s.Paths.Single(p => p.Path[0] == 2914);
        Assert.Equal(2, prepended.OriginRepeats());
        Assert.Equal([2914, 1103, 3333], prepended.Hops());
    }

    [Fact]
    public void Stats_and_collectors()
    {
        var s = Snapshot();
        var (shortest, average, transits) = BgpRoutes.Stats(s);
        Assert.Equal(2, shortest);
        Assert.Equal((2 * 2 + 3 * 4) / 6.0, average, 3);
        Assert.Equal(3, transits); // 1299, 1103, 1257
        var by = BgpRoutes.ByCollector(s);
        Assert.Equal(2, by.Count);
        Assert.Equal(("rrc00", "Amsterdam", 3, 2), (by[0].Rrc, by[0].Place, by[0].Peers, by[0].Paths));
        Assert.Equal([1299, 3333], by[0].Top.Path);
        Assert.Contains("AS-path 1267 1299 3333", BgpRoutes.Detail(s, s.Paths.Single(p => p.Path[0] == 1267)));
        Assert.Contains("rrc10, Milan", BgpRoutes.Detail(s, s.Paths.Single(p => p.Path[0] == 1267)));
    }

    [Theory]
    [InlineData("193.0.0.0/21", "193.0.6.139", true)]
    [InlineData("193.0.0.0/21", "193.0.8.1", false)]
    [InlineData("2001:67c:2e8::/48", "2001:67c:2e8:22::c100:68b", true)]
    [InlineData("2001:67c:2e8::/48", "2001:67c:2e9::1", false)]
    [InlineData("193.0.0.0/21", "2001:67c:2e8::1", false)]
    [InlineData("non un prefisso", "193.0.6.139", false)]
    public void Contains_checks_prefix_membership(string prefix, string ip, bool expected) =>
        Assert.Equal(expected, BgpRoutes.Contains(prefix, IPAddress.Parse(ip)));

    [Fact]
    public void Tree_levels_weights_and_edges()
    {
        var tree = BgpTreeBuilder.Build(Snapshot(), levels: 2, perLevel: 7);
        Assert.Equal(6, tree.Peers);
        Assert.Equal(new BgpTreeNode(3333, 0, 6), tree.Nodes.Single(n => n.Level == 0));
        Assert.Equal([1299, 1103, 1257], tree.Nodes.Where(n => n.Level == 1).Select(n => n.Asn!.Value)); // 4, 1, 1 router
        Assert.Equal(4, tree.Nodes.Single(n => n.Asn == 1299).Peers);
        Assert.Equal(4, tree.Edges.Single(e => e.From == 1299 && e.To == 3333).Peers);
        Assert.Equal(1, tree.Edges.Single(e => e.From == 1267 && e.To == 1299).Peers);
        Assert.DoesNotContain(tree.Nodes, n => n.Asn is null);
    }

    [Fact]
    public void Tree_groups_the_rest_in_others_but_keeps_the_operator()
    {
        var tree = BgpTreeBuilder.Build(Snapshot(), levels: 2, perLevel: 2, keep: 1267);
        var level2 = tree.Nodes.Where(n => n.Level == 2).ToList();
        Assert.Contains(level2, n => n.Asn == 1267);
        var others = level2.Single(n => n.Asn is null);
        Assert.Equal(2, others.Networks);
        Assert.Equal(2, level2.Count(n => n.Asn is not null));
        // Ogni router dei percorsi lunghi 3 arriva a un nodo di livello 1 da un nodo mostrato o da «Altri».
        Assert.Equal(4, tree.Edges.Where(e => e.FromLevel == 2).Sum(e => e.Peers));
        var one = BgpTreeBuilder.Build(Snapshot(), levels: 1);
        Assert.Equal(1, one.Levels);
        Assert.All(one.Edges, e => Assert.Equal(0, e.ToLevel));
    }

    private static BgpSnapshot Akamai() => new()
    {
        Prefix = "104.100.48.0/20",
        Paths =
        [
            new BgpPathGroup { Path = [3356, 20940, 16625], Peers = 5 },
            new BgpPathGroup { Path = [1299, 20940, 16625], Peers = 3 },
            new BgpPathGroup { Path = [8660, 1267, 6762, 20940, 16625], Peers = 1 },
        ],
    };

    [Fact]
    public void Tree_reaches_the_operator_even_beyond_the_chosen_levels()
    {
        Assert.DoesNotContain(BgpTreeBuilder.Build(Akamai(), levels: 2).Nodes, n => n.Asn == 1267);
        var tree = BgpTreeBuilder.Build(Akamai(), levels: 2, keep: 1267);
        Assert.Contains(tree.Nodes, n => n.Asn == 1267 && n.Level == 3 && !n.FromTrace);
        Assert.Contains(tree.Edges, e => e.From == 1267 && e.To == 6762 && !e.FromTrace);
        Assert.DoesNotContain(tree.Nodes, n => n.Asn == 8660); // solo fino all'operatore, non oltre
        Assert.Equal(3, tree.Levels);
    }

    [Fact]
    public void Tree_adds_the_traceroute_steps_no_collector_sees()
    {
        // Traceroute diretto WindTre → Akamai (accordo privato): ramo tratteggiato che salta 6762.
        var tree = BgpTreeBuilder.Build(Akamai(), levels: 2, keep: 1267, trace: [1267, 1267, 20940, 16625]);
        Assert.Contains(tree.Edges, e => e.From == 1267 && e.FromLevel == 3 && e.To == 20940 && e.ToLevel == 1 && e.FromTrace);
        Assert.DoesNotContain(tree.Edges, e => e.To == 16625 && e.FromTrace); // 20940 → 16625 lo vedono già i collettori
        // Operatore che nessun collettore vede: nodo aggiunto dal traceroute, una colonna oltre la rete a cui consegna.
        var unseen = BgpTreeBuilder.Build(Akamai(), levels: 2, keep: 24608, trace: [24608, 20940, 16625]);
        Assert.Contains(unseen.Nodes, n => n.Asn == 24608 && n.Level == 2 && n.FromTrace);
        Assert.Contains(unseen.Edges, e => e.From == 24608 && e.To == 20940 && e.FromTrace);
        // Traceroute che non tocca nessuna rete dell'albero: niente da aggiungere.
        Assert.DoesNotContain(BgpTreeBuilder.Build(Akamai(), trace: [64500, 64501]).Nodes, n => n.FromTrace);
    }

    [Fact]
    public void Tree_follows_a_network_all_the_way_to_the_origin()
    {
        // 6762 parla anche direttamente con l'origine, quindi sta nella stessa colonna di 20940.
        var s = new BgpSnapshot
        {
            Prefix = "104.100.48.0/20",
            Paths =
            [
                new BgpPathGroup { Path = [3356, 20940, 16625], Peers = 5 },
                new BgpPathGroup { Path = [3257, 6762, 16625], Peers = 3 },
                new BgpPathGroup { Path = [8660, 1267, 6762, 20940, 16625, 16625], Peers = 1 },
            ],
        };
        var tree = BgpTreeBuilder.Build(s, levels: 2, keep: 1267);
        var lateral = tree.Edges.Single(e => e.From == 6762 && e.To == 20940);
        Assert.Equal(lateral.FromLevel, lateral.ToLevel); // ramo fra due reti della stessa colonna: va disegnato lo stesso
        var mine = BgpTreeBuilder.TowardOrigin(s, 1267);
        Assert.Equal([(1267, 6762), (6762, 20940), (20940, 16625)], mine.OrderBy(m => m.From));
        Assert.Equal(3, tree.Edges.Count(e => BgpTreeBuilder.Carries(tree, e, mine)));
        // Da una rete a metà strada: tutti i suoi percorsi verso l'origine, non i rami che le arrivano.
        var transit = BgpTreeBuilder.TowardOrigin(s, 6762);
        Assert.Contains((6762, 16625), transit);
        Assert.Contains((20940, 16625), transit);
        Assert.DoesNotContain((1267, 6762), transit);
        Assert.Empty(BgpTreeBuilder.TowardOrigin(s, 64500));
        // Una rete finita in «Altri»: il ramo che esce da «Altri» conta per lei.
        var few = BgpTreeBuilder.Build(Snapshot(), levels: 2, perLevel: 1);
        var hidden = BgpTreeBuilder.TowardOrigin(Snapshot(), 2914); // 2914 → 1103 → 3333, con 1103 non mostrata
        Assert.DoesNotContain(few.Nodes, n => n.Asn == 1103);
        Assert.Contains(few.Edges, e => e.From is null && e.To == 3333 && BgpTreeBuilder.Carries(few, e, hidden));
    }

    [Fact]
    public void Compare_uses_the_operator_path_when_a_collector_sees_it()
    {
        var s = Snapshot();
        var same = BgpCompare.Compare([1267, 1267, 1299, 3333], s);
        Assert.True(same.FromOperator);
        Assert.Equal(BgpMatch.Same, same.Match);
        Assert.Equal([1267, 1299, 3333], same.Trace);

        // Nessun collettore vede AS3269: il confronto parte dalla prima rete del traceroute che vedono (1.2.4).
        var later = BgpCompare.Compare([3269, 1299, 3333], s);
        Assert.False(later.FromOperator);
        Assert.Equal(1299, later.From);
        Assert.Equal(BgpMatch.Same, later.Match);
        Assert.Equal(1267, same.From);

        var different = BgpCompare.Compare([1267, 174, 3333], s);
        Assert.True(different.FromOperator);
        Assert.Equal(BgpMatch.Different, different.Match);

        Assert.Equal(BgpMatch.None, BgpCompare.Compare([], s).Match);
        Assert.Equal(BgpMatch.None, BgpCompare.Compare([1267], new BgpSnapshot()).Match);
    }

    [Theory]
    [InlineData("AS3269 Telecom Italia · IT", 3269)]
    [InlineData("AS15169", 15169)]
    [InlineData("rete sconosciuta", null)]
    [InlineData(null, null)]
    public void AsnOfLabel_reads_the_saved_network_column(string? label, int? expected) => Assert.Equal(expected, BgpCompare.AsnOfLabel(label));

    [Fact]
    public void RoutingStatus_reads_visibility_per_family()
    {
        const string json = """{"data":{"visibility":{"v4":{"ris_peers_seeing":338,"total_ris_peers":342},"v6":{"ris_peers_seeing":0,"total_ris_peers":350}}}}""";
        Assert.Equal((338, 342), RirParsers.RoutingStatus(json, v6: false));
        Assert.Equal((0, 350), RirParsers.RoutingStatus(json, v6: true));
        Assert.Equal((null, null), RirParsers.RoutingStatus("""{"data":{}}""", v6: false));
    }

    [Fact]
    public void Snapshot_survives_the_registry_json_round_trip()
    {
        var result = new RirResult { Query = "193.0.6.139", Bgp = Snapshot() };
        var copy = System.Text.Json.JsonSerializer.Deserialize<RirResult>(System.Text.Json.JsonSerializer.Serialize(result))!;
        Assert.Equal(6, copy.Bgp!.Peers);
        Assert.Equal([1299, 3333], copy.Bgp.Paths[0].Path);
        Assert.Equal("Milan", copy.Bgp.Collectors["rrc10"]);
        Assert.Null(System.Text.Json.JsonSerializer.Deserialize<RirResult>("""{"Query":"1.1.1.1"}""")!.Bgp); // ricerche salvate prima
    }

    private static NetOpsEntry Trace(string target, string? address, int minutesAgo, params (string? Address, bool Destination)[] hops) => new()
    {
        Time = DateTimeOffset.Now.AddMinutes(-minutesAgo), Tool = NetTool.Trace, Target = target, Address = address,
        HopDetails = hops.Select((h, i) => new NetOpsHop(i + 1, h.Address, null, null, 0, h.Destination)).ToList(),
    };

    [Fact]
    public void TraceFor_matches_a_trace_whose_destination_never_answered()
    {
        // Un traceroute verso 104.100.48.1, ultimo passaggio che risponde fuori dal prefisso, poi silenzio.
        var mute = Trace("104.100.48.1", "104.100.48.1", 5, ("198.51.100.1", false), ("198.51.100.2", false), (null, false));
        var other = Trace("8.8.8.8", "8.8.8.8", 1, ("8.8.8.8", true));
        Assert.Same(mute, BgpCompare.TraceFor("104.100.48.0/20", [other, mute]));
        Assert.False(BgpCompare.Reached(mute));
        Assert.True(BgpCompare.Reached(other));
        Assert.Null(BgpCompare.TraceFor("193.0.0.0/21", [other, mute]));
        Assert.Null(BgpCompare.TraceFor("", [other, mute]));
    }

    [Fact]
    public void TraceFor_uses_the_saved_address_for_a_name_and_keeps_old_entries_working()
    {
        var byName = Trace("example.org", "104.100.50.7", 3, ("198.51.100.1", false), (null, false));
        Assert.Same(byName, BgpCompare.TraceFor("104.100.48.0/20", [byName]));
        // Prove salvate prima della 1.2.1 (senza indirizzo): vale il passaggio di destinazione, o l'ultimo che ha risposto.
        var oldReached = Trace("example.org", null, 9, ("198.51.100.1", false), ("104.100.49.9", true));
        var oldLast = Trace("example.net", null, 8, ("104.100.49.1", false), (null, false));
        Assert.Same(oldReached, BgpCompare.TraceFor("104.100.48.0/20", [oldReached]));
        Assert.Same(oldLast, BgpCompare.TraceFor("104.100.48.0/20", [oldLast]));
        // Il più recente vince (l'elenco arriva dal più recente).
        Assert.Same(byName, BgpCompare.TraceFor("104.100.48.0/20", [byName, oldLast, oldReached]));
        var ping = Trace("104.100.48.1", "104.100.48.1", 1, ("104.100.48.1", true));
        ping.Tool = NetTool.Ping;
        Assert.Null(BgpCompare.TraceFor("104.100.48.0/20", [ping]));
    }

    [Fact]
    public void Compare_with_a_mute_destination_matches_as_far_as_the_trace_goes()
    {
        var s = Snapshot();
        var soFar = BgpCompare.Compare([1267, 1299], s, reached: false);
        Assert.Equal(BgpMatch.SameSoFar, soFar.Match);
        // Se la destinazione ha risposto, lo stesso tratto non basta: manca l'origine.
        Assert.NotEqual(BgpMatch.SameSoFar, BgpCompare.Compare([1267, 1299], s).Match);
        Assert.Equal(BgpMatch.Same, BgpCompare.Compare([1267, 1299, 3333], s, reached: false).Match);
        Assert.Equal(BgpMatch.Different, BgpCompare.Compare([1267, 174], s, reached: false).Match);
    }

    private static BgpRoute Route(string path, string peer) => new("104.100.48.0/20", BgpRoutes.ParsePath(path), "rrc10", peer, null, null, ["1:1"], null);

    [Fact]
    public void Group_keeps_the_paths_seen_by_a_single_router()
    {
        // Con 104.100.48.0/20 il percorso di un operatore era il 253º di 257 e con il taglio a 120 spariva.
        var routes = new List<BgpRoute>();
        for (var i = 0; i < 256; i++)
        {
            routes.Add(Route($"{70000 + i} 20940 16625", $"a{i}"));
            routes.Add(Route($"{70000 + i} 20940 16625", $"b{i}"));
        }
        routes.Add(Route("8660 1267 6762 20940 16625", "milano"));
        var s = BgpRoutes.Group(routes);
        Assert.Equal(257, s.Paths.Count);
        Assert.Contains(s.Paths, p => p.Path.Contains(1267));
        Assert.NotEmpty(s.Paths[0].SampleCommunities);
        Assert.Empty(s.Paths[^1].SampleCommunities);

        var tree = BgpTreeBuilder.Build(s, levels: 2, keep: 1267, trace: [1267, 6762, 20940]);
        Assert.DoesNotContain(tree.Edges, e => e.FromTrace);
        var home = BgpTreeBuilder.Home(s, 1267, [1267, 6762, 20940]);
        Assert.Equal([(1267, 6762), (6762, 20940), (20940, 16625)], home.OrderBy(x => x.From == 1267 ? 0 : x.From == 6762 ? 1 : 2).ToArray());
        var cmp = BgpCompare.Compare([1267, 6762, 20940], s, reached: false);
        Assert.Equal(BgpMatch.SameSoFar, cmp.Match);
    }

    [Fact]
    public void Home_follows_the_traceroute_to_the_origin_when_no_collector_sees_the_operator()
    {
        var s = BgpRoutes.Group([
            Route("24482 20940 16625", "p1"), Route("24482 20940 16625", "p2"),
            Route("6762 20940 16625", "p3"), Route("51185 6762 20940 16625", "p4"), Route("6762 3356 16625", "p5"),
        ]);
        int[] trace = [1267, 6762, 20940];
        var home = BgpTreeBuilder.Home(s, 1267, trace);
        Assert.Contains((1267, 6762), home);
        Assert.Contains((6762, 20940), home);
        Assert.Contains((20940, 16625), home);
        Assert.DoesNotContain((6762, 3356), home);
        Assert.DoesNotContain((24482, 20940), home);

        var tree = BgpTreeBuilder.Build(s, levels: 2, keep: 1267, trace: trace);
        var mine = tree.Edges.Where(e => e.FromTrace || BgpTreeBuilder.Carries(tree, e, home)).Select(e => (e.From, e.To)).ToHashSet();
        Assert.Equal(3, mine.Count);
        Assert.Contains((6762, 20940), mine);
        Assert.Contains((20940, 16625), mine);

        var cmp = BgpCompare.Compare(trace, s, reached: false);
        Assert.Equal(6762, cmp.From);
        Assert.Equal([6762, 20940, 16625], cmp.Bgp!.Path);
        Assert.Equal(BgpMatch.SameSoFar, cmp.Match);
        // Niente in comune: resta «Diverso» con il percorso più visto.
        Assert.Equal(BgpMatch.Different, BgpCompare.Compare([1, 2], s).Match);
    }
}
