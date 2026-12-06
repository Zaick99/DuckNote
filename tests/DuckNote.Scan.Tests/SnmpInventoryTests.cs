using System.Text;
using DuckNote.Scan.Snmp;

namespace DuckNote.Scan.Tests;

/// <summary>
/// La lettura completa di un apparato: chi e' (marca, modello, seriale, firmware, tipo), le
/// prese vere del pannello (una UDM SE ha 9 prese in rame e 2 SFP+, non le 40 interfacce che
/// Linux elenca), le VLAN delle porte, l'UPS e la stampante, i vicini con le loro capacita'.
/// </summary>
public class SnmpInventoryTests
{
    private static readonly SnmpReadOptions Quick = new() { SkipTraffic = true };

    // ------------------------------------------------------------------ UniFi

    [Fact]
    public async Task A_udm_se_found_by_discovery_has_eight_lan_one_wan_and_two_sfp_plus_ports()
    {
        FakeAgent agent = DreamMachine();
        SnmpReadOptions options = Quick with
        {
            Vendors = new FakeVendors(),
            Ubiquiti = (_, _) => Task.FromResult<UbiquitiInfo?>(new UbiquitiInfo(string.Empty, string.Empty, "UDMPROSE", "UDMPROSE.al324.v4.0.21.9965.250101.1200", "4.0.21", "Casa", "24:5a:4c:00:00:01"))
        };

        SnmpReport report = await SnmpTopology.ReadAsync(new SnmpSession(agent, "public"), "192.168.1.1", null, options);

        Assert.True(report.Ok);
        Assert.Equal(("Ubiquiti", "UDM-SE", "router", "4.0.21"), (report.Vendor, report.Model, report.Kind, report.Firmware));
        Assert.Equal("catalog", report.PortsFrom);
        Assert.Equal(9, report.Ports.Count(port => port.Kind == "rj45"));
        Assert.Equal(2, report.Ports.Count(port => port.Kind == "sfp"));

        // per nome: eth0-eth7 sono le LAN 1-8, eth8 la WAN, eth9 la SFP+ WAN, eth10 la SFP+ LAN
        Assert.Equal(
            ["eth0=rj45 1 '1' lan", "eth7=rj45 8 '8' lan", "eth8=rj45 9 'WAN' wan", "eth9=sfp 1 'SFP+ WAN' wan", "eth10=sfp 2 'SFP+ LAN' lan"],
            report.Ports.Where(port => port.Number is 1 or 8 or 9 || port.Kind == "sfp").Select(port => Describe(report, port)));
    }

    [Fact]
    public async Task A_udm_with_its_own_name_and_no_discovery_is_still_a_console_by_its_shape()
    {
        // il MAC e' Ubiquiti, il nome no, la scoperta non risponde: eth0-eth10 bastano per il pannello
        SnmpReadOptions options = Quick with { Vendors = new FakeVendors(), Ubiquiti = (_, _) => Task.FromResult<UbiquitiInfo?>(null) };

        SnmpReport report = await SnmpTopology.ReadAsync(new SnmpSession(DreamMachine(), "public"), "192.168.1.1", null, options);

        Assert.Equal(("Ubiquiti", string.Empty, "router", "catalog"), (report.Vendor, report.Model, report.Kind, report.PortsFrom));
        Assert.Equal((9, 2), (report.Ports.Count(port => port.Kind == "rj45"), report.Ports.Count(port => port.Kind == "sfp")));
        Assert.Equal("SFP+ LAN", report.Ports.Last().Label);
    }

    [Fact]
    public async Task The_model_written_on_the_card_is_enough_to_find_the_console()
    {
        SnmpReport report = await SnmpTopology.ReadAsync(new SnmpSession(DreamMachine(), "public"), "192.168.1.1", null, Quick with { ModelHint = "UDM SE" });

        Assert.Equal(("Ubiquiti", "UDM-SE"), (report.Vendor, report.Model));
        Assert.Equal(11, report.Ports.Count);
    }

    [Fact]
    public async Task Without_any_hint_a_linux_console_counts_only_its_real_ethernet_ports()
    {
        // niente marca, niente modello: almeno le interfacce virtuali (bridge, VLAN, tunnel, code) non sono prese
        SnmpReport report = await SnmpTopology.ReadAsync(new SnmpSession(DreamMachine(), "public"), "192.168.1.1", null, Quick);

        Assert.Equal("interfaces", report.PortsFrom);
        Assert.Equal(Enumerable.Range(0, 11).Select(i => $"eth{i}"), report.Ports.Select(port => Name(report, port.IfIndex)));
        Assert.All(report.Ports, port => Assert.Equal("rj45", port.Kind));
        Assert.True(report.Interfaces.Count(one => one.Type == 6) > 40);
    }

    [Fact]
    public async Task A_unifi_switch_is_recognised_from_its_description_with_firmware_and_uplinks()
    {
        FakeAgent agent = new();
        agent.Text("1.3.6.1.2.1.1.1.0", "USW-24-PoE, 6.6.61.15220, Linux 3.6.5");
        agent.Set("1.3.6.1.2.1.1.2.0", () => Oid("1.3.6.1.4.1.4413"));
        agent.Text("1.3.6.1.2.1.1.5.0", "sw-ufficio");
        Interface(agent, 1, "lo", 24, 0);
        for (int port = 1; port <= 26; port++)
        {
            Interface(agent, 1 + port, $"Port {port}", 6, port > 24 ? 10_000 : 1_000);
        }

        Interface(agent, 40, "switch0", 6, 1_000);

        SnmpReport report = await SnmpTopology.ReadAsync(new SnmpSession(agent, "public"), "192.168.1.2", null, Quick);

        Assert.Equal(("Ubiquiti", "USW-24-PoE", "switch", "6.6.61.15220"), (report.Vendor, report.Model, report.Kind, report.Firmware));
        Assert.Equal((24, 2), (report.Ports.Count(port => port.Kind == "rj45"), report.Ports.Count(port => port.Kind == "sfp")));
        Assert.Equal(["Port 25", "Port 26"], report.Ports.Where(port => port.Kind == "sfp").Select(port => Name(report, port.IfIndex)));
    }

