using System.Net;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using DuckNote.Scan.Api;
using DuckNote.Scan.Snmp;

namespace DuckNote.Scan.Tests;

/// <summary>
/// Le letture con l'API della marca, dai JSON che rispondono (senza rete): un router o uno switch
/// MikroTik (REST di RouterOS 7) e una console UniFi (Network Integration v1 piu' la lettura
/// classica) diventano lo stesso rapporto di una lettura SNMP: porte, interfacce, vicini, MAC
/// sulle porte, ARP e VLAN. Poi l'indirizzo della console e il certificato fatto da se'.
/// </summary>
public class ApiReadTests
{
    private static readonly DateTimeOffset At = new(2026, 12, 6, 9, 0, 0, TimeSpan.Zero);

    // ------------------------------------------------------------------ MikroTik

    [Fact]
    public void A_mikrotik_switch_read_through_rest_gives_ports_neighbours_macs_arp_and_vlans()
    {
        SnmpReport report = MikroTikApi.Build(
            "192.168.88.1",
            Json("""{ "name": "crs-core" }"""),
            Json("""{ "version": "7.15.3 (stable)", "board-name": "CRS326-24G-2S+", "uptime": "2w3d4h5m6s" }"""),
            Json("""{ "model": "CRS326-24G-2S+", "serial-number": "HEX0123456" }"""),
            Items("""
                [
                  { ".id": "*1", "name": "ether1", "default-name": "ether1", "type": "ether", "mac-address": "DC:2C:6E:00:00:01", "running": "true", "disabled": "false", "rx-byte": "1000", "tx-byte": "2000", "rx-error": "3", "tx-error": "0" },
                  { ".id": "*2", "name": "ether2", "default-name": "ether2", "type": "ether", "mac-address": "DC:2C:6E:00:00:02", "running": "false", "disabled": "true", "comment": "Stampante" },
                  { ".id": "*19", "name": "uplink", "default-name": "sfp-sfpplus1", "type": "ether", "mac-address": "DC:2C:6E:00:00:19", "running": "true", "disabled": "false" },
                  { ".id": "*1A", "name": "bridge", "type": "bridge", "mac-address": "DC:2C:6E:00:00:01", "running": "true", "disabled": "false" },
                  { ".id": "*1B", "name": "vlan10", "type": "vlan", "running": "true", "disabled": "false" }
                ]
                """),
            Items("""
                [
                  { "name": "ether1", "default-name": "ether1", "speed": "1G-baseT-full", "auto-negotiation": "true" },
                  { "name": "ether2", "default-name": "ether2", "speed": "1G-baseT-full" },
                  { "name": "uplink", "default-name": "sfp-sfpplus1", "speed": "10G-baseSR-LR", "auto-negotiation": "false" }
                ]
                """),
            Items("""
                [
                  { "interface": "ether1,bridge", "discovered-by": "lldp,mndp", "identity": "sw-piano1", "mac-address": "DC:2C:6E:00:10:01",
                    "address4": "192.168.88.2", "interface-name": "ether24", "platform": "MikroTik", "board": "CRS112-8P-4S", "version": "7.14",
                    "system-caps-enabled": "bridge,router" }
                ]
                """),
            Items("""
                [
                  { "address": "192.168.88.10", "mac-address": "AA:BB:CC:00:00:10", "interface": "bridge" },
                  { "address": "192.168.88.11", "mac-address": "AA:BB:CC:00:00:11", "interface": "bridge", "invalid": "true" }
                ]
                """),
            Items("""
                [
                  { "mac-address": "AA:BB:CC:00:00:10", "on-interface": "ether2", "vid": "10" },
                  { "mac-address": "DC:2C:6E:00:00:01", "on-interface": "bridge", "local": "true" }
                ]
                """),
            Items("""[ { "name": "vlan10", "vlan-id": "10" } ]"""),
            Items("""[ { "vlan-ids": "10,20-21", "tagged": "bridge,uplink", "current-tagged": "bridge,uplink" } ]"""),
            Items("""[ { "interface": "ether2", "pvid": "10" }, { "interface": "ether1", "pvid": "1" } ]"""),
            At);

        Assert.True(report.Ok);
        Assert.Equal(("crs-core", "MikroTik", "CRS326-24G-2S+", "HEX0123456", "RouterOS 7.15.3"), (report.Name, report.Vendor, report.Model, report.Serial, report.Firmware));
        Assert.Equal(("switch", "api", ApiAccess.MikroTik), (report.Kind, report.PortsFrom, report.Source));
        Assert.Equal(["bridge"], report.Capabilities);
        Assert.Equal(new TimeSpan(17, 4, 5, 6), report.Uptime);

        // le prese: il rame prima, poi le gabbie; la SFP+ rinominata "uplink" resta la SFP 1
        Assert.Equal([(1, "rj45", 1), (2, "rj45", 2), (0x19, "sfp", 1)], report.Ports.Select(port => (port.IfIndex, port.Kind, port.Number)));
        SnmpInterface ether1 = report.Interfaces.Single(one => one.Name == "ether1");
        Assert.Equal((1000L, true), (ether1.SpeedMbps, ether1.IsUp));
        Assert.Equal(1000UL, ether1.InOctets);
        Assert.Equal(2000UL, ether1.OutOctets);
        Assert.False(report.Interfaces.Single(one => one.Name == "ether2").IsUp);
        Assert.Equal(10_000L, report.Interfaces.Single(one => one.Name == "uplink").SpeedMbps);

        // la velocita' fissata su RouterOS (negoziazione spenta) e' un limite voluto; quella negoziata
        // l'API non la dice (solo "monitor", un comando che DuckNote non manda): niente massimo
        Assert.Equal((0L, 10_000L), (ether1.LimitMbps, report.Interfaces.Single(one => one.Name == "uplink").LimitMbps));
        Assert.All(report.Interfaces, one => Assert.Equal(0L, one.MaxSpeedMbps));

        // spenta su RouterOS: disattivata, non un cavo staccato; gli errori contati dall'interfaccia
        Assert.Equal((1, 3UL, 0UL), (ether1.Admin, ether1.InErrors!.Value, ether1.OutErrors!.Value));
        Assert.True(report.Interfaces.Single(one => one.Name == "ether2").IsDisabled);
        Assert.Null(report.Interfaces.Single(one => one.Name == "ether2").InErrors);

        SnmpNeighbor neighbour = Assert.Single(report.Neighbors);
        Assert.Equal((1, "ether1", "lldp", "sw-piano1", "dc:2c:6e:00:10:01", "192.168.88.2", "ether24"),
            (neighbour.IfIndex, neighbour.LocalPort, neighbour.Protocol, neighbour.Name, neighbour.Mac, neighbour.Address, neighbour.Port));
        Assert.Equal(("MikroTik", "CRS112-8P-4S", "7.14"), (neighbour.Vendor, neighbour.Model, neighbour.Firmware));
        Assert.Equal(["bridge", "router"], neighbour.Capabilities);

        // il MAC del bridge stesso non e' un host; la riga ARP non valida non conta
        Assert.Equal([new SnmpMacEntry("aa:bb:cc:00:00:10", 2, 10)], report.Macs);
        Assert.Equal([new SnmpArpEntry("192.168.88.10", "aa:bb:cc:00:00:10", 0x1A)], report.Arp);

        Assert.Equal([new SnmpVlan(10, "vlan10"), new SnmpVlan(20, string.Empty), new SnmpVlan(21, string.Empty)], report.Vlans);
        Assert.Equal([(1, 1, ""), (2, 10, ""), (0x19, 0, "10,20,21"), (0x1A, 0, "10,20,21")],
            report.PortVlans.Select(one => (one.IfIndex, one.Untagged, string.Join(',', one.Tagged))));
    }

