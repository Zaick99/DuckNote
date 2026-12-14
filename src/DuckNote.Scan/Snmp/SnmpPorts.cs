using System.Globalization;
using System.Text.RegularExpressions;

namespace DuckNote.Scan.Snmp;

/// <summary>Una porta fisica secondo l'inventario (ENTITY-MIB): l'interfaccia che le corrisponde e come la descrive.</summary>
public sealed record EntityPort(int IfIndex, string Name, string Description);

/// <summary>
/// Le prese del pannello frontale fra tutte le interfacce che un apparato elenca. Un Linux (le
/// console UniFi, i NAS, i firewall) mostra decine di interfacce di tipo Ethernet che non sono
/// prese: bridge, VLAN, tunnel, code (ifb, imq), la porta della CPU verso lo switch interno.
/// L'ordine delle prove: il modello conosciuto (le prese per nome), l'inventario (le porte di
/// ENTITY-MIB), i nomi e i tipi delle interfacce.
/// </summary>
public static partial class SnmpPorts
{
    /// <summary>I tipi IANA delle interfacce Ethernet: ethernetCsmacd, iso88023, fastEther, fastEtherFX, gigabitEthernet.</summary>
    private static readonly HashSet<int> EthernetTypes = [6, 7, 62, 69, 117];

    /// <summary>Le famiglie di velocita' nei nomi Cisco e simili, per capire quali sono le uscite verso l'alto.</summary>
    private static readonly (string Prefix, int Mbps)[] Families =
    [
        ("hundredgigabitethernet", 100_000), ("hundredgige", 100_000), ("hu", 100_000),
        ("fortygigabitethernet", 40_000), ("fo", 40_000),
        ("twentyfivegigabitethernet", 25_000), ("twentyfivegige", 25_000), ("twe", 25_000),
        ("tengigabitethernet", 10_000), ("te", 10_000), ("xe-", 10_000), ("xe", 10_000),
        ("fivegigabitethernet", 5_000), ("fi", 5_000),
        ("twogigabitethernet", 2_500), ("tw", 2_500), ("mge-", 2_500),
        ("gigabitethernet", 1_000), ("gi", 1_000), ("ge-", 1_000), ("ge", 1_000),
        ("fastethernet", 100), ("fa", 100), ("fe-", 100)
    ];

    /// <summary>
    /// Le prese dell'apparato e da dove vengono ("catalog", "entity", "interfaces"). model: il
    /// modello del catalogo, se si e' riconosciuto; entity: le porte dell'inventario; connectors:
    /// ifConnectorPresent per interfaccia (vero se c'e' un connettore fisico).
    /// </summary>
    public static (List<SnmpPort> Ports, string From) Classify(
        IReadOnlyList<SnmpInterface> interfaces,
        DeviceModel? model,
        IReadOnlyList<EntityPort>? entity = null,
        IReadOnlyDictionary<int, bool>? connectors = null)
    {
        entity ??= [];
        connectors ??= new Dictionary<int, bool>();
        List<SnmpInterface> physical = Physical(interfaces, entity, connectors, out bool fromEntity);

        if (model is not null)
        {
            return (FromModel(model, interfaces, physical, entity), "catalog");
        }

        if (physical.Count == 0)
        {
            return ([], string.Empty);
        }

        HashSet<int> cages = Cages(physical, entity);
        return (Number(physical, cages), fromEntity ? "entity" : "interfaces");
    }