    [Theory]
    [InlineData("UDMPROSE", "UDM-SE")]
    [InlineData("UniFi Dream Machine SE", "UDM-SE")]
    [InlineData("UDM-Pro", "UDM-Pro")]
    [InlineData("UDMPRO.al324.v3.2.12", "UDM-Pro")]
    [InlineData("Linux UDM-Pro-Max 5.4.213", "UDM-Pro-Max")]
    [InlineData("USW-24-PoE, 6.6.61.15220, Linux 3.6.5", "USW-24-PoE")]
    [InlineData("USW-24, 6.6.61.15220, Linux 3.6.5", "USW-24")]
    [InlineData("US-8-60W, 6.6.55.15189, Linux 3.6.5", "US-8-60W")]
    [InlineData("U6-Pro 6.6.77.15402", "U6-Pro")]
    [InlineData("UCG-Ultra", "UCG-Ultra")]
    public void The_catalog_finds_the_longest_unifi_name(string text, string model)
    {
        Assert.Equal(model, SnmpDevices.Find(string.Empty, text)?.Model);
    }

    [Theory]
    [InlineData("Zyxel", "USG FLEX 100")]
    [InlineData("", "ZyWALL USG 20 zyxel")]
    [InlineData("Cisco", "US-8")]
    [InlineData("", "Debian GNU/Linux 13")]
    public void Other_brands_never_get_a_unifi_model(string vendor, string text)
    {
        Assert.Null(SnmpDevices.Find(vendor, text));
    }

    [Fact]
    public void The_ubiquiti_discovery_answer_gives_model_firmware_and_name()
    {
        byte[] packet = Discovery(
            (0x02, [0x24, 0x5A, 0x4C, 0x00, 0x00, 0x01, 192, 168, 1, 1]),
            (0x03, Encoding.ASCII.GetBytes("UDMPROSE.al324.v4.0.21.9965.250101.1200")),
            (0x0B, Encoding.ASCII.GetBytes("Casa")),
            (0x0C, Encoding.ASCII.GetBytes("UDMPROSE")),
            (0x16, Encoding.ASCII.GetBytes("4.0.21")));

        UbiquitiInfo? info = UbiquitiDiscovery.Parse(packet);

        Assert.NotNull(info);
        Assert.Equal(("UDMPROSE", "4.0.21", "Casa", "24:5a:4c:00:00:01"), (info.Platform, info.Version, info.Name, info.Mac));
        Assert.Equal("UDM-SE", SnmpDevices.Find("Ubiquiti", info.Texts)?.Model);

        // la nostra domanda (o un pezzo) non e' una risposta
        Assert.Null(UbiquitiDiscovery.Parse([0x01, 0x00, 0x00, 0x00]));
        Assert.Null(UbiquitiDiscovery.Parse(packet[..9]));
    }

    // ------------------------------------------------------------------ Cisco: inventario, VLAN, MAC per VLAN

    [Fact]
    public async Task A_cisco_switch_gives_chassis_ports_vlans_and_the_macs_of_every_vlan()
    {
        (FakeAgent main, FakeAgent offices) = Catalyst();
        SnmpReport report = await SnmpTopology.ReadAsync(new SnmpSession(new Communities(main, offices), "public"), "192.168.1.3", null, Quick);

        Assert.Equal(("Cisco", "WS-C2960X-48FPD-L", "FOC1234X0AB", "15.2(7)E4", "switch"), (report.Vendor, report.Model, report.Serial, report.Firmware, report.Kind));
        Assert.Equal(["bridge"], report.Capabilities);

        // le prese dall'inventario: 8 in rame, le due Te sono le uscite (gabbie); Fa0 e' la porta di gestione
        Assert.Equal("entity", report.PortsFrom);
        Assert.Equal(Enumerable.Range(1, 8).Select(i => $"Gi1/0/{i}").Concat(["Te1/0/1", "Te1/0/2"]), report.Ports.Select(port => Name(report, port.IfIndex)));
        Assert.Equal([1, 2], report.Ports.Where(port => port.Kind == "sfp").Select(port => port.Number));

        // VTP: le VLAN operative (non 1002-1005), accesso e trunk
        Assert.Equal(["1 default", "10 Uffici", "20 Telefoni"], report.Vlans.Select(vlan => $"{vlan.Id} {vlan.Name}"));
        Assert.Equal(
            ["Gi1/0/1 10 []", "Gi1/0/2 20 []", "Te1/0/1 1 [10,20]"],
            report.PortVlans.Select(port => $"{Name(report, port.IfIndex)} {port.Untagged} [{string.Join(',', port.Tagged)}]"));

        // la tabella dei MAC della VLAN 10 sta nel suo contesto (public@10)
        Assert.Contains(report.Macs, mac => mac.Mac == "00:aa:bb:00:00:10" && mac.Vlan == 10 && Name(report, mac.IfIndex) == "Gi1/0/1");
        Assert.Contains(report.Macs, mac => mac.Mac == "00:aa:bb:00:00:01" && Name(report, mac.IfIndex) == "Te1/0/1");

        // il telefono in CDP: capacita', marca e modello dalla piattaforma
        SnmpNeighbor phone = Assert.Single(report.Neighbors);
        Assert.Equal(["station", "phone"], phone.Capabilities);
        Assert.Equal(("Cisco", "IP Phone 8845"), (phone.Vendor, phone.Model));
    }

