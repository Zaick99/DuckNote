namespace DuckNote.Scan.Snmp;

/// <summary>
/// Le VLAN: quali ci sono e su quali porte, senza etichetta (accesso, PVID) o con l'etichetta
/// (trunk). Q-BRIDGE-MIB per quasi tutti (le porte come mappe di bit sulle porte del bridge);
/// per Cisco, che Q-BRIDGE non lo fa, le tabelle VTP e quelle dei trunk. Su Cisco la tabella
/// dei MAC e' per VLAN: si legge col contesto di ognuna (community@vlan, o vlan-N in v3).
/// </summary>
public static partial class SnmpTopology
{
    // Q-BRIDGE-MIB: le VLAN configurate (nome, porte, porte senza etichetta), quelle attive e il PVID delle porte
    private static readonly uint[] Dot1qVlanStaticName = SnmpPdu.Oid("1.3.6.1.2.1.17.7.1.4.3.1.1");
    private static readonly uint[] Dot1qVlanStaticEgressPorts = SnmpPdu.Oid("1.3.6.1.2.1.17.7.1.4.3.1.2");
    private static readonly uint[] Dot1qVlanStaticUntaggedPorts = SnmpPdu.Oid("1.3.6.1.2.1.17.7.1.4.3.1.4");
    private static readonly uint[] Dot1qVlanCurrentEgressPorts = SnmpPdu.Oid("1.3.6.1.2.1.17.7.1.4.2.1.4");
    private static readonly uint[] Dot1qVlanCurrentUntaggedPorts = SnmpPdu.Oid("1.3.6.1.2.1.17.7.1.4.2.1.5");
    private static readonly uint[] Dot1qPvid = SnmpPdu.Oid("1.3.6.1.2.1.17.7.1.4.5.1.1");

    // CISCO-VTP-MIB e CISCO-VLAN-MEMBERSHIP-MIB
    private static readonly uint[] VtpVlanState = SnmpPdu.Oid("1.3.6.1.4.1.9.9.46.1.3.1.1.2");
    private static readonly uint[] VtpVlanName = SnmpPdu.Oid("1.3.6.1.4.1.9.9.46.1.3.1.1.4");
    private static readonly uint[] VmVlan = SnmpPdu.Oid("1.3.6.1.4.1.9.9.68.1.2.2.1.2");
    private static readonly uint[] VlanTrunkPortNativeVlan = SnmpPdu.Oid("1.3.6.1.4.1.9.9.46.1.6.1.1.5");
    private static readonly uint[] VlanTrunkPortVlansEnabled = SnmpPdu.Oid("1.3.6.1.4.1.9.9.46.1.6.1.1.4");
    private static readonly uint[] VlanTrunkPortVlansEnabled2k = SnmpPdu.Oid("1.3.6.1.4.1.9.9.46.1.6.1.1.17");
    private static readonly uint[] VlanTrunkPortVlansEnabled3k = SnmpPdu.Oid("1.3.6.1.4.1.9.9.46.1.6.1.1.18");
    private static readonly uint[] VlanTrunkPortVlansEnabled4k = SnmpPdu.Oid("1.3.6.1.4.1.9.9.46.1.6.1.1.19");
    private static readonly uint[] VlanTrunkPortDynamicStatus = SnmpPdu.Oid("1.3.6.1.4.1.9.9.46.1.6.1.1.14");

    /// <summary>Le VLAN dell'apparato, le porte, e (Cisco) quali hanno una tabella dei MAC propria.</summary>
    private sealed record VlanTable(List<SnmpVlan> Vlans, List<SnmpPortVlan> Ports, List<int> Contexts)
    {
        public static VlanTable Empty => new([], [], []);
    }

    private static async Task<VlanTable> VlansAsync(SnmpSession session, Dictionary<int, SnmpValue> bridge, int enterprise, SnmpReadOptions options, CancellationToken cancellationToken)
    {
        VlanTable table = await QBridgeAsync(session, bridge, options, cancellationToken).ConfigureAwait(false);
        if (table.Vlans.Count == 0 && enterprise == 9)
        {
            table = await CiscoVlansAsync(session, options, cancellationToken).ConfigureAwait(false);
        }

        return table;
    }