    /// <summary>
    /// Le interfacce che sono prese: quelle dell'inventario, se l'inventario le collega alle
    /// interfacce; altrimenti quelle di tipo Ethernet che non hanno il nome di una cosa virtuale,
    /// non sono sottointerfacce e (se l'apparato lo dice) hanno un connettore.
    /// </summary>
    private static List<SnmpInterface> Physical(IReadOnlyList<SnmpInterface> interfaces, IReadOnlyList<EntityPort> entity, IReadOnlyDictionary<int, bool> connectors, out bool fromEntity)
    {
        HashSet<int> mapped = [.. entity.Select(port => port.IfIndex).Where(index => index > 0)];
        List<SnmpInterface> list = mapped.Count > 0
            ? [.. interfaces.Where(one => mapped.Contains(one.Index) && !IsSubinterface(one.Name) && !IsVirtual(one))]
            : [];
        fromEntity = list.Count > 0;
        if (!fromEntity)
        {
            list = [.. interfaces.Where(one => EthernetTypes.Contains(one.Type) && !IsSubinterface(one.Name) && !IsVirtual(one))];

            // ifConnectorPresent conta solo se distingue: qualcuna con il connettore e qualcuna senza
            List<SnmpInterface> wired = [.. list.Where(one => connectors.TryGetValue(one.Index, out bool present) && present)];
            if (wired.Count > 0 && list.Any(one => connectors.TryGetValue(one.Index, out bool present) && !present))
            {
                list = wired;
            }
        }

        return DropOddDepth(list);
    }

    /// <summary>
    /// Con i nomi a barre (Gi1/0/1) le porte di gestione hanno meno livelli (Gi0/0, Fa0): se la
    /// maggior parte delle porte ha la stessa profondita', le altre non sono sul pannello.
    /// </summary>
    private static List<SnmpInterface> DropOddDepth(List<SnmpInterface> list)
    {
        List<(SnmpInterface One, int Depth)> slashed = [.. list.Select(one => (one, Slashed().Match(one.Name) is { Success: true } m ? m.Groups[2].Value.Count(c => c == '/') : -1))];
        IGrouping<int, (SnmpInterface One, int Depth)>? main = slashed.Where(item => item.Depth > 0).GroupBy(item => item.Depth).OrderByDescending(group => group.Count()).FirstOrDefault();
        if (main is null || main.Count() < 4 || main.Count() * 2 < list.Count)
        {
            return list;
        }

        return [.. slashed.Where(item => item.Depth == main.Key || (item.Depth < 0 && !ManagementName().IsMatch(item.One.Name))).Select(item => item.One)];
    }

    /// <summary>Le gabbie SFP fra le prese: per nome, per l'inventario, per modulo (Gi1/1/1) o perche' sono le poche veloci in mezzo alle lente.</summary>
    private static HashSet<int> Cages(List<SnmpInterface> physical, IReadOnlyList<EntityPort> entity)
    {
        Dictionary<int, EntityPort> byIndex = [];
        foreach (EntityPort port in entity.Where(port => port.IfIndex > 0))
        {
            byIndex.TryAdd(port.IfIndex, port);
        }

        HashSet<int> cages = [];
        foreach (SnmpInterface one in physical)
        {
            string entityText = byIndex.TryGetValue(one.Index, out EntityPort? port) ? $"{port.Name} {port.Description}" : string.Empty;
            if (CageName().IsMatch(one.Name) || CageText().IsMatch(one.Description) || CageText().IsMatch(entityText))
            {
                cages.Add(one.Index);
            }
        }

        // nomi a barre: le porte di un modulo (seconda cifra da 1 in su) accanto a quelle del pannello (0)
        List<(SnmpInterface One, string Family, int[] Numbers)> named = [];
        foreach (SnmpInterface one in physical)
        {
            Match match = Slashed().Match(one.Name);
            if (match.Success)
            {
                named.Add((one, match.Groups[1].Value.ToLowerInvariant(), [.. match.Groups[2].Value.Split('/').Select(part => int.Parse(part, CultureInfo.InvariantCulture))]));
            }
        }

        foreach ((SnmpInterface one, _, int[] numbers) in named.Where(item => item.Numbers.Length >= 3 && item.Numbers[1] >= 1))
        {
            if (named.Any(other => other.Numbers.Length == numbers.Length && other.Numbers[0] == numbers[0] && other.Numbers[1] == 0))
            {
                cages.Add(one.Index);
            }
        }

        // le poche porte di una famiglia piu' veloce in mezzo a tante lente sono le uscite (Te1/0/1-2 fra 48 Gi)
        List<IGrouping<int, (SnmpInterface One, string Family, int[] Numbers)>> families = [.. named.GroupBy(item => Speed(item.Family)).Where(group => group.Key > 0)];
        if (families.Count >= 2)
        {
            IGrouping<int, (SnmpInterface One, string Family, int[] Numbers)> main = families.OrderByDescending(group => group.Count()).First();
            foreach (IGrouping<int, (SnmpInterface One, string Family, int[] Numbers)> group in families.Where(group => group.Key > main.Key && group.Count() <= 4 && group.Count() < main.Count()))
            {
                foreach ((SnmpInterface one, _, _) in group)
                {
                    cages.Add(one.Index);
                }
            }
        }

        // tutte gabbie non e' un pannello credibile (a meno che i nomi lo dicano): niente
        return cages.Count == physical.Count && !physical.All(one => CageName().IsMatch(one.Name)) ? [] : cages;
    }