    [Fact]
    public async Task A_switch_with_q_bridge_says_which_vlans_are_tagged_on_which_port()
    {
        FakeAgent agent = new();
        agent.Text("1.3.6.1.2.1.1.1.0", "Aruba JL258A 2930F-8G-PoE+-2SFP+ Switch");
        agent.Set("1.3.6.1.2.1.1.2.0", () => Oid("1.3.6.1.4.1.11.2.3.7.11.181"));
        agent.Int("1.3.6.1.2.1.1.7.0", 2);
        for (int port = 1; port <= 10; port++)
        {
            Interface(agent, port, port.ToString(System.Globalization.CultureInfo.InvariantCulture), 6, port > 8 ? 10_000 : 1_000);
            agent.Int($"1.3.6.1.2.1.17.1.4.1.2.{port}", port);
        }

        Interface(agent, 100, "DEFAULT_VLAN", 53, 0);

        // VLAN 1 senza etichetta sulle porte 1-8, VLAN 10 senza etichetta sulla 2, 10 e 20 con l'etichetta sulla 9
        agent.Text("1.3.6.1.2.1.17.7.1.4.3.1.1.1", "DEFAULT_VLAN");
        agent.Text("1.3.6.1.2.1.17.7.1.4.3.1.1.10", "Uffici");
        agent.Text("1.3.6.1.2.1.17.7.1.4.3.1.1.20", "Ospiti");
        agent.Set("1.3.6.1.2.1.17.7.1.4.3.1.2.1", () => Bits(0b1011_1111, 0b1000_0000));
        agent.Set("1.3.6.1.2.1.17.7.1.4.3.1.4.1", () => Bits(0b1011_1111, 0));
        agent.Set("1.3.6.1.2.1.17.7.1.4.3.1.2.10", () => Bits(0b0100_0000, 0b1000_0000));
        agent.Set("1.3.6.1.2.1.17.7.1.4.3.1.4.10", () => Bits(0b0100_0000, 0));
        agent.Set("1.3.6.1.2.1.17.7.1.4.3.1.2.20", () => Bits(0, 0b1000_0000));
        agent.Set("1.3.6.1.2.1.17.7.1.4.3.1.4.20", () => Bits(0, 0));
        agent.Gauge("1.3.6.1.2.1.17.7.1.4.5.1.1.2", 10);

        // un access point UniFi dietro la porta 9, con le capacita' LLDP e l'inventario LLDP-MED
        const string Ap = "0.9.1";
        agent.Int($"1.0.8802.1.1.2.1.4.1.1.4.{Ap}", 4);
        agent.Set($"1.0.8802.1.1.2.1.4.1.1.5.{Ap}", () => new SnmpValue(SnmpValue.OctetString, Convert.FromHexString("245A4C0000AA")));
        agent.Text($"1.0.8802.1.1.2.1.4.1.1.9.{Ap}", "ap-sala");
        agent.Text($"1.0.8802.1.1.2.1.4.1.1.10.{Ap}", "U6-Pro, 6.6.77.15402, Linux");
        agent.Set($"1.0.8802.1.1.2.1.4.1.1.12.{Ap}", () => Bits(0b0011_0000));
        agent.Text($"1.0.8802.1.1.2.1.5.4795.1.3.3.1.4.{Ap}", "6.6.77.15402");
        agent.Text($"1.0.8802.1.1.2.1.5.4795.1.3.3.1.5.{Ap}", "245A4C0000AA");
        agent.Text($"1.0.8802.1.1.2.1.5.4795.1.3.3.1.6.{Ap}", "Ubiquiti Inc.");
        agent.Text($"1.0.8802.1.1.2.1.5.4795.1.3.3.1.7.{Ap}", "U6-Pro");

        SnmpReport report = await SnmpTopology.ReadAsync(new SnmpSession(agent, "public"), "192.168.1.4", null, Quick);

        Assert.Equal(("HP", "switch"), (report.Vendor, report.Kind));
        Assert.Equal(["1 DEFAULT_VLAN", "10 Uffici", "20 Ospiti"], report.Vlans.Select(vlan => $"{vlan.Id} {vlan.Name}"));
        Assert.Equal(
            ["1 1 []", "2 10 []", "3 1 []", "8 1 []", "9 0 [1,10,20]"],
            report.PortVlans.Where(port => port.IfIndex is 1 or 2 or 3 or 8 or 9).Select(port => $"{port.IfIndex} {port.Untagged} [{string.Join(',', port.Tagged)}]"));
        Assert.DoesNotContain(report.PortVlans, port => port.IfIndex == 10);

        SnmpNeighbor ap = Assert.Single(report.Neighbors);
        Assert.Equal(["bridge", "ap"], ap.Capabilities);
        Assert.Equal(("Ubiquiti", "U6-Pro", "245A4C0000AA", "6.6.77.15402"), (ap.Vendor, ap.Model, ap.Serial, ap.Firmware));
    }

    // ------------------------------------------------------------------ UPS, stampante, NAS