    private static async Task<VlanTable> QBridgeAsync(SnmpSession session, Dictionary<int, SnmpValue> bridge, SnmpReadOptions options, CancellationToken cancellationToken)
    {
        int most = options.MostVlans;
        Dictionary<int, SnmpValue> names = await ColumnAsync(session, Dot1qVlanStaticName, most, cancellationToken).ConfigureAwait(false);
        Dictionary<int, SnmpValue> egress;
        Dictionary<int, SnmpValue> untagged;
        if (names.Count > 0)
        {
            egress = await ColumnAsync(session, Dot1qVlanStaticEgressPorts, most, cancellationToken).ConfigureAwait(false);
            untagged = await ColumnAsync(session, Dot1qVlanStaticUntaggedPorts, most, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            // senza la tabella statica, quella attiva: l'indice e' tempo.vlan
            egress = ByLastArc(await RowsAsync(session, Dot1qVlanCurrentEgressPorts, most, cancellationToken).ConfigureAwait(false));
            untagged = egress.Count > 0 ? ByLastArc(await RowsAsync(session, Dot1qVlanCurrentUntaggedPorts, most, cancellationToken).ConfigureAwait(false)) : [];
        }

        if (names.Count == 0 && egress.Count == 0)
        {
            return VlanTable.Empty;
        }

        Dictionary<int, SnmpValue> pvid = await ColumnAsync(session, Dot1qPvid, 4096, cancellationToken).ConfigureAwait(false);
        List<SnmpVlan> vlans = [.. names.Keys.Union(egress.Keys).Where(id => id is > 0 and <= 4094).Order().Take(most)
            .Select(id => new SnmpVlan(id, names.TryGetValue(id, out SnmpValue name) ? name.AsText(60) : string.Empty))];

        // da porta del bridge a interfaccia (senza la tabella, sono la stessa cosa)
        int ToIf(int port) => bridge.Count == 0 ? port : bridge.TryGetValue(port, out SnmpValue mapped) ? (int)mapped.AsLong() : 0;

        Dictionary<int, SortedSet<int>> tagged = [];
        Dictionary<int, int> plain = [];
        foreach (SnmpVlan vlan in vlans)
        {
            HashSet<int> bare = untagged.TryGetValue(vlan.Id, out SnmpValue u) ? [.. Members(u)] : [];
            foreach (int port in egress.TryGetValue(vlan.Id, out SnmpValue e) ? Members(e) : [])
            {
                int ifIndex = ToIf(port);
                if (ifIndex <= 0)
                {
                    continue;
                }

                if (bare.Contains(port))
                {
                    plain.TryAdd(ifIndex, vlan.Id);
                }
                else
                {
                    (tagged.TryGetValue(ifIndex, out SortedSet<int>? set) ? set : tagged[ifIndex] = []).Add(vlan.Id);
                }
            }
        }

        foreach ((int port, SnmpValue value) in pvid)
        {
            int ifIndex = ToIf(port);
            int id = (int)value.AsLong();
            if (ifIndex > 0 && id is > 0 and <= 4094)
            {
                plain[ifIndex] = id;
            }
        }

        return new VlanTable(vlans, PortVlans(plain, tagged), []);
    }

    private static async Task<VlanTable> CiscoVlansAsync(SnmpSession session, SnmpReadOptions options, CancellationToken cancellationToken)
    {
        int most = options.MostVlans;
        List<(uint[] Index, SnmpValue Value)> states = await RowsAsync(session, VtpVlanState, most, cancellationToken).ConfigureAwait(false);
        if (states.Count == 0)
        {
            return VlanTable.Empty;
        }

        Dictionary<int, SnmpValue> names = ByLastArc(await RowsAsync(session, VtpVlanName, most, cancellationToken).ConfigureAwait(false));

        // le VLAN operative (1); 1002-1005 sono quelle di FDDI e Token Ring che Cisco tiene per storia
        List<int> ids = [.. states.Where(row => row.Index.Length == 2 && row.Value.AsLong() == 1 && row.Index[1] is > 0 and <= 4094)
            .Select(row => (int)row.Index[1]).Where(id => id is < 1002 or > 1005).Distinct().Order().Take(most)];
        List<SnmpVlan> vlans = [.. ids.Select(id => new SnmpVlan(id, names.TryGetValue(id, out SnmpValue name) ? name.AsText(60) : string.Empty))];
        HashSet<int> existing = [.. ids];

        Dictionary<int, int> plain = [];
        Dictionary<int, SortedSet<int>> tagged = [];
        foreach ((int ifIndex, SnmpValue value) in await ColumnAsync(session, VmVlan, 4096, cancellationToken).ConfigureAwait(false))
        {
            if (value.AsLong() is > 0 and <= 4094 and var id)
            {
                plain[ifIndex] = (int)id;
            }
        }

        Dictionary<int, SnmpValue> trunking = await ColumnAsync(session, VlanTrunkPortDynamicStatus, 4096, cancellationToken).ConfigureAwait(false);
        List<int> trunks = [.. trunking.Where(pair => pair.Value.AsLong() == 1).Select(pair => pair.Key)];
        if (trunks.Count > 0)
        {
            Dictionary<int, SnmpValue> native = await ColumnAsync(session, VlanTrunkPortNativeVlan, 4096, cancellationToken).ConfigureAwait(false);
            List<Dictionary<int, SnmpValue>> enabled = [await ColumnAsync(session, VlanTrunkPortVlansEnabled, 4096, cancellationToken).ConfigureAwait(false)];
            if (ids.Any(id => id >= 1024))
            {
                foreach (uint[] column in new[] { VlanTrunkPortVlansEnabled2k, VlanTrunkPortVlansEnabled3k, VlanTrunkPortVlansEnabled4k })
                {
                    enabled.Add(await ColumnAsync(session, column, 4096, cancellationToken).ConfigureAwait(false));
                }
            }

            foreach (int ifIndex in trunks)
            {
                int nativeId = native.TryGetValue(ifIndex, out SnmpValue n) ? (int)n.AsLong() : 1;
                plain[ifIndex] = nativeId;
                SortedSet<int> set = [];
                for (int block = 0; block < enabled.Count; block++)
                {
                    if (enabled[block].TryGetValue(ifIndex, out SnmpValue bits))
                    {
                        // la mappa parte dalla VLAN 0 (il bit piu' alto del primo byte), 1024 VLAN per colonna
                        foreach (int bit in Members(bits))
                        {
                            int id = (block * 1024) + bit - 1;
                            if (id != nativeId && existing.Contains(id))
                            {
                                set.Add(id);
                            }
                        }
                    }
                }

                tagged[ifIndex] = set;
            }
        }

        return new VlanTable(vlans, PortVlans(plain, tagged), [.. ids.Where(id => id != 1)]);
    }

    /// <summary>
    /// I MAC delle altre VLAN di uno switch Cisco: la tabella del contesto di ogni VLAN (la prima
    /// che non risponde ferma il giro: l'apparato non ha i contesti per VLAN).
    /// </summary>
    private static async Task<(List<SnmpMacEntry> Macs, int Requests)> VlanMacsAsync(
        SnmpSession session, List<int> vlans, List<SnmpInterface> interfaces, int most, SnmpReadOptions options, CancellationToken cancellationToken)
    {
        List<SnmpMacEntry> list = [];
        int requests = 0;
        foreach (int vlan in vlans.Take(options.MostVlanContexts))
        {
            if (list.Count >= most)
            {
                break;
            }

            SnmpSession inside = session.ForVlan(vlan);
            Dictionary<int, SnmpValue> bridge = await ColumnAsync(inside, Dot1dBasePortIfIndex, 4096, cancellationToken).ConfigureAwait(false);
            if (bridge.Count == 0)
            {
                requests += inside.Requests;
                if (inside.Failure is not null)
                {
                    break;
                }

                continue;
            }

            (List<SnmpMacEntry> found, _) = await MacsAsync(inside, interfaces, bridge, most - list.Count, vlan, cancellationToken).ConfigureAwait(false);
            list.AddRange(found);
            requests += inside.Requests;
        }

        return (list, requests);
    }

    private static List<SnmpPortVlan> PortVlans(Dictionary<int, int> plain, Dictionary<int, SortedSet<int>> tagged) =>
    [
        .. plain.Keys.Union(tagged.Keys).Order().Select(ifIndex => new SnmpPortVlan(
            ifIndex,
            plain.TryGetValue(ifIndex, out int id) ? id : 0,
            tagged.TryGetValue(ifIndex, out SortedSet<int>? set) ? [.. set.Where(other => other != (plain.TryGetValue(ifIndex, out int p) ? p : 0)).Take(256)] : []))
    ];

    /// <summary>Le porte di una PortList: il bit piu' alto del primo byte e' la porta 1.</summary>
    internal static IEnumerable<int> Members(SnmpValue bits)
    {
        if (bits.Type != SnmpValue.OctetString)
        {
            yield break;
        }

        for (int i = 0; i < bits.Raw.Length; i++)
        {
            byte octet = bits.Raw[i];
            for (int bit = 0; octet != 0 && bit < 8; bit++)
            {
                if ((octet & (0x80 >> bit)) != 0)
                {
                    yield return (i * 8) + bit + 1;
                }
            }
        }
    }

    private static Dictionary<int, SnmpValue> ByLastArc(List<(uint[] Index, SnmpValue Value)> rows)
    {
        Dictionary<int, SnmpValue> keyed = [];
        foreach ((uint[] index, SnmpValue value) in rows)
        {
            if (index.Length > 0 && index[^1] <= int.MaxValue)
            {
                keyed[(int)index[^1]] = value;
            }
        }

        return keyed;
    }
}