    /// <summary>Le prese in ordine (prima i nomi a barre per numero, poi gli altri in ordine naturale), numerate per tipo.</summary>
    private static List<SnmpPort> Number(List<SnmpInterface> physical, HashSet<int> cages)
    {
        List<SnmpInterface> ordered = [.. physical.Order(Comparer<SnmpInterface>.Create(Compare))];
        List<SnmpPort> ports = [];
        int copper = 0;
        int sfp = 0;
        foreach (SnmpInterface one in ordered)
        {
            bool cage = cages.Contains(one.Index);
            ports.Add(new SnmpPort(one.Index, cage ? "sfp" : "rj45", cage ? ++sfp : ++copper, string.Empty, RoleOf(one.Name)));
        }

        // prima il rame poi le gabbie, ognuno in ordine: come sul pannello della mappa
        return [.. ports.OrderBy(port => port.Kind == "sfp").ThenBy(port => port.Number)];
    }

    /// <summary>
    /// Le prese di un modello conosciuto. Con le interfacce scritte nel catalogo (le console
    /// UniFi: eth0-eth7 LAN, eth8 WAN, eth9 SFP+ WAN, eth10 SFP+ LAN) si trovano per nome;
    /// altrimenti per ordine fra quelle fisiche. Le prese che non si trovano restano, senza
    /// interfaccia: il pannello e' quello del modello.
    /// </summary>
    private static List<SnmpPort> FromModel(DeviceModel model, IReadOnlyList<SnmpInterface> interfaces, List<SnmpInterface> physical, IReadOnlyList<EntityPort> entity)
    {
        List<SnmpPort> ports = [];
        if (model.Copper.Length + model.Sfp.Length > 0)
        {
            Dictionary<string, SnmpInterface> byName = new(StringComparer.OrdinalIgnoreCase);
            foreach (SnmpInterface one in interfaces)
            {
                if (one.Name.Length > 0)
                {
                    byName.TryAdd(one.Name, one);
                }

                if (one.Description.Length > 0)
                {
                    byName.TryAdd(one.Description, one);
                }
            }

            int found = model.Copper.Concat(model.Sfp).Count(spec => byName.ContainsKey(spec.Interface));
            if (found > 0 || physical.Count == 0)
            {
                ports.AddRange(model.Copper.Select((spec, i) => new SnmpPort(byName.TryGetValue(spec.Interface, out SnmpInterface? one) ? one.Index : 0, "rj45", i + 1, spec.Label, spec.Role)));
                ports.AddRange(model.Sfp.Select((spec, i) => new SnmpPort(byName.TryGetValue(spec.Interface, out SnmpInterface? one) ? one.Index : 0, "sfp", i + 1, spec.Label, spec.Role)));
                return ports;
            }
        }

        // per ordine: le gabbie per nome se sono proprio quante dice il modello, altrimenti le ultime (o le prime)
        List<SnmpInterface> ordered = [.. physical.Order(Comparer<SnmpInterface>.Create(Compare))];
        HashSet<int> named = Cages(ordered, entity);
        List<SnmpInterface> cagesList;
        List<SnmpInterface> copperList;
        if (named.Count == model.SfpCount && model.SfpCount > 0)
        {
            cagesList = [.. ordered.Where(one => named.Contains(one.Index))];
            copperList = [.. ordered.Where(one => !named.Contains(one.Index)).Take(model.CopperCount)];
        }
        else if (model.SfpFirst)
        {
            cagesList = [.. ordered.Take(model.SfpCount)];
            copperList = [.. ordered.Skip(model.SfpCount).Take(model.CopperCount)];
        }
        else
        {
            copperList = [.. ordered.Take(model.CopperCount)];
            cagesList = [.. ordered.Skip(model.CopperCount).Take(model.SfpCount)];
        }

        for (int i = 0; i < model.CopperCount; i++)
        {
            SnmpInterface? one = i < copperList.Count ? copperList[i] : null;
            PortSpec? spec = i < model.Copper.Length ? model.Copper[i] : null;
            ports.Add(new SnmpPort(one?.Index ?? 0, "rj45", i + 1, spec?.Label ?? string.Empty, spec?.Role ?? (one is null ? string.Empty : RoleOf(one.Name))));
        }

        for (int i = 0; i < model.SfpCount; i++)
        {
            SnmpInterface? one = i < cagesList.Count ? cagesList[i] : null;
            PortSpec? spec = i < model.Sfp.Length ? model.Sfp[i] : null;
            ports.Add(new SnmpPort(one?.Index ?? 0, "sfp", i + 1, spec?.Label ?? string.Empty, spec?.Role ?? (one is null ? string.Empty : RoleOf(one.Name))));
        }

        return ports;
    }