    [Fact]
    public void A_mikrotik_router_without_a_routerboard_takes_the_board_name()
    {
        SnmpReport report = MikroTikApi.Build("10.0.0.1", Json("""{ "name": "chr" }"""), Json("""{ "version": "7.16", "board-name": "CHR" }"""), default,
            [], [], [], [], [], [], [], [], At);

        Assert.Equal(("CHR", "RouterOS 7.16", "router"), (report.Model, report.Firmware, report.Kind));
        Assert.Equal(["router", "bridge"], report.Capabilities);
        Assert.Empty(report.Ports);
    }

    [Theory]
    [InlineData("1Gbps", 1000)]
    [InlineData("10Gbps", 10_000)]
    [InlineData("100Mbps", 100)]
    [InlineData("1G-baseT-full", 1000)]
    [InlineData("2.5G-baseT", 2500)]
    [InlineData("10G-baseSR-LR", 10_000)]
    [InlineData("", 0)]
    [InlineData(null, 0)]
    public void Mikrotik_speeds_are_read_in_megabits(string? text, long mbps)
    {
        Assert.Equal(mbps, MikroTikApi.Speed(text));
    }

    [Fact]
    public void Mikrotik_uptimes_and_vlan_lists_are_read()
    {
        Assert.Equal(new TimeSpan(9, 3, 4, 5), MikroTikApi.Uptime("1w2d3h4m5s"));
        Assert.Equal(TimeSpan.FromSeconds(45), MikroTikApi.Uptime("45s"));
        Assert.Null(MikroTikApi.Uptime("mai"));

        Assert.Equal([10], MikroTikApi.Ids("10"));
        Assert.Equal([10, 20], MikroTikApi.Ids("10,20"));
        Assert.Equal([100, 101, 102, 103], MikroTikApi.Ids("100-103"));
        Assert.Equal([1, 2], MikroTikApi.Ids("0-2"));
        Assert.Equal([4093, 4094], MikroTikApi.Ids("4093-5000"));
        Assert.Empty(MikroTikApi.Ids("tutte"));
    }