    [Fact]
    public async Task An_ups_with_the_standard_mib_gives_model_battery_and_load()
    {
        FakeAgent agent = new();
        agent.Text("1.3.6.1.2.1.1.1.0", "Eaton 5PX");
        agent.Set("1.3.6.1.2.1.1.2.0", () => Oid("1.3.6.1.4.1.534.1"));
        agent.Text("1.3.6.1.2.1.33.1.1.1.0", "EATON");
        agent.Text("1.3.6.1.2.1.33.1.1.2.0", "5PX 1500");
        agent.Text("1.3.6.1.2.1.33.1.1.3.0", "INV: 01.14.0026");
        agent.Int("1.3.6.1.2.1.33.1.2.1.0", 2);
        agent.Int("1.3.6.1.2.1.33.1.2.3.0", 42);
        agent.Int("1.3.6.1.2.1.33.1.2.4.0", 97);
        agent.Int("1.3.6.1.2.1.33.1.4.1.0", 3);
        agent.Int("1.3.6.1.2.1.33.1.4.4.1.5.1", 31);
        agent.Int("1.3.6.1.2.1.33.1.9.5.0", 1500);
        agent.Int("1.3.6.1.2.1.33.1.2.2.0", 0);
        agent.Int("1.3.6.1.2.1.33.1.2.7.0", 27);
        agent.Int("1.3.6.1.2.1.33.1.3.3.1.3.1", 231);
        agent.Int("1.3.6.1.2.1.33.1.4.4.1.2.1", 230);
        agent.Int("1.3.6.1.2.1.33.1.4.4.1.4.1", 465);
        agent.Gauge("1.3.6.1.2.1.33.1.6.1.0", 0);
        agent.Int("1.3.6.1.2.1.33.1.7.3.0", 1);

        SnmpReport report = await SnmpTopology.ReadAsync(new SnmpSession(agent, "public"), "192.168.1.5", null, Quick);

        Assert.Equal(("Eaton", "5PX 1500", "ups"), (report.Vendor, report.Model, report.Kind));
        Assert.Equal(new SnmpUps("EATON", "5PX 1500", "INV: 01.14.0026", 1500, 97, 42, false, 31)
        {
            Battery = "ok",
            Source = "line",
            Celsius = 27,
            InputVolts = 231,
            OutputVolts = 230,
            Watts = 465,
            SecondsOnBattery = 0,
            Test = "pass",
        }, report.Ups);
        Assert.Empty(report.Ups!.Alarms);
    }

    [Fact]
    public async Task The_alarms_of_an_ups_say_replace_the_battery_overload_and_on_battery()
    {
        FakeAgent agent = new();
        agent.Text("1.3.6.1.2.1.1.1.0", "NetMan 204");
        agent.Set("1.3.6.1.2.1.1.2.0", () => Oid("1.3.6.1.4.1.5491.6"));
        agent.Text("1.3.6.1.2.1.33.1.1.1.0", "RPS SpA");
        agent.Text("1.3.6.1.2.1.33.1.1.2.0", "SEP 2200");
        agent.Int("1.3.6.1.2.1.33.1.2.1.0", 3);
        agent.Int("1.3.6.1.2.1.33.1.2.2.0", 185);
        agent.Int("1.3.6.1.2.1.33.1.2.3.0", 6);
        agent.Int("1.3.6.1.2.1.33.1.2.4.0", 18);
        agent.Int("1.3.6.1.2.1.33.1.2.7.0", -2);
        agent.Int("1.3.6.1.2.1.33.1.3.3.1.3.1", 0);
        agent.Int("1.3.6.1.2.1.33.1.4.4.1.5.1", 104);
        agent.Gauge("1.3.6.1.2.1.33.1.6.1.0", 4);
        agent.Set("1.3.6.1.2.1.33.1.6.2.1.2.1", () => Oid("1.3.6.1.2.1.33.1.6.3.1"));
        agent.Set("1.3.6.1.2.1.33.1.6.2.1.2.2", () => Oid("1.3.6.1.2.1.33.1.6.3.8"));
        agent.Set("1.3.6.1.2.1.33.1.6.2.1.2.3", () => Oid("1.3.6.1.2.1.33.1.6.3.2"));
        agent.Set("1.3.6.1.2.1.33.1.6.2.1.2.4", () => Oid("1.3.6.1.4.1.5491.99.1"));
        agent.Set("1.3.6.1.2.1.33.1.6.2.1.2.5", () => Oid("1.3.6.1.2.1.33.1.6.3.8"));
        agent.Int("1.3.6.1.2.1.33.1.7.3.0", 3);

        SnmpReport report = await SnmpTopology.ReadAsync(new SnmpSession(agent, "public"), "192.168.1.7", null, Quick);

        SnmpUps ups = Assert.IsType<SnmpUps>(report.Ups);
        Assert.Equal(["Batteria da sostituire", "Sovraccarico"], ups.Alarms);
        Assert.True(ups.Replace);
        Assert.True(ups.OnBattery);
        Assert.Equal(("low", "battery", "failed", 185), (ups.Battery, ups.Source, ups.Test, ups.SecondsOnBattery));
        Assert.Equal((18, 6, 104), (ups.Charge, ups.Minutes, ups.Load));
        // -2 gradi si', 0 volt in ingresso (manca la corrente) e' «non si sa»
        Assert.Equal((-2, -1, -1, -1), (ups.Celsius, ups.InputVolts, ups.OutputVolts, ups.Watts));
    }