    /// <summary>Il ruolo scritto nel nome: "wan1", "WAN", "internet" sono uscite verso il provider; "lan" e "internal" verso casa.</summary>
    private static string RoleOf(string name) =>
        WanName().IsMatch(name) ? "wan" : LanName().IsMatch(name) ? "lan" : string.Empty;

    /// <summary>
    /// Una sottointerfaccia: eth8.10, Gi1/0/1.100, ge-0/0/0.0, igb0.20 (VLAN o unita' logica), o
    /// un alias Linux (eth0:1). Il punto in mezzo ai nomi Cisco lunghi non conta (Port-channel1.5 si').
    /// </summary>
    public static bool IsSubinterface(string name) => SubInterface().IsMatch(name ?? string.Empty);

    /// <summary>Un'interfaccia che non e' una presa: bridge, VLAN, tunnel, aggregati, loopback, code, Wi-Fi, filtri di Windows...</summary>
    public static bool IsVirtual(SnmpInterface one) =>
        VirtualName().IsMatch(one.Name) || (one.Description != one.Name && VirtualText().IsMatch(one.Description)) || VirtualText().IsMatch(one.Name);

    /// <summary>L'ordine delle prese: i nomi a barre per numeri (Tw1/0/1 prima di Te1/0/37), gli altri in ordine naturale.</summary>
    internal static int Compare(SnmpInterface a, SnmpInterface b)
    {
        Match left = Slashed().Match(a.Name);
        Match right = Slashed().Match(b.Name);
        if (left.Success != right.Success)
        {
            return left.Success ? -1 : 1;
        }

        if (left.Success)
        {
            int[] x = [.. left.Groups[2].Value.Split('/').Select(part => int.Parse(part, CultureInfo.InvariantCulture))];
            int[] y = [.. right.Groups[2].Value.Split('/').Select(part => int.Parse(part, CultureInfo.InvariantCulture))];
            for (int i = 0; i < Math.Min(x.Length, y.Length); i++)
            {
                if (x[i] != y[i])
                {
                    return x[i].CompareTo(y[i]);
                }
            }

            if (x.Length != y.Length)
            {
                return x.Length.CompareTo(y.Length);
            }
        }

        int natural = Natural(a.Name, b.Name);
        return natural != 0 ? natural : a.Index.CompareTo(b.Index);
    }