    // ------------------------------------------------------------------ UniFi

    [Fact]
    public void A_unifi_console_gives_one_report_per_device_with_ports_poe_uplinks_clients_and_networks()
    {
        IReadOnlyList<JsonElement> list = Items("""
            [
              { "id": "sw1", "name": "Switch Piano 1", "model": "USW-Lite-8-PoE", "macAddress": "F4:E2:C6:00:00:01", "ipAddress": "192.168.1.2", "state": "ONLINE", "features": ["switching"] },
              { "id": "ap1", "name": "AP Sala", "model": "U6-Lite", "macAddress": "F4:E2:C6:00:00:02", "ipAddress": "192.168.1.3", "state": "ONLINE", "features": ["accessPoint"] },
              { "id": "ap2", "name": "AP Magazzino", "model": "U6-Lite", "macAddress": "F4:E2:C6:00:00:03", "state": "OFFLINE", "features": ["accessPoint"] }
            ]
            """);
        // il dettaglio di un apparato ripete i campi dell'elenco e aggiunge firmware, porte e radio
        Dictionary<string, JsonElement> details = new(StringComparer.Ordinal)
        {
            ["sw1"] = Json("""
                { "id": "sw1", "name": "Switch Piano 1", "model": "USW-Lite-8-PoE", "macAddress": "F4:E2:C6:00:00:01", "ipAddress": "192.168.1.2", "state": "ONLINE",
                  "firmwareVersion": "2.1.6", "interfaces": { "ports": [
                  { "idx": 1, "state": "UP", "connector": "RJ45", "speedMbps": 1000, "maxSpeedMbps": 1000, "poe": { "standard": "802.3at", "enabled": true, "state": "UP" } },
                  { "idx": 2, "state": "UP", "connector": "RJ45", "speedMbps": 1000, "maxSpeedMbps": 1000 },
                  { "idx": 3, "state": "DOWN", "connector": "RJ45", "speedMbps": 0, "maxSpeedMbps": 1000 },
                  { "idx": 8, "state": "UP", "connector": "RJ45", "speedMbps": 1000, "maxSpeedMbps": 1000 }
                ] } }
                """),
            ["ap1"] = Json("""
                { "id": "ap1", "name": "AP Sala", "model": "U6-Lite", "macAddress": "F4:E2:C6:00:00:02", "ipAddress": "192.168.1.3", "state": "ONLINE",
                  "firmwareVersion": "6.6.77", "interfaces": {
                  "ports": [ { "idx": 1, "state": "UP", "connector": "RJ45", "speedMbps": 1000, "maxSpeedMbps": 1000 } ],
                  "radios": [
                    { "wlanStandard": "802.11ax", "frequencyGHz": 2.4, "channel": 6, "channelWidthMHz": 20 },
                    { "wlanStandard": "802.11ax", "frequencyGHz": 5, "channel": 36, "channelWidthMHz": 80 }
                  ] } }
                """)
        };
        IReadOnlyList<JsonElement> clients = Items("""
            [
              { "type": "WIRED", "name": "nas", "macAddress": "AA:BB:CC:00:00:01", "ipAddress": "192.168.1.50", "uplinkDeviceId": "sw1" },
              { "type": "WIRELESS", "name": "", "macAddress": "AA:BB:CC:00:00:02", "ipAddress": "192.168.1.51", "uplinkDeviceId": "ap1" },
              { "type": "WIRED", "name": "AP Sala", "macAddress": "F4:E2:C6:00:00:02", "ipAddress": "192.168.1.3", "uplinkDeviceId": "sw1" }
            ]
            """);
        IReadOnlyList<JsonElement> classicDevices = Items("""
            [
              { "mac": "f4:e2:c6:00:00:01", "type": "usw", "serial": "F4E2C6000001", "uptime": 86400,
                "port_table": [ { "port_idx": 1, "name": "AP Sala", "rx_bytes": 1000, "tx_bytes": 2000, "rx_bytes-r": 125, "tx_bytes-r": 250,
                                 "enable": true, "full_duplex": true, "rx_errors": 4, "tx_errors": 1 },
                               { "port_idx": 3, "enable": false, "full_duplex": false, "rx_errors": 0, "tx_errors": 0 } ] },
              { "mac": "f4:e2:c6:00:00:02", "type": "uap", "uplink": { "uplink_mac": "f4:e2:c6:00:00:01", "port_idx": 1, "uplink_remote_port": 1, "type": "wire" } }
            ]
            """);
        IReadOnlyList<JsonElement> classicClients = Items("""
            [
              { "mac": "aa:bb:cc:00:00:01", "is_wired": true, "sw_mac": "f4:e2:c6:00:00:01", "sw_port": 2, "vlan": 10 },
              { "mac": "aa:bb:cc:00:00:02", "is_wired": false, "ap_mac": "f4:e2:c6:00:00:02", "radio": "na", "hostname": "telefono" }
            ]
            """);
        IReadOnlyList<JsonElement> networks = Items("""
            [
              { "purpose": "corporate", "name": "Default", "vlan_enabled": false },
              { "purpose": "corporate", "name": "Uffici", "vlan_enabled": true, "vlan": 10 },
              { "purpose": "wan", "name": "Internet" },
              { "purpose": "guest", "name": "Ospiti", "vlan_enabled": true, "vlan": 20 }
            ]
            """);

        IReadOnlyList<SnmpReport> reports = UniFiApi.Build(list, details, clients, classicDevices, classicClients, networks, At);

        // l'AP spento senza indirizzo non ha un rapporto
        Assert.Equal(["192.168.1.2", "192.168.1.3"], reports.Select(one => one.Address));
        SnmpReport sw = reports[0];
        SnmpReport ap = reports[1];

        Assert.Equal(("Switch Piano 1", "Ubiquiti", "USW-Lite-8-PoE", "2.1.6", "F4E2C6000001", "switch"), (sw.Name, sw.Vendor, sw.Model, sw.Firmware, sw.Serial, sw.Kind));
        Assert.Equal((ApiAccess.UniFi, "api"), (sw.Source, sw.PortsFrom));
        Assert.Equal(TimeSpan.FromDays(1), sw.Uptime);
        Assert.Equal([(1, 1, "at", true), (2, 2, "", false), (3, 3, "", false), (8, 4, "", false)],
            sw.Ports.Select(port => (port.IfIndex, port.Number, port.Poe, port.Powered)));
        SnmpInterface first = sw.Interfaces.Single(one => one.Index == 1);
        Assert.Equal(("Port 1", "AP Sala"), (first.Name, first.Alias));
        Assert.Equal((1000L, 0L, 0L), (first.MaxSpeedMbps, first.PeerMaxSpeedMbps, first.LimitMbps));
        Assert.Equal(1000.0, first.InBps);
        Assert.Equal(2000.0, first.OutBps);
        Assert.False(sw.Interfaces.Single(one => one.Index == 3).IsUp);

        // dalla lettura classica: la porta spenta nella console, gli errori, il duplex solo se collegata
        Assert.Equal((1, "full", 4UL, 1UL), (first.Admin, first.Duplex, first.InErrors!.Value, first.OutErrors!.Value));
        SnmpInterface off = sw.Interfaces.Single(one => one.Index == 3);
        Assert.Equal((2, ""), (off.Admin, off.Duplex));
        Assert.True(off.IsDisabled);
        Assert.Equal((0, (ulong?)null), (sw.Interfaces.Single(one => one.Index == 2).Admin, sw.Interfaces.Single(one => one.Index == 2).InErrors));

        // l'uplink classico: i due capi si vedono a vicenda, come con LLDP
        SnmpNeighbor down = Assert.Single(sw.Neighbors);
        Assert.Equal((1, "AP Sala", "f4:e2:c6:00:00:02", "192.168.1.3", "Port 1", "api"), (down.IfIndex, down.Name, down.Mac, down.Address, down.Port, down.Protocol));
        Assert.Equal(["ap", "bridge"], down.Capabilities);
        SnmpNeighbor up = Assert.Single(ap.Neighbors);
        Assert.Equal((1, "Switch Piano 1", "Port 1"), (up.IfIndex, up.Name, up.Port));

        // il client col filo sulla porta 2 nella VLAN 10; quello senza fili sulla radio a 5 GHz dell'AP
        Assert.Equal([new SnmpMacEntry("aa:bb:cc:00:00:01", 2, 10)], sw.Macs);
        Assert.Equal([new SnmpMacEntry("aa:bb:cc:00:00:02", UniFiApi.RadioBase + 2, 0)], ap.Macs);
        Assert.Equal([("Wi-Fi 2.4 GHz", "802.11ax, canale 6, 20 MHz"), ("Wi-Fi 5 GHz", "802.11ax, canale 36, 80 MHz")],
            ap.Interfaces.Where(one => one.Index > UniFiApi.RadioBase).Select(one => (one.Name, one.Description)));

        // l'ARP e le reti vanno al primo apparato (non c'e' un gateway); l'AP non ha VLAN
        Assert.Equal([new SnmpArpEntry("192.168.1.50", "aa:bb:cc:00:00:01", 0), new SnmpArpEntry("192.168.1.51", "aa:bb:cc:00:00:02", 0)], sw.Arp);
        Assert.Empty(ap.Arp);
        Assert.Equal([new SnmpVlan(1, "Default"), new SnmpVlan(10, "Uffici"), new SnmpVlan(20, "Ospiti")], sw.Vlans);
        Assert.Empty(ap.Vlans);

        // i nomi dei client: dall'API, o dalla lettura classica quando l'API non lo dice
        Assert.Equal("nas", sw.Names["aa:bb:cc:00:00:01"]);
        Assert.Equal("telefono", ap.Names["aa:bb:cc:00:00:02"]);
    }