    [Fact]
    public async Task An_apc_ups_that_speaks_only_v1_is_read_one_value_at_a_time()
    {
        FakeAgent agent = new() { OnlyV1 = true };
        agent.Text("1.3.6.1.2.1.1.1.0", "APC Web/SNMP Management Card (MB:v4.1.0 PF:v6.4.6 PN:apc_hw05_aos_646.bin)");
        agent.Set("1.3.6.1.2.1.1.2.0", () => Oid("1.3.6.1.4.1.318.1.3.27"));
        agent.Text("1.3.6.1.4.1.318.1.1.1.1.1.1.0", "Smart-UPS 1500");
        agent.Text("1.3.6.1.4.1.318.1.1.1.1.2.1.0", "UPS 09.3");
        agent.Text("1.3.6.1.4.1.318.1.1.1.1.2.3.0", "AS1234567890");
        agent.Gauge("1.3.6.1.4.1.318.1.1.1.2.2.1.0", 100);
        agent.Set("1.3.6.1.4.1.318.1.1.1.2.2.3.0", () => new SnmpValue(SnmpValue.TimeTicks, Ber.Unsigned(360_000)));
        agent.Int("1.3.6.1.4.1.318.1.1.1.4.1.1.0", 3);
        agent.Gauge("1.3.6.1.4.1.318.1.1.1.4.2.3.0", 18);
        agent.Int("1.3.6.1.4.1.318.1.1.1.2.1.1.0", 2);
        agent.Set("1.3.6.1.4.1.318.1.1.1.2.1.2.0", () => new SnmpValue(SnmpValue.TimeTicks, Ber.Unsigned(18_000)));
        agent.Gauge("1.3.6.1.4.1.318.1.1.1.2.2.2.0", 31);
        agent.Int("1.3.6.1.4.1.318.1.1.1.2.2.4.0", 2);
        agent.Gauge("1.3.6.1.4.1.318.1.1.1.3.2.1.0", 0);
        agent.Gauge("1.3.6.1.4.1.318.1.1.1.4.2.1.0", 230);
        agent.Int("1.3.6.1.4.1.318.1.1.1.7.2.3.0", 1);

        SnmpReport report = await SnmpTopology.ReadAsync(new SnmpSession(agent, "public"), "192.168.1.6", null, Quick);

        Assert.Equal(SnmpPdu.Version1, report.Version);
        Assert.Equal(("APC", "Smart-UPS 1500", "AS1234567890", "ups"), (report.Vendor, report.Model, report.Serial, report.Kind));
        Assert.Equal(new SnmpUps("APC", "Smart-UPS 1500", "UPS 09.3", 1500, 100, 60, true, 18)
        {
            Battery = "ok",
            Replace = true,
            Source = "battery",
            Celsius = 31,
            OutputVolts = 230,
            SecondsOnBattery = 180,
            Test = "pass",
        }, report.Ups);
    }

    [Fact]
    public async Task A_printer_gives_its_model_and_serial()
    {
        FakeAgent agent = new();
        agent.Text("1.3.6.1.2.1.1.1.0", "HP ETHERNET MULTI-ENVIRONMENT,ROM none,JETDIRECT,JD153,EEPROM JSI24090012");
        agent.Set("1.3.6.1.2.1.1.2.0", () => Oid("1.3.6.1.4.1.11.2.3.9.1"));
        agent.Set("1.3.6.1.2.1.25.3.2.1.2.1", () => Oid("1.3.6.1.2.1.25.3.1.5"));
        agent.Text("1.3.6.1.2.1.25.3.2.1.3.1", "HP LaserJet Pro M404dn");
        agent.Text("1.3.6.1.2.1.43.5.1.1.17.1", "PHB1234567");
        Interface(agent, 1, "NetDrvr", 6, 1_000);

        SnmpReport report = await SnmpTopology.ReadAsync(new SnmpSession(agent, "public"), "192.168.1.7", null, Quick);

        Assert.Equal(("HP", "HP LaserJet Pro M404dn", "PHB1234567", "printer"), (report.Vendor, report.Model, report.Serial, report.Kind));
        Assert.Single(report.Ports);
    }

    [Fact]
    public async Task A_synology_nas_gives_model_serial_and_dsm_version()
    {
        FakeAgent agent = new();
        agent.Text("1.3.6.1.2.1.1.1.0", "Linux nas 4.4.302+ #69057 SMP Fri Jan 12 17:02:59 CST 2024 x86_64");
        agent.Set("1.3.6.1.2.1.1.2.0", () => Oid("1.3.6.1.4.1.8072.3.2.10"));
        agent.Text("1.3.6.1.4.1.6574.1.5.1.0", "DS920+");
        agent.Text("1.3.6.1.4.1.6574.1.5.2.0", "2040PCN123456");
        agent.Text("1.3.6.1.4.1.6574.1.5.3.0", "DSM 7.2-64570");
        Interface(agent, 1, "lo", 24, 0);
        Interface(agent, 2, "eth0", 6, 1_000);
        Interface(agent, 3, "eth1", 6, 1_000);
        Interface(agent, 4, "docker0", 6, 0);
        Interface(agent, 5, "bond0", 6, 2_000);

        SnmpReport report = await SnmpTopology.ReadAsync(new SnmpSession(agent, "public"), "192.168.1.8", null, Quick);

        Assert.Equal(("Synology", "DS920+", "2040PCN123456", "DSM 7.2-64570", "nas"), (report.Vendor, report.Model, report.Serial, report.Firmware, report.Kind));
        Assert.Equal(["eth0", "eth1"], report.Ports.Select(port => Name(report, port.IfIndex)));
    }

    // ------------------------------------------------------------------ le prese, senza agente