    /// <summary>Il confronto naturale: "ether2" prima di "ether10", senza badare alle maiuscole.</summary>
    internal static int Natural(string a, string b)
    {
        int i = 0;
        int j = 0;
        while (i < a.Length && j < b.Length)
        {
            if (char.IsAsciiDigit(a[i]) && char.IsAsciiDigit(b[j]))
            {
                int si = i;
                int sj = j;
                while (i < a.Length && char.IsAsciiDigit(a[i]))
                {
                    i++;
                }

                while (j < b.Length && char.IsAsciiDigit(b[j]))
                {
                    j++;
                }

                string na = a[si..i].TrimStart('0');
                string nb = b[sj..j].TrimStart('0');
                int byLength = na.Length.CompareTo(nb.Length);
                if (byLength != 0)
                {
                    return byLength;
                }

                int byDigits = string.CompareOrdinal(na, nb);
                if (byDigits != 0)
                {
                    return byDigits;
                }

                continue;
            }

            int byChar = char.ToLowerInvariant(a[i]).CompareTo(char.ToLowerInvariant(b[j]));
            if (byChar != 0)
            {
                return byChar;
            }

            i++;
            j++;
        }

        return (a.Length - i).CompareTo(b.Length - j);
    }

    /// <summary>
    /// La velocita' piu' alta di una presa detta dal suo nome (Gi1/0/1, GigabitEthernet0/1,
    /// ge-0/0/1, Te1/1/1, Fa0/1, gigabitEthernet 1/0/1) o dalla descrizione ("Gigabit - Level",
    /// "10/100/1000", "10G"), in Mbit/s; 0 se non lo dicono (eth0, ether1, Port 1).
    /// </summary>
    public static long MaxSpeedOf(string name, string description)
    {
        foreach (string text in new[] { name, description })
        {
            Match family = Family().Match(text ?? string.Empty);
            if (family.Success && Speed(family.Groups[1].Value) is > 0 and int mbps)
            {
                return mbps;
            }
        }

        string said = $"{name} {description}";
        return TenGigText().IsMatch(said) ? 10_000
            : FiveGigText().IsMatch(said) ? 5_000
            : TwoGigText().IsMatch(said) ? 2_500
            : GigabitText().IsMatch(said) ? 1_000
            : FastText().IsMatch(said) ? 100
            : 0;
    }