    [Fact]
    public void A_unifi_port_without_the_detailed_api_takes_its_top_speed_from_the_kind_of_jack()
    {
        IReadOnlyList<JsonElement> list = Items("""
            [ { "id": "sw1", "name": "Switch Ufficio", "model": "USW-24", "macAddress": "F4:E2:C6:00:00:11", "ipAddress": "192.168.1.12", "state": "ONLINE", "features": ["switching"] } ]
            """);
        IReadOnlyList<JsonElement> classicDevices = Items("""
            [
              { "mac": "f4:e2:c6:00:00:11", "type": "usw",
                "port_table": [
                  { "port_idx": 1, "media": "GE", "speed": 100, "up": true, "autoneg": true, "full_duplex": true },
                  { "port_idx": 2, "media": "GE", "speed": 100, "up": true, "autoneg": false, "full_duplex": true },
                  { "port_idx": 3, "media": "FE", "speed": 100, "up": true },
                  { "port_idx": 4, "media": "SFP+", "speed": 10000, "up": true },
                  { "port_idx": 5, "media": "2P5GE", "speed": 0, "up": false },
                  { "port_idx": 6, "speed": 1000, "up": true }
                ] }
            ]
            """);

        SnmpReport sw = Assert.Single(UniFiApi.Build(list, new Dictionary<string, JsonElement>(), [], classicDevices, [], [], At));

        // la 1 e' una porta Gigabit che va a 100; la 2 l'ha fissata a 100 chi gestisce la console;
        // la 3 arriva solo a 100; la SFP+ a 10 Gbit/s; la 6 non dice che presa e'
        Assert.Equal([(1, 100L, 1000L, 0L), (2, 100L, 1000L, 100L), (3, 100L, 100L, 0L), (4, 10_000L, 10_000L, 0L), (5, 0L, 2_500L, 0L), (6, 1000L, 0L, 0L)],
            sw.Interfaces.Select(one => (one.Index, one.SpeedMbps, one.MaxSpeedMbps, one.LimitMbps)));
    }