    [Fact]
    public void Junos_names_put_the_uplink_module_in_cages_and_drop_the_logical_units()
    {
        List<SnmpInterface> list =
        [
            .. Enumerable.Range(0, 24).Select(i => Plain(500 + i, $"ge-0/0/{i}")),
            .. Enumerable.Range(0, 4).Select(i => Plain(600 + i, $"xe-0/1/{i}")),
            Plain(700, "ge-0/0/0.0"), Plain(701, "me0"), Plain(702, "vme"), Plain(703, "irb")
        ];

        (List<SnmpPort> ports, string from) = SnmpPorts.Classify(list, null);

        Assert.Equal("interfaces", from);
        Assert.Equal((24, 4), (ports.Count(port => port.Kind == "rj45"), ports.Count(port => port.Kind == "sfp")));
        Assert.Equal("ge-0/0/0", list.Single(one => one.Index == ports[0].IfIndex).Name);
    }

    [Fact]
    public void Multigig_copper_named_te_stays_copper_and_the_module_is_cages()
    {
        List<SnmpInterface> list =
        [
            .. Enumerable.Range(1, 24).Select(i => Plain(i, $"Te1/0/{i}")),
            .. Enumerable.Range(1, 8).Select(i => Plain(100 + i, $"Te1/1/{i}")),
            Plain(200, "Gi0/0"), Plain(201, "Ap1/0/1"), Plain(202, "Vl1"), Plain(203, "Po1")
        ];

        (List<SnmpPort> ports, _) = SnmpPorts.Classify(list, null);

        Assert.Equal((24, 8), (ports.Count(port => port.Kind == "rj45"), ports.Count(port => port.Kind == "sfp")));
    }

    [Fact]
    public void Mikrotik_fortigate_and_windows_names_are_sorted_and_filtered()
    {
        (List<SnmpPort> mikrotik, _) = SnmpPorts.Classify(
            [Plain(1, "ether1"), Plain(2, "ether10"), Plain(3, "ether2"), Plain(4, "sfp-sfpplus1"), Plain(5, "bridge"), Plain(6, "vlan10"), Plain(7, "wlan1")], null);
        Assert.Equal(["1:rj45 1", "3:rj45 2", "2:rj45 3", "4:sfp 1"], mikrotik.Select(port => $"{port.IfIndex}:{port.Kind} {port.Number}"));

        (List<SnmpPort> fortigate, _) = SnmpPorts.Classify(
            [Plain(1, "wan1"), Plain(2, "port1"), Plain(3, "port2"), Plain(4, "x1"), Plain(5, "fortilink"), Plain(6, "ssl.root"), Plain(7, "npu0_vlink0")], null);
        Assert.Equal(["port1", "port2", "wan1", "x1"], fortigate.Select(port => port.IfIndex switch { 1 => "wan1", 2 => "port1", 3 => "port2", _ => "x1" }));
        Assert.Equal("wan", fortigate.Single(port => port.IfIndex == 1).Role);
        Assert.Equal("sfp", fortigate.Single(port => port.IfIndex == 4).Kind);

        (List<SnmpPort> windows, _) = SnmpPorts.Classify(
        [
            Plain(11, "ethernet_32769", "Intel(R) Ethernet Connection (7) I219-LM"),
            Plain(12, "ethernet_32770", "Intel(R) Ethernet Connection (7) I219-LM-WFP Native MAC Layer LightWeight Filter-0000"),
            Plain(13, "ethernet_32771", "Intel(R) Ethernet Connection (7) I219-LM-QoS Packet Scheduler-0000"),
            Plain(14, "ethernet_32772", "WAN Miniport (Network Monitor)"),
            Plain(15, "ethernet_32773", "Hyper-V Virtual Ethernet Adapter")
        ], null);
        Assert.Equal([11], windows.Select(port => port.IfIndex));
    }

    [Fact]
    public void A_model_without_interfaces_still_has_its_panel()
    {
        (List<SnmpPort> ports, string from) = SnmpPorts.Classify([], SnmpDevices.Named("USW-Pro-48-PoE"));

        Assert.Equal("catalog", from);
        Assert.Equal((48, 4), (ports.Count(port => port.Kind == "rj45"), ports.Count(port => port.Kind == "sfp")));
        Assert.All(ports, port => Assert.Equal(0, port.IfIndex));
    }

    // ------------------------------------------------------------------ testi e bit

    [Theory]
    [InlineData("1.3.6.1.4.1.9.1.1208", "Cisco")]
    [InlineData("1.3.6.1.4.1.41112.1.6", "Ubiquiti")]
    [InlineData("1.3.6.1.4.1.14988.1", "MikroTik")]
    [InlineData("1.3.6.1.4.1.8072.3.2.10", "")]
    [InlineData("1.3.6.1.4.1.4413", "")]
    [InlineData("1.3.6.1.2.1.1", "")]
    public void The_vendor_comes_from_the_enterprise_number(string objectId, string vendor)
    {
        Assert.Equal(vendor, SnmpDevices.VendorOf(objectId));
    }

    [Theory]
    [InlineData("USW-24-PoE, 6.6.61.15220, Linux 3.6.5", "6.6.61.15220")]
    [InlineData("Cisco IOS Software, C2960X Software (C2960X-UNIVERSALK9-M), Version 15.2(7)E4, RELEASE SOFTWARE (fc2)", "15.2(7)E4")]
    [InlineData("Juniper Networks, Inc. ex2300-24t Ethernet Switch, kernel JUNOS 21.4R3-S4.9, Build date", "")]
    [InlineData("ProCurve J9773A Switch 2530-24G-PoEP, revision YA.16.10.0012, ROM YA.15.20", "")]
    [InlineData("Brother NC-8300h, Firmware Ver.1.04 (19.11.01)", "1.04")]
    public void The_firmware_is_read_from_the_description(string description, string firmware)
    {
        Assert.Equal(firmware, SnmpDevices.FirmwareOf(description));
    }