    private static int Speed(string family)
    {
        foreach ((string prefix, int mbps) in Families)
        {
            if (family.Equals(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return mbps;
            }
        }

        return 0;
    }

    [GeneratedRegex(@"^([A-Za-z]+-?)(\d+(?:/\d+)+)$")]
    private static partial Regex Slashed();

    [GeneratedRegex(@"\.\d+$|:\d+$")]
    private static partial Regex SubInterface();

    [GeneratedRegex(@"^(fa|fastethernet|gi|gigabitethernet|ethernet|eth|em|me|fxp|vme|bme|mgmt|management)\s*-?\d*$|^(fa|gi|gigabitethernet|fastethernet)0/0$", RegexOptions.IgnoreCase)]
    private static partial Regex ManagementName();

    [GeneratedRegex(@"^(lo\d*|loopback.*|vlan.*|vl\d+|po\d+|port-?channel.*|bond.*|team.*|ae\d+.*|lag.*|trk\d+|br\d.*|br-.*|br_.*|bridge.*|bvi.*|switch\d.*|veth.*|vnet.*|docker.*|virbr.*|vmnet.*|vmk\d+|tap.*|tun.*|tu\d+|vtun.*|gre.*|gretap.*|erspan.*|ip6.*|ip_vti.*|sit\d*|teql.*|ifb.*|imq.*|dummy.*|wg.*|ovs.*|ipsec.*|vti.*|ppp.*|l2tp.*|null.*|nu\d+|nve.*|nvi.*|bdi.*|dialer.*|virtual.*|cpu.*|stack.*|ap\d.*|appgigabitethernet.*|internal-.*|bluetooth.*|bl\d.*|wl.*|wifi.*|ath\d.*|ra\d.*|rai\d.*|mon\d+|mon\..*|phy\d.*|radio.*|zt.*|tailscale.*|cali.*|flannel.*|cni.*|kube.*|vxlan.*|genev.*|lxc.*|lxdbr.*|podman.*|cilium.*|weave.*|macvlan.*|macvtap.*|mv-.*|tlprt.*|enc\d*|pflog\d*|pfsync\d*|ovpn.*|gif\d*|stf\d*|lagg\d*|carp\d*|ssl\..*|npu\d.*|fortilink.*|modem.*|naf\..*|l2t\..*|eoip.*|ipip.*|6to4.*|vrrp.*|vpls.*|vif.*|tunnel.*|swp-cpu.*|irb.*|jsrv.*|lsi.*|pfe-.*|pfh-.*|pip\d.*|lc-.*|lt-.*|mt-.*|pd-.*|pe-.*|sp-.*|ut-.*|vt-.*|dsc.*|cbp\d.*|esi.*|fti\d.*|rbeb.*|vtep.*|vme\d*|bme\d+)$", RegexOptions.IgnoreCase)]
    private static partial Regex VirtualName();

    [GeneratedRegex(@"\b(cpu interface|link aggregate|loopback|tunnel|vlan interface|logical|virtual|miniport|lightweight filter|packet scheduler|kernel debug|teredo|isatap|6to4|pseudo|tap-windows|npcap|bluetooth|wi-?fi direct|hosted network|wireguard|hyper-v|vmware|virtualbox|null0|stack port|port-?channel|aggregat)", RegexOptions.IgnoreCase)]
    private static partial Regex VirtualText();

    [GeneratedRegex(@"^(sfp|qsfp|xfp|sfpplus|sfp-sfpplus|sfp28|qsfpplus|qsfp28|qsfp-dd|x\d+$|xe-|et-|s\d+$)|sfp", RegexOptions.IgnoreCase)]
    private static partial Regex CageName();

    [GeneratedRegex(@"\b(sfp\+?|sfp28|qsfp\+?|qsfp28|xfp|fiber|fibre|optical|transceiver)\b|sfp\+", RegexOptions.IgnoreCase)]
    private static partial Regex CageText();

    [GeneratedRegex(@"^(wan|internet|isp|uplink-?wan)\d*$|^sfp\+? ?wan$|\bwan\b", RegexOptions.IgnoreCase)]
    private static partial Regex WanName();

    [GeneratedRegex(@"^(lan|internal)\d*$|\blan\b", RegexOptions.IgnoreCase)]
    private static partial Regex LanName();

    /// <summary>La famiglia all'inizio del nome: "Gi" di Gi1/0/1, "ge-" di ge-0/0/1, "gigabitEthernet" di "gigabitEthernet 1/0/1".</summary>
    [GeneratedRegex(@"^([A-Za-z]+-?)\s?\d")]
    private static partial Regex Family();

    [GeneratedRegex(@"\b(10GBASE-?T|10G(bps)?\b|10 ?Gig(abit)?\b)|\bten-?gig", RegexOptions.IgnoreCase)]
    private static partial Regex TenGigText();

    [GeneratedRegex(@"\b(5GBASE-?T|5G(bps)?\b)", RegexOptions.IgnoreCase)]
    private static partial Regex FiveGigText();

    [GeneratedRegex(@"\b(2\.5GBASE-?T|2\.5G(bps)?\b|2500BASE)", RegexOptions.IgnoreCase)]
    private static partial Regex TwoGigText();

    [GeneratedRegex(@"\b(gigabit|1000BASE|10/100/1000|GbE|1G(bps)?\b)", RegexOptions.IgnoreCase)]
    private static partial Regex GigabitText();

    [GeneratedRegex(@"\b(fast ?ethernet|100BASE|10/100\b)", RegexOptions.IgnoreCase)]
    private static partial Regex FastText();
}
