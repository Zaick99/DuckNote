using System.Globalization;
using System.Text.RegularExpressions;

namespace DuckNote.Scan.Snmp;

/// <summary>Una presa di un modello conosciuto: l'interfaccia che la rappresenta, il nome sul pannello, il ruolo.</summary>
public sealed record PortSpec(string Interface, string Label, string Role = "");

/// <summary>
/// Un modello conosciuto: marca, nome, tipo (quelli della mappa), quante prese in rame e quante
/// SFP, i nomi con cui si presenta (sysDescr, sysName, scoperta Ubiquiti). Copper e Sfp con le
/// interfacce, se si sanno: allora le prese si trovano per nome, non per ordine.
/// </summary>
public sealed record DeviceModel(string Vendor, string Model, string Kind, int CopperCount, int SfpCount, string[] Aliases)
{
    public PortSpec[] Copper { get; init; } = [];

    public PortSpec[] Sfp { get; init; } = [];

    /// <summary>Le gabbie vengono prima del rame (US-16-XG: 12 SFP+ e poi 4 RJ45).</summary>
    public bool SfpFirst { get; init; }
}

/// <summary>
/// Chi e' un apparato letto via SNMP: la marca dal sysObjectID, il modello dal catalogo (UniFi
/// soprattutto: i loro apparati non hanno ENTITY-MIB e le console mostrano decine di interfacce
/// virtuali), il firmware dal sysDescr, il tipo dalle capacita' LLDP e dai MIB che risponde.
/// </summary>
public static partial class SnmpDevices
{
    /// <summary>Le marche per numero di impresa IANA (la radice di sysObjectID 1.3.6.1.4.1.N).</summary>
    private static readonly Dictionary<int, string> Enterprises = new()
    {
        [9] = "Cisco", [11] = "HP", [171] = "D-Link", [207] = "Allied Telesis", [253] = "Xerox", [311] = "Microsoft",
        [318] = "APC", [367] = "Ricoh", [534] = "Eaton", [637] = "Nokia", [641] = "Lexmark", [674] = "Dell",
        [705] = "Eaton", [890] = "Zyxel", [1248] = "Epson", [1347] = "Kyocera", [1588] = "Brocade", [1602] = "Canon",
        [1916] = "Extreme", [1991] = "Brocade", [2011] = "Huawei", [2435] = "Brother", [2620] = "Check Point",
        [2636] = "Juniper", [3224] = "Juniper", [3375] = "F5", [3808] = "CyberPower", [4526] = "Netgear",
        [5624] = "Enterasys", [6027] = "Dell", [6486] = "Alcatel-Lucent", [6574] = "Synology", [6876] = "VMware",
        [8741] = "SonicWall", [10002] = "Ubiquiti", [11863] = "TP-Link", [12356] = "Fortinet", [14823] = "Aruba",
        [14988] = "MikroTik", [18334] = "Konica Minolta", [21067] = "Sophos", [24681] = "QNAP", [25461] = "Palo Alto",
        [25506] = "H3C", [30065] = "Arista", [41112] = "Ubiquiti", [47196] = "Aruba", [2604] = "Sophos", [3417] = "Blue Coat",
        [4413] = "Broadcom", [1981] = "EMC", [6889] = "Avaya", [3902] = "ZTE", [5205] = "Hirschmann", [248] = "Hirschmann",
        [8691] = "Moxa", [9148] = "Acme Packet", [3955] = "Linksys", [4115] = "Barracuda", [7779] = "Infoblox",
        [26866] = "Gigamon", [12325] = "FreeBSD", [8072] = "net-snmp", [2021] = "net-snmp"
    };

    private static readonly DeviceModel[] Catalog = BuildCatalog();