    [Fact]
    public void Port_lists_capabilities_and_cdp_words_are_read_bit_by_bit()
    {
        Assert.Equal([1, 3, 9, 16], SnmpTopology.Members(Bits(0b1010_0000, 0b1000_0001)));
        Assert.Equal(["bridge", "router"], SnmpTopology.LldpCapabilities(Bits(0b0010_1000)));
        Assert.Equal(["router", "bridge"], SnmpTopology.CdpCapabilities(new SnmpValue(SnmpValue.OctetString, [0, 0, 0, 0x29])));
    }

    // ------------------------------------------------------------------ gli apparati finti

    /// <summary>
    /// Una UDM SE come la mostra net-snmp: eth0-eth10 (le prese) e tutto quello che Linux ci mette
    /// intorno, quasi tutto di tipo Ethernet: switch0, i bridge delle reti, la VLAN sulla WAN, i
    /// tunnel, le code (ifb, imq), WireGuard, Teleport. I MAC sono di Ubiquiti.
    /// </summary>
    private static FakeAgent DreamMachine()
    {
        FakeAgent agent = new();
        agent.Text("1.3.6.1.2.1.1.1.0", "Linux Casa 4.19.152-al-linux-v10.2.0-v4.0.21.9965-a1b2c3d #1 SMP Thu Jan 1 00:00:00 CST 2026 aarch64");
        agent.Set("1.3.6.1.2.1.1.2.0", () => Oid("1.3.6.1.4.1.8072.3.2.10"));
        agent.Text("1.3.6.1.2.1.1.5.0", "Casa");
        agent.Int("1.3.6.1.2.1.1.7.0", 72);

        int index = 1;
        Interface(agent, index++, "lo", 24, 0);
        for (int i = 0; i <= 10; i++)
        {
            Interface(agent, index++, $"eth{i}", 6, i switch { 8 => 2_500, 9 or 10 => 10_000, _ => 1_000 }, $"245A4C0000{i:X2}");
        }

        string[] virtuals =
        [
            "switch0", "br0", "br10", "br20", "br30", "br0.mac", "eth8.835", "ppp0", "gre0", "gretap0", "erspan0", "ip_vti0", "ip6_vti0", "sit0", "ip6tnl0", "ip6gre0",
            "teql0", "dummy0", "imq0", "imq1", "wgsrv1", "tlprt0", "tun0", "vtun64",
            .. Enumerable.Range(0, 11).Select(i => $"ifbeth{i}"), "ifbppp0", "ifb0", "ifb1"
        ];
        foreach (string name in virtuals)
        {
            Interface(agent, index++, name, name.StartsWith("ppp", StringComparison.Ordinal) ? 23 : 6, 0);
        }

        return agent;
    }

    /// <summary>
    /// Un Catalyst 2960X ridotto: 8 Gi, 2 Te, la porta di gestione Fa0, le VLAN 1, 10, 20 (e le
    /// 1002-1005 di sempre), un trunk sulla Te1/0/1, un telefono in CDP. La tabella dei MAC della
    /// VLAN 10 risponde solo alla community public@10.
    /// </summary>
    private static (FakeAgent Main, FakeAgent Offices) Catalyst()
    {
        FakeAgent agent = new();
        agent.Text("1.3.6.1.2.1.1.1.0", "Cisco IOS Software, C2960X Software (C2960X-UNIVERSALK9-M), Version 15.2(7)E4, RELEASE SOFTWARE (fc2)");
        agent.Set("1.3.6.1.2.1.1.2.0", () => Oid("1.3.6.1.4.1.9.1.1208"));
        agent.Text("1.3.6.1.2.1.1.5.0", "sw-piano1");
        agent.Int("1.3.6.1.2.1.1.7.0", 2);
        agent.Set("1.0.8802.1.1.2.1.3.6.0", () => Bits(0b0010_0000, 0));

        for (int port = 1; port <= 8; port++)
        {
            Interface(agent, 10100 + port, $"Gi1/0/{port}", 6, 1_000);
        }

        Interface(agent, 10201, "Te1/0/1", 6, 10_000);
        Interface(agent, 10202, "Te1/0/2", 6, 10_000);
        Interface(agent, 1, "Vl1", 53, 1_000);
        Interface(agent, 10, "Vl10", 53, 1_000);
        Interface(agent, 5001, "Po1", 53, 20_000);
        Interface(agent, 14501, "Nu0", 1, 0);
        Interface(agent, 14502, "Fa0", 6, 100);

        // ENTITY-MIB: lo chassis (1) e le porte (classe 10), con l'interfaccia di ognuna
        agent.Int("1.3.6.1.2.1.47.1.1.1.1.5.1", 3);
        agent.Text("1.3.6.1.2.1.47.1.1.1.1.2.1", "WS-C2960X-48FPD-L");
        agent.Text("1.3.6.1.2.1.47.1.1.1.1.10.1", "15.2(7)E4");
        agent.Text("1.3.6.1.2.1.47.1.1.1.1.11.1", "FOC1234X0AB");
        agent.Text("1.3.6.1.2.1.47.1.1.1.1.12.1", "Cisco Systems Inc.");
        agent.Text("1.3.6.1.2.1.47.1.1.1.1.13.1", "WS-C2960X-48FPD-L");
        int entity = 1000;
        foreach (int ifIndex in Enumerable.Range(10101, 8).Concat([10201, 10202, 14502]))
        {
            entity++;
            agent.Int($"1.3.6.1.2.1.47.1.1.1.1.5.{entity}", 10);
            agent.Set($"1.3.6.1.2.1.47.1.3.2.1.2.{entity}.0", () => Oid($"1.3.6.1.2.1.2.2.1.1.{ifIndex}"));
        }

        // VTP: VLAN 1, 10, 20 e le quattro storiche; accesso sulle Gi1/0/1-2, trunk sulla Te1/0/1
        foreach ((int id, string name) in new[] { (1, "default"), (10, "Uffici"), (20, "Telefoni"), (1002, "fddi-default"), (1003, "token-ring-default"), (1004, "fddinet-default"), (1005, "trnet-default") })
        {
            agent.Int($"1.3.6.1.4.1.9.9.46.1.3.1.1.2.1.{id}", 1);
            agent.Text($"1.3.6.1.4.1.9.9.46.1.3.1.1.4.1.{id}", name);
        }

        agent.Int("1.3.6.1.4.1.9.9.68.1.2.2.1.2.10101", 10);
        agent.Int("1.3.6.1.4.1.9.9.68.1.2.2.1.2.10102", 20);
        agent.Int("1.3.6.1.4.1.9.9.46.1.6.1.1.14.10201", 1);
        agent.Int("1.3.6.1.4.1.9.9.46.1.6.1.1.14.10202", 2);
        agent.Int("1.3.6.1.4.1.9.9.46.1.6.1.1.5.10201", 1);

        // VLAN abilitate sul trunk: tutte (128 byte di 0xFF): restano quelle che esistono
        agent.Set("1.3.6.1.4.1.9.9.46.1.6.1.1.4.10201", () => new SnmpValue(SnmpValue.OctetString, Enumerable.Repeat((byte)0xFF, 128).ToArray()));

        // il bridge e la tabella dei MAC del contesto normale (VLAN 1): il vicino dietro il trunk
        agent.Int("1.3.6.1.2.1.17.1.4.1.2.25", 10201);
        agent.Int("1.3.6.1.2.1.17.4.3.1.2.0.170.187.0.0.1", 25);

        // CDP: un telefono sulla Gi1/0/2
        agent.Text("1.3.6.1.4.1.9.9.23.1.2.1.1.6.10102.1", "SEP00AABB000020");
        agent.Text("1.3.6.1.4.1.9.9.23.1.2.1.1.7.10102.1", "Port 1");
        agent.Text("1.3.6.1.4.1.9.9.23.1.2.1.1.8.10102.1", "Cisco IP Phone 8845");
        agent.Set("1.3.6.1.4.1.9.9.23.1.2.1.1.9.10102.1", () => new SnmpValue(SnmpValue.OctetString, [0, 0, 0x04, 0x90]));

        // il contesto della VLAN 10: le sue porte del bridge e il suo MAC
        FakeAgent offices = new() { Community = "public@10" };
        offices.Int("1.3.6.1.2.1.17.1.4.1.2.1", 10101);
        offices.Int("1.3.6.1.2.1.17.4.3.1.2.0.170.187.0.0.16", 1);
        return (agent, offices);
    }