    // ------------------------------------------------------------------ indirizzo e certificato

    [Theory]
    [InlineData("192.168.1.1", "https://192.168.1.1/proxy/network/")]
    [InlineData("https://unifi.example.local/", "https://unifi.example.local/proxy/network/")]
    [InlineData("10.0.0.2:8443", "https://10.0.0.2:8443/proxy/network/")]
    [InlineData("fe80::1", "https://[fe80::1]/proxy/network/")]
    [InlineData("[fd00::2]:8443", "https://[fd00::2]:8443/proxy/network/")]
    public void The_console_address_becomes_an_https_base(string written, string expected)
    {
        Assert.Equal(expected, ApiHttp.Base(written, "proxy/network/")?.AbsoluteUri);
    }

    [Theory]
    [InlineData("")]
    [InlineData("192.168.1.1/rest")]
    [InlineData("admin@192.168.1.1")]
    [InlineData("192.168 .1.1")]
    public void Paths_users_and_spaces_are_not_a_console_address(string written)
    {
        Assert.Null(ApiHttp.Base(written, "rest/system/identity"));
    }

    [Fact]
    public void The_connection_goes_to_the_checked_address_and_keeps_the_port()
    {
        Assert.Equal("10.0.0.2", ApiHttp.HostOf("10.0.0.2:8443"));
        Assert.Equal("fd00::2", ApiHttp.HostOf("[fd00::2]:8443"));
        Assert.Equal("192.168.1.1:8443", ApiHttp.WithAddress("unifi.example.local:8443", IPAddress.Parse("192.168.1.1")));
        Assert.Equal("192.168.1.1", ApiHttp.WithAddress("unifi.example.local", IPAddress.Parse("192.168.1.1")));
        Assert.Equal("[fd00::2]", ApiHttp.WithAddress("router.example.local", IPAddress.Parse("fd00::2")));
    }