    /// <summary>La marca dal sysObjectID ("1.3.6.1.4.1.9.1.1208" e' Cisco); vuota se non si sa o e' generica (net-snmp).</summary>
    public static string VendorOf(string objectId)
    {
        Match match = Enterprise().Match(objectId ?? string.Empty);
        return match.Success
            && int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int number)
            && Enterprises.TryGetValue(number, out string? vendor)
            && vendor is not ("net-snmp" or "Broadcom" or "FreeBSD")
            ? vendor
            : string.Empty;
    }

    /// <summary>Il numero d'impresa del sysObjectID (0 se non e' sotto 1.3.6.1.4.1).</summary>
    public static int EnterpriseOf(string objectId)
    {
        Match match = Enterprise().Match(objectId ?? string.Empty);
        return match.Success && int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int number) ? number : 0;
    }

    /// <summary>
    /// Il modello del catalogo che uno dei testi nomina (il nome piu' lungo vince: "USW-24-PoE"
    /// prima di "USW-24"). Solo per gli apparati Ubiquiti: "USG" e' anche un firewall Zyxel.
    /// </summary>
    public static DeviceModel? Find(string vendor, params string?[] texts)
    {
        bool ubiquiti = vendor.Equals("Ubiquiti", StringComparison.OrdinalIgnoreCase)
            || texts.Any(text => VendorFromText.Identify(text) == "Ubiquiti" || UnifiName().IsMatch(text ?? string.Empty));
        string other = texts.Select(VendorFromText.Identify).FirstOrDefault(found => found.Length > 0 && found != "Ubiquiti") ?? string.Empty;
        if (!ubiquiti || (vendor.Length > 0 && vendor != "Ubiquiti") || other.Length > 0)
        {
            return null;
        }

        // il primo testo che nomina un modello; nel testo, il nome che arriva piu' in la' (i modelli
        // finiscono con SE, Pro, Max: "UniFi Dream Machine SE" e' la SE, non la UDM) e poi il piu' lungo
        foreach (string text in texts.Where(text => !string.IsNullOrWhiteSpace(text)).Select(text => text!))
        {
            DeviceModel? best = null;
            (int End, int Length) bestScore = (-1, -1);
            foreach (DeviceModel model in Catalog)
            {
                foreach (string alias in model.Aliases)
                {
                    int end = Mentions(text, alias);
                    if (end >= 0 && (end, alias.Length).CompareTo(bestScore) > 0)
                    {
                        best = model;
                        bestScore = (end, alias.Length);
                    }
                }
            }

            if (best is not null)
            {
                return best;
            }
        }

        return null;
    }

    /// <summary>Dove finisce un nome nel testo, intero ("USW-24" non e' in "USW-24-PoE", "UDM" e' in "UDM SE"); -1 se non c'e'.</summary>
    private static int Mentions(string text, string alias)
    {
        int at = 0;
        while ((at = text.IndexOf(alias, at, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            int end = at + alias.Length;
            bool startOk = at == 0 || !IsNamePart(text[at - 1]);
            bool endOk = end == text.Length || !IsNamePart(text[end]);
            if (startOk && endOk)
            {
                return end;
            }

            at = end;
        }

        return -1;
    }

    private static bool IsNamePart(char c) => char.IsAsciiLetterOrDigit(c) || c is '-' or '+';

    /// <summary>Il firmware dal sysDescr: "USW-24-PoE, 6.6.61.15220, Linux" e' 6.6.61.15220; "Version 15.2(4)E10" e' 15.2(4)E10.</summary>
    public static string FirmwareOf(string description)
    {
        string text = description ?? string.Empty;
        Match unifi = UnifiFirmware().Match(text);
        if (unifi.Success)
        {
            return unifi.Groups[1].Value;
        }

        Match version = VersionWord().Match(text);
        if (!version.Success)
        {
            return string.Empty;
        }

        // la parentesi in fondo resta se e' sua: "15.2(7)" si', "1.04)" no
        string found = version.Groups[1].Value.TrimEnd('.', ',', '-', '_');
        while (found.EndsWith(')') && found.Count(c => c == ')') > found.Count(c => c == '('))
        {
            found = found[..^1].TrimEnd('.', ',', '-', '_');
        }

        return found;
    }

    /// <summary>Il modello scritto nel sysDescr: il primo pezzo di quello di UniFi, quello di RouterOS.</summary>
    public static string ModelOf(string description)
    {
        string text = description ?? string.Empty;
        Match unifi = UnifiFirmware().Match(text);
        if (unifi.Success)
        {
            return text[..text.IndexOf(',', StringComparison.Ordinal)].Trim();
        }

        Match routerOs = RouterOs().Match(text);
        return routerOs.Success ? routerOs.Groups[1].Value : string.Empty;
    }

    /// <summary>
    /// Il tipo dell'apparato, coi nomi della mappa: dal catalogo, dai MIB che risponde (UPS,
    /// stampante), dalla marca, dalle capacita' LLDP, da sysServices, dal numero di prese.
    /// </summary>
    public static string KindOf(DeviceModel? model, string vendor, string description, IReadOnlyCollection<string> capabilities, int services, bool printer, bool ups, int ports)
    {
        string text = description ?? string.Empty;
        if (model is not null)
        {
            return model.Kind;
        }

        if (ups)
        {
            return "ups";
        }

        if (printer)
        {
            return "printer";
        }

        if (vendor is "Synology" or "QNAP" || NasText().IsMatch(text))
        {
            return "nas";
        }

        if (HypervisorText().IsMatch(text) || vendor == "VMware")
        {
            return "hypervisor";
        }

        if (vendor is "Fortinet" or "Palo Alto" or "Check Point" or "SonicWall" or "Sophos" or "Barracuda" || FirewallText().IsMatch(text))
        {
            return "firewall";
        }

        if (capabilities.Contains("ap") || AccessPointText().IsMatch(text))
        {
            return "ap";
        }

        if (capabilities.Contains("phone"))
        {
            return "phone";
        }

        bool bridge = capabilities.Contains("bridge") || (services & 0x02) != 0;
        bool router = capabilities.Contains("router") || (services & 0x04) != 0;
        if (vendor == "MikroTik" && router)
        {
            return "router";
        }

        if (bridge && (!router || ports >= 8))
        {
            return "switch";
        }

        if (router)
        {
            return "router";
        }

        // tante prese senza dire cosa fa: uno switch; ma un Linux con tante prese e' un gateway
        if (ports >= 8)
        {
            return ServerText().IsMatch(text) ? "router" : "switch";
        }

        return vendor == "Microsoft" || ServerText().IsMatch(text) ? "server" : string.Empty;
    }

    /// <summary>
    /// La console UniFi dalla forma, quando il nome del modello non si trova: un Ubiquiti con le
    /// interfacce da eth0 a eth10 (e non eth11) e' una UDM Pro, SE o Pro Max, tutte con 8 LAN,
    /// la WAN in rame, la SFP+ WAN e la SFP+ LAN. Il modello resta vuoto: non si sa quale.
    /// </summary>
    public static DeviceModel? FromShape(string vendor, IReadOnlyList<SnmpInterface> interfaces)
    {
        if (!vendor.Equals("Ubiquiti", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        HashSet<string> names = new(interfaces.Select(one => one.Name), StringComparer.OrdinalIgnoreCase);
        bool console = Enumerable.Range(0, 11).All(i => names.Contains(string.Create(CultureInfo.InvariantCulture, $"eth{i}"))) && !names.Contains("eth11");
        return console ? Catalog.First(model => model.Model == "UDM-Pro") with { Model = string.Empty, Aliases = [] } : null;
    }

    /// <summary>Il modello del catalogo col suo nome esatto ("UDM-SE"); null se non c'e'.</summary>
    public static DeviceModel? Named(string model) =>
        Catalog.FirstOrDefault(one => one.Model.Equals(model, StringComparison.OrdinalIgnoreCase));

    // ------------------------------------------------------------------ catalogo

    private static DeviceModel[] BuildCatalog()
    {
        const string U = "Ubiquiti";

        // le console UniFi OS con 8 LAN, una WAN in rame e due SFP+ (WAN e LAN): eth0-7, eth8, eth9, eth10
        PortSpec[] consoleCopper = [.. Enumerable.Range(0, 8).Select(i => new PortSpec($"eth{i}", (i + 1).ToString(CultureInfo.InvariantCulture), "lan")), new PortSpec("eth8", "WAN", "wan")];
        PortSpec[] consoleSfp = [new PortSpec("eth9", "SFP+ WAN", "wan"), new PortSpec("eth10", "SFP+ LAN", "lan")];
        DeviceModel Console(string model, params string[] aliases) =>
            new(U, model, "router", 9, 2, [model, .. aliases]) { Copper = consoleCopper, Sfp = consoleSfp };
        DeviceModel Make(string model, string kind, int copper, int sfp, params string[] aliases) => new(U, model, kind, copper, sfp, [model, .. aliases]);

        return
        [
            Console("UDM-SE", "UDM SE", "UDMSE", "UDMPROSE", "Dream Machine SE", "Dream Machine Special Edition", "UniFi Dream Machine SE"),
            Console("UDM-Pro", "UDM Pro", "UDMPRO", "Dream Machine Pro", "UniFi Dream Machine Pro"),
            Console("UDM-Pro-Max", "UDM Pro Max", "UDMPROMAX", "Dream Machine Pro Max", "UniFi Dream Machine Pro Max"),
            Make("UDM", "router", 5, 0, "Dream Machine", "UniFi Dream Machine"),
            Make("UDR", "router", 5, 0, "Dream Router", "UniFi Dream Router"),
            Make("UCG-Ultra", "router", 5, 0, "UCG Ultra", "UCGULTRA", "Cloud Gateway Ultra"),
            Make("UCG-Max", "router", 5, 0, "UCG Max", "UCGMAX", "Cloud Gateway Max"),
            Make("UCG-Fiber", "router", 5, 2, "UCG Fiber", "UCGFIBER", "Cloud Gateway Fiber"),
            Make("UXG-Pro", "router", 2, 2, "UXG Pro", "UXGPRO", "Next-Gen Gateway Pro", "Gateway Pro"),
            Make("UXG-Lite", "router", 2, 0, "UXG Lite", "UXGLITE", "Gateway Lite"),
            Make("UXG-Max", "router", 5, 0, "UXG Max", "UXGMAX", "Gateway Max"),
            Make("USG", "router", 3, 0, "UGW3", "Security Gateway", "UniFi Security Gateway"),
            Make("USG-Pro-4", "router", 4, 2, "USG Pro 4", "USG-PRO-4", "UGW4"),
            Make("UCK-G2", "server", 1, 0, "UCKG2", "Cloud Key Gen2", "Cloud Key G2"),
            Make("UCK-G2-Plus", "server", 1, 0, "UCKP", "Cloud Key Gen2 Plus", "Cloud Key G2 Plus"),
            Make("UNVR", "nas", 1, 1, "UNVR4", "Network Video Recorder"),

            Make("USW-Flex-Mini", "switch", 5, 0, "USMINI", "Flex Mini"),
            Make("USW-Flex", "switch", 5, 0, "USF5P"),
            Make("USW-Ultra", "switch", 8, 0, "USM8P"),
            Make("USW-Lite-8-PoE", "switch", 8, 0, "USL8LP"),
            Make("USW-Lite-16-PoE", "switch", 16, 0, "USL16LP"),
            Make("USW-16-PoE", "switch", 16, 2, "USL16P"),
            Make("USW-24", "switch", 24, 2, "USL24"),
            Make("USW-24-PoE", "switch", 24, 2, "USL24P"),
            Make("USW-48", "switch", 48, 4, "USL48"),
            Make("USW-48-PoE", "switch", 48, 4, "USL48P"),
            Make("USW-Pro-24", "switch", 24, 2, "US24PRO2"),
            Make("USW-Pro-24-PoE", "switch", 24, 2, "US24PRO"),
            Make("USW-Pro-48", "switch", 48, 4, "US48PRO2"),
            Make("USW-Pro-48-PoE", "switch", 48, 4, "US48PRO"),
            Make("USW-Pro-Max-16", "switch", 16, 2),
            Make("USW-Pro-Max-16-PoE", "switch", 16, 2),
            Make("USW-Pro-Max-24", "switch", 24, 2),
            Make("USW-Pro-Max-24-PoE", "switch", 24, 2),
            Make("USW-Pro-Max-48", "switch", 48, 4),
            Make("USW-Pro-Max-48-PoE", "switch", 48, 4),
            Make("USW-Enterprise-8-PoE", "switch", 8, 2, "US68P"),
            Make("USW-Enterprise-24-PoE", "switch", 24, 2, "US624P"),
            Make("USW-Enterprise-48-PoE", "switch", 48, 4, "US648P"),
            Make("USW-EnterpriseXG-24", "switch", 24, 2, "USXG24"),
            Make("USW-Aggregation", "switch", 0, 8, "USL8A"),
            Make("USW-Pro-Aggregation", "switch", 0, 16, "USAGGPRO"),
            Make("US-8", "switch", 8, 0, "US8"),
            Make("US-8-60W", "switch", 8, 0, "US8P60"),
            Make("US-8-150W", "switch", 8, 2, "US8P150"),
            Make("US-16-150W", "switch", 16, 2, "US16P150"),
            Make("US-24", "switch", 24, 2, "US24"),
            Make("US-24-250W", "switch", 24, 2, "US24P250"),
            Make("US-24-500W", "switch", 24, 2, "US24P500"),
            Make("US-48", "switch", 48, 4, "US48"),
            Make("US-48-500W", "switch", 48, 4, "US48P500"),
            Make("US-48-750W", "switch", 48, 4, "US48P750"),
            Make("US-16-XG", "switch", 4, 12, "USXG") with { SfpFirst = true },

            Make("U6-Lite", "ap", 1, 0),
            Make("U6-LR", "ap", 1, 0),
            Make("U6-Pro", "ap", 1, 0),
            Make("U6+", "ap", 1, 0, "U6-Plus"),
            Make("U6-Enterprise", "ap", 1, 0),
            Make("U6-Mesh", "ap", 1, 0),
            Make("U6-IW", "ap", 5, 0),
            Make("U7-Pro", "ap", 1, 0),
            Make("U7-Pro-Max", "ap", 1, 0),
            Make("UAP-AC-Lite", "ap", 1, 0),
            Make("UAP-AC-LR", "ap", 1, 0),
            Make("UAP-AC-Pro", "ap", 2, 0, "UAP-AC-Pro-Gen2"),
            Make("UAP-AC-HD", "ap", 2, 0),
            Make("UAP-AC-SHD", "ap", 2, 0),
            Make("UAP-nanoHD", "ap", 1, 0),
            Make("UAP-FlexHD", "ap", 1, 0),
            Make("UAP-AC-M", "ap", 1, 0),
            Make("UAP-IW-HD", "ap", 5, 0)
        ];
    }

    [GeneratedRegex(@"^\.?1\.3\.6\.1\.4\.1\.(\d+)(\.|$)")]
    private static partial Regex Enterprise();

    [GeneratedRegex(@"\b(USW|US|UDM|UDR|UCG|UXG|UAP|U6|U7|USG|UCK|UNVR)[-+ ]|\bUDM(PRO|SE|PROSE|PROMAX)?\b|\bUniFi\b|\bUBNT\b", RegexOptions.IgnoreCase)]
    private static partial Regex UnifiName();

    [GeneratedRegex(@"^U[A-Za-z0-9+-]+,\s*v?(\d+(?:\.\d+)+)\s*,")]
    private static partial Regex UnifiFirmware();

    [GeneratedRegex(@"(?:\bversion|\bver\.?|\bfirmware|\bfw)\s*:?\s*v?(\d[0-9A-Za-z.()_-]{0,30})", RegexOptions.IgnoreCase)]
    private static partial Regex VersionWord();

    [GeneratedRegex(@"^RouterOS\s+(\S+)", RegexOptions.IgnoreCase)]
    private static partial Regex RouterOs();

    [GeneratedRegex(@"synology|diskstation|qnap|truenas|freenas|readynas|terramaster|asustor", RegexOptions.IgnoreCase)]
    private static partial Regex NasText();

    [GeneratedRegex(@"vmware esxi|proxmox|pve-manager|hyper-v server|xcp-ng|xenserver", RegexOptions.IgnoreCase)]
    private static partial Regex HypervisorText();

    [GeneratedRegex(@"fortigate|fortios|pfsense|opnsense|palo alto|pan-os|sonicwall|sophos|watchguard|check ?point|cyberoam|untangle|endian", RegexOptions.IgnoreCase)]
    private static partial Regex FirewallText();

    [GeneratedRegex(@"access ?point|\bAIR-|\bAP\d{3}|wireless lan controller", RegexOptions.IgnoreCase)]
    private static partial Regex AccessPointText();

    [GeneratedRegex(@"windows|linux|freebsd|ubuntu|debian|centos|red hat|rocky|alma", RegexOptions.IgnoreCase)]
    private static partial Regex ServerText();
}