    private static void Interface(FakeAgent agent, int index, string name, int type, long mbps, string mac = "")
    {
        agent.Text($"1.3.6.1.2.1.2.2.1.2.{index}", name);
        agent.Int($"1.3.6.1.2.1.2.2.1.3.{index}", type);
        agent.Int($"1.3.6.1.2.1.2.2.1.8.{index}", 1);
        agent.Text($"1.3.6.1.2.1.31.1.1.1.1.{index}", name);
        agent.Gauge($"1.3.6.1.2.1.31.1.1.1.15.{index}", (uint)mbps);
        if (mac.Length > 0)
        {
            agent.Set($"1.3.6.1.2.1.2.2.1.6.{index}", () => new SnmpValue(SnmpValue.OctetString, Convert.FromHexString(mac)));
        }
    }

    private static SnmpInterface Plain(int index, string name, string description = "") =>
        new(index, name, description.Length > 0 ? description : name, string.Empty, 6, 1000, string.Empty, 1, null, null, true);

    private static SnmpValue Oid(string dotted) => new(SnmpValue.ObjectId, Ber.Oid(SnmpPdu.Oid(dotted)));

    private static SnmpValue Bits(params byte[] bytes) => new(SnmpValue.OctetString, bytes);

    private static string Name(SnmpReport report, int ifIndex) => report.Interfaces.FirstOrDefault(one => one.Index == ifIndex)?.Name ?? $"#{ifIndex}";

    private static string Describe(SnmpReport report, SnmpPort port) =>
        $"{Name(report, port.IfIndex)}={port.Kind} {port.Number} '{port.Label}'{(port.Role.Length > 0 ? " " + port.Role : string.Empty)}";

    private static byte[] Discovery(params (byte Type, byte[] Value)[] fields)
    {
        List<byte> body = [];
        foreach ((byte type, byte[] value) in fields)
        {
            body.AddRange([type, (byte)(value.Length >> 8), (byte)value.Length, .. value]);
        }

        return [0x01, 0x00, (byte)(body.Count >> 8), (byte)body.Count, .. body];
    }

    /// <summary>Le marche dai MAC, come l'elenco IEEE: 24:5a:4c e' Ubiquiti.</summary>
    private sealed class FakeVendors : IVendorLookup
    {
        public string Describe(string mac) => mac.StartsWith("24:5a:4c", StringComparison.OrdinalIgnoreCase) ? "Ubiquiti Inc" : string.Empty;
    }

    /// <summary>Piu' agenti sullo stesso indirizzo, uno per community: risponde quello giusto.</summary>
    private sealed class Communities(params FakeAgent[] agents) : ISnmpTransport
    {
        public Task<byte[]?> AskAsync(byte[] request, CancellationToken cancellationToken) =>
            Task.FromResult(agents.Select(agent => agent.Answer(request)).FirstOrDefault(answer => answer is not null));
    }
}