    [Fact]
    public void A_self_signed_certificate_is_accepted_the_first_time_and_then_only_if_it_is_the_same()
    {
        using X509Certificate2 console = SelfSigned("CN=unifi");
        using X509Certificate2 other = SelfSigned("CN=unifi");
        string fingerprint = Convert.ToHexString(SHA256.HashData(console.RawData));

        // la prima volta: va bene e si ricorda
        ApiCertificateCheck first = new(string.Empty);
        Assert.True(first.Check(console, SslPolicyErrors.RemoteCertificateChainErrors));
        Assert.Equal((fingerprint, false, false), (first.Seen, first.Changed, first.Trusted));

        // le volte dopo: lo stesso si', un altro no (scritto anche "aa:bb:...", minuscolo)
        Assert.True(new ApiCertificateCheck(ApiCertificateCheck.Pretty(fingerprint).ToLowerInvariant()).Check(console, SslPolicyErrors.RemoteCertificateChainErrors));
        ApiCertificateCheck changed = new(fingerprint);
        Assert.False(changed.Check(other, SslPolicyErrors.RemoteCertificateChainErrors));
        Assert.True(changed.Changed);

        // un certificato valido per il sistema va sempre bene; nessun certificato mai
        ApiCertificateCheck trusted = new(fingerprint);
        Assert.True(trusted.Check(other, SslPolicyErrors.None));
        Assert.True(trusted.Trusted);
        Assert.False(new ApiCertificateCheck(string.Empty).Check(null, SslPolicyErrors.RemoteCertificateNotAvailable));
    }

    [Fact]
    public void Fingerprints_are_remembered_per_written_address_and_secrets_are_never_printed()
    {
        ApiAccess api = new()
        {
            Kind = ApiAccess.MikroTik,
            Profile = "Router",
            Address = "Router.Example.Local:8443",
            User = "lettura",
            Password = "SEGRETO-PASSWORD",
            Key = "SEGRETO-CHIAVE",
            Certificates = new Dictionary<string, string>(StringComparer.Ordinal) { ["router.example.local:8443"] = "aa:bb:cc" }
        };

        Assert.Equal("AABBCC", api.CertificateFor(" ROUTER.example.local:8443 "));
        Assert.Equal(string.Empty, api.CertificateFor("192.168.88.1"));
        Assert.Equal("AA:BB:CC", ApiCertificateCheck.Pretty("aabbcc"));
        Assert.Equal("API MikroTik Router.Example.Local:8443", api.ToString());
        Assert.DoesNotContain("SEGRETO", DeviceAccess.Of(api).ToString(), StringComparison.Ordinal);
        Assert.Equal("Router", DeviceAccess.Of(api).Profile);
    }

    private static JsonElement Json(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private static IReadOnlyList<JsonElement> Items(string json) => [.. Json(json).EnumerateArray()];

    private static X509Certificate2 SelfSigned(string subject)
    {
        using ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        CertificateRequest request = new(subject, key, HashAlgorithmName.SHA256);
        return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1));
    }
}
