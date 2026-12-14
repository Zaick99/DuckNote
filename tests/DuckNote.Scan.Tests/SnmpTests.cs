using System.Net;
using System.Net.Sockets;
using System.Text;
using DuckNote.Scan.Snmp;

namespace DuckNote.Scan.Tests;

/// <summary>
/// SNMP per la mappa: i pacchetti (byte per byte), la conversazione con l'agente (GetBulk, tooBig,
/// ritorno a v1, ripetizioni), la lettura di uno switch (interfacce, LLDP, CDP, tabelle MAC, ARP,
/// traffico) e il limite alla rete locale. L'agente e' finto e ha un codificatore BER suo, cosi'
/// le prove non controllano il codice con se stesso.
/// </summary>
public class SnmpTests
{
    private static readonly uint[][] SystemGroup =
    [
        SnmpPdu.Oid("1.3.6.1.2.1.1.1.0"),
        SnmpPdu.Oid("1.3.6.1.2.1.1.5.0")
    ];

    // ------------------------------------------------------------------ pacchetti

    [Fact]
    public void A_get_request_has_the_bytes_of_the_rfc()
    {
        byte[] request = SnmpPdu.Request(SnmpPdu.Version2c, "public", SnmpPdu.Get, 1, [SnmpPdu.Oid("1.3.6.1.2.1.1.1.0")]);

        Assert.Equal(Convert.FromHexString("302602010104067075626C6963A019020101020100020100300E300C06082B060102010101000500"), request);
    }

    [Fact]
    public void A_getbulk_request_carries_non_repeaters_and_max_repetitions()
    {
        byte[] request = SnmpPdu.Request(SnmpPdu.Version2c, "public", SnmpPdu.GetBulk, 7, [SnmpPdu.Oid("1.3.6.1.2.1.2.2.1.2")], 0, 24);
        Decoded decoded = Ber.DecodeRequest(request);

        Assert.Equal(SnmpPdu.GetBulk, decoded.Type);
        Assert.Equal(7, decoded.Id);
        Assert.Equal(0, decoded.NonRepeaters);
        Assert.Equal(24, decoded.MaxRepetitions);
        Assert.Equal("1.3.6.1.2.1.2.2.1.2", SnmpPdu.Format(decoded.Oids[0]));
    }

    [Fact]
    public void A_response_is_read_with_its_values()
    {
        // sysDescr = "Linux", come lo manda un agente vero
        SnmpResponse? response = SnmpPdu.Parse(Convert.FromHexString("302B02010104067075626C6963A21E020101020100020100301330110608" + "2B06010201010100" + "04054C696E7578"));

        Assert.NotNull(response);
        Assert.Equal(1, response.RequestId);
        Assert.Equal(0, response.ErrorStatus);
        Assert.Equal("1.3.6.1.2.1.1.1.0", SnmpPdu.Format(response.Bindings[0].Oid));
        Assert.Equal("Linux", response.Bindings[0].Value.AsText());
    }

    [Theory]
    [InlineData((byte)0x46, "00FFFFFFFFFFFFFFFF", ulong.MaxValue)]
    [InlineData((byte)0x46, "0100000000", 4294967296UL)]
    [InlineData((byte)0x41, "00FFFFFFFF", 4294967295UL)]
    [InlineData((byte)0x42, "3B9ACA00", 1000000000UL)]
    [InlineData((byte)0x43, "01E240", 123456UL)]
    public void Counters_and_gauges_are_unsigned(byte type, string hex, ulong expected)
    {
        Assert.Equal(expected, new SnmpValue(type, Convert.FromHexString(hex)).AsUnsigned());
    }

    [Fact]
    public void Integers_have_a_sign_and_the_special_values_are_missing()
    {
        Assert.Equal(-1, new SnmpValue(SnmpValue.Integer, [0xFF]).AsLong());
        Assert.Equal(128, new SnmpValue(SnmpValue.Integer, [0x00, 0x80]).AsLong());
        Assert.True(new SnmpValue(SnmpValue.NoSuchObject, []).IsMissing);
        Assert.True(new SnmpValue(SnmpValue.NoSuchInstance, []).IsMissing);
        Assert.True(new SnmpValue(SnmpValue.EndOfMibView, []).IsMissing);
        Assert.False(new SnmpValue(SnmpValue.OctetString, []).IsMissing);
    }

    [Fact]
    public void Text_macs_and_addresses_come_out_clean()
    {
        Assert.Equal("Rack 1", new SnmpValue(SnmpValue.OctetString, Encoding.UTF8.GetBytes("Rack 1\0\0")).AsText());
        Assert.Equal("a b", new SnmpValue(SnmpValue.OctetString, [(byte)'a', 0x07, (byte)'b']).AsText());
        Assert.Equal("00:11:22:aa:bb:cc", new SnmpValue(SnmpValue.OctetString, [0x00, 0x11, 0x22, 0xAA, 0xBB, 0xCC]).AsMac());
        Assert.Equal(string.Empty, new SnmpValue(SnmpValue.OctetString, [0x00, 0x11]).AsMac());
        Assert.Equal("192.168.1.20", new SnmpValue(SnmpValue.IpAddress, [192, 168, 1, 20]).AsIp());
        Assert.Equal("1.3.6.1.4.1.9", new SnmpValue(SnmpValue.ObjectId, Ber.Oid(SnmpPdu.Oid("1.3.6.1.4.1.9"))).AsText());
    }

    [Theory]
    [InlineData("1.3.6.1.2.1.1.1.0", "2B06010201010100")]
    [InlineData("1.0.8802.1.1.2", "28C462010102")]
    [InlineData("1.3.6.1.4.1.2147483647", "2B0601040187FFFFFF7F")]
    [InlineData("2.999.3", "883703")]
    public void Oids_with_big_arcs_go_and_come_back(string dotted, string hex)
    {
        byte[] encoded = SnmpPdu.EncodeOid(SnmpPdu.Oid(dotted));

        Assert.Equal(hex, Convert.ToHexString(encoded));
        Assert.Equal(dotted, SnmpPdu.Format(SnmpPdu.DecodeOid(encoded)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("30")]
    [InlineData("3005020101")]
    [InlineData("302B02010104067075626C6963A21E02010102010002010030133011060820")]
    [InlineData("302602010104067075626C6963A019020101020100020100300E300C06082B060102010101000500")]
    [InlineData("3084FFFFFFFF")]
    public void Broken_packets_and_requests_are_not_responses(string hex)
    {
        Assert.Null(SnmpPdu.Parse(Convert.FromHexString(hex)));
    }

    [Fact]
    public void Oids_are_ordered_like_the_tables()
    {
        Assert.True(SnmpPdu.Compare(SnmpPdu.Oid("1.3.6.1.2.1.2.2.1.2.9"), SnmpPdu.Oid("1.3.6.1.2.1.2.2.1.2.10")) < 0);
        Assert.True(SnmpPdu.Compare(SnmpPdu.Oid("1.3.6.1.2.1.2.2.1.2"), SnmpPdu.Oid("1.3.6.1.2.1.2.2.1.2.1")) < 0);
        Assert.True(SnmpPdu.StartsWith(SnmpPdu.Oid("1.3.6.1.2.1.2.2.1.2.1"), SnmpPdu.Oid("1.3.6.1.2.1.2.2.1.2")));
        Assert.False(SnmpPdu.StartsWith(SnmpPdu.Oid("1.3.6.1.2.1.2.2.1.3.1"), SnmpPdu.Oid("1.3.6.1.2.1.2.2.1.2")));
        Assert.False(SnmpPdu.StartsWith(SnmpPdu.Oid("1.3.6.1.2.1.2.2.1.2"), SnmpPdu.Oid("1.3.6.1.2.1.2.2.1.2")));
    }

    // ------------------------------------------------------------------ conversazione

    [Fact]
    public async Task A_walk_asks_fewer_rows_when_the_answer_is_too_big_and_stops_at_the_end_of_the_column()
    {
        FakeAgent agent = new() { MaxPacket = 900 };
        for (int i = 1; i <= 100; i++)
        {
            agent.Text($"1.3.6.1.2.1.2.2.1.2.{i}", $"GigabitEthernet1/0/{i}");
            agent.Int($"1.3.6.1.2.1.2.2.1.3.{i}", 6);
        }

        SnmpSession session = new(agent, "public");
        IReadOnlyList<SnmpBinding> rows = await session.WalkAsync(SnmpPdu.Oid("1.3.6.1.2.1.2.2.1.2"));

        Assert.Equal(100, rows.Count);
        Assert.Equal("GigabitEthernet1/0/1", rows[0].Value.AsText());
        Assert.Equal("GigabitEthernet1/0/100", rows[^1].Value.AsText());
        Assert.True(agent.TooBig > 0);
        Assert.All(agent.Types, type => Assert.Equal(SnmpPdu.GetBulk, type));
    }

    [Fact]
    public async Task An_agent_that_speaks_only_v1_is_walked_with_getnext()
    {
        FakeAgent agent = new() { OnlyV1 = true };
        agent.Text("1.3.6.1.2.1.1.1.0", "Old printer");
        agent.Text("1.3.6.1.2.1.1.5.0", "printer");
        for (int i = 1; i <= 3; i++)
        {
            agent.Text($"1.3.6.1.2.1.2.2.1.2.{i}", $"port{i}");
        }

        SnmpSession session = new(agent, "public", retries: 0);
        IReadOnlyList<SnmpBinding>? system = await session.GetAsync(SystemGroup);
        IReadOnlyList<SnmpBinding> rows = await session.WalkAsync(SnmpPdu.Oid("1.3.6.1.2.1.2.2.1.2"));

        Assert.NotNull(system);
        Assert.Equal(SnmpPdu.Version1, session.Version);
        Assert.Equal("Old printer", system[0].Value.AsText());
        Assert.Equal(["port1", "port2", "port3"], rows.Select(row => row.Value.AsText()));
        Assert.DoesNotContain(SnmpPdu.GetBulk, agent.Types);
        Assert.Contains(SnmpPdu.GetNext, agent.Types);
    }

    [Fact]
    public async Task A_lost_request_is_asked_again()
    {
        FakeAgent agent = new() { Drop = 1 };
        agent.Text("1.3.6.1.2.1.1.1.0", "Switch");
        agent.Text("1.3.6.1.2.1.1.5.0", "sw");

        SnmpSession session = new(agent, "public");
        IReadOnlyList<SnmpBinding>? system = await session.GetAsync(SystemGroup);

        Assert.NotNull(system);
        Assert.Equal(SnmpPdu.Version2c, session.Version);
        Assert.Equal(2, session.Requests);
    }

    [Fact]
    public async Task A_wrong_community_gets_no_answer_in_any_version()
    {
        FakeAgent agent = new() { Community = "segreta" };
        agent.Text("1.3.6.1.2.1.1.1.0", "Switch");

        SnmpReport report = await SnmpTopology.ReadAsync(new SnmpSession(agent, "public"), "192.168.1.1");

        Assert.False(report.Ok);
        Assert.Equal(SnmpReport.NoAnswer, report.Error);
        // due tentativi in v2c, due in v1
        Assert.Equal(4, report.Requests);
    }

    [Fact]
    public async Task A_walk_stops_when_the_agent_goes_backwards()
    {
        FakeAgent agent = new() { Backwards = true };
        for (int i = 1; i <= 5; i++)
        {
            agent.Text($"1.3.6.1.2.1.2.2.1.2.{i}", $"port{i}");
        }

        IReadOnlyList<SnmpBinding> rows = await new SnmpSession(agent, "public").WalkAsync(SnmpPdu.Oid("1.3.6.1.2.1.2.2.1.2"));

        Assert.True(rows.Count <= 5);
        Assert.True(agent.Types.Count < 10);
    }

    // ------------------------------------------------------------------ lettura di uno switch

    [Fact]
    public async Task A_switch_gives_interfaces_neighbours_mac_tables_arp_and_traffic()
    {
        ManualClock clock = new();
        FakeAgent agent = Switch(clock);
        List<TimeSpan> waits = [];
        SnmpReadOptions options = new() { Time = clock, Delay = (span, _) => { waits.Add(span); clock.Advance(span); return Task.CompletedTask; } };

        SnmpReport report = await SnmpTopology.ReadAsync(new SnmpSession(agent, "public"), "192.168.1.1", null, options);

        Assert.True(report.Ok);
        Assert.Equal("sw-core", report.Name);
        Assert.Equal("DuckSwitch 24", report.Description);
        Assert.Equal("Rack 1", report.Location);
        Assert.Equal("1.3.6.1.4.1.99999.1", report.ObjectId);
        Assert.Equal(TimeSpan.FromMilliseconds(1_234_560), report.Uptime);
        Assert.Equal(SnmpPdu.Version2c, report.Version);

        // le interfacce: nome corto, velocita' da ifHighSpeed, stato
        Assert.Equal(["Gi1/0/1", "Gi1/0/2", "Gi1/0/3", "Te1/1/1", "Vlan1"], report.Interfaces.Select(one => one.Name));
        SnmpInterface first = report.Interfaces[0];
        Assert.Equal("GigabitEthernet1/0/1", first.Description);
        Assert.Equal("Telefono reception", first.Alias);
        Assert.Equal(1000, first.SpeedMbps);
        Assert.Equal(6, first.Type);
        Assert.True(first.IsUp);
        Assert.False(report.Interfaces[2].IsUp);
        Assert.Equal(10000, report.Interfaces[3].SpeedMbps);
        Assert.Equal("00:11:22:00:00:01", first.Mac);

        // il traffico: un secondo campione dopo 5 secondi
        Assert.Equal([TimeSpan.FromSeconds(5)], waits);
        Assert.Equal(5, report.RateSeconds, 3);
        Assert.Equal(1_000_000, first.InBps!.Value, 0);
        Assert.Equal(10_000_000, first.OutBps!.Value, 0);
        Assert.Equal(100_000_000, report.Interfaces[3].InBps!.Value, 0);
        Assert.Equal(20_000_000, report.Interfaces[3].OutBps!.Value, 0);
        Assert.Equal(0, report.Interfaces[2].InBps);

        // lo stato delle porte: accesa o spenta da chi gestisce lo switch, da quando, il duplex
        Assert.Equal([1, 1, 2, 1, 1], report.Interfaces.Select(one => one.Admin));
        Assert.True(report.Interfaces[2].IsDisabled);
        Assert.False(first.IsDisabled);
        Assert.Equal(TimeSpan.FromMilliseconds(234_560), first.Since);
        Assert.Equal(report.Uptime, report.Interfaces[1].Since);
        Assert.Equal(["full", "half", "", "full", ""], report.Interfaces.Select(one => one.Duplex));

        // gli errori: quelli vecchi (7 sulla 1) non crescono; sulla 2, 10 nuovi nei 5 secondi del traffico
        Assert.Equal((7UL, 0UL, 0UL, 0UL), (first.InErrors!.Value, first.NewInErrors!.Value, first.OutErrors!.Value, first.NewOutErrors!.Value));
        Assert.Equal((10UL, 0UL), (report.Interfaces[1].NewInErrors!.Value, report.Interfaces[1].NewOutErrors!.Value));
        Assert.Equal(5, report.ErrorSeconds, 3);

        // LLDP: la porta locale si trova per nome (i numeri LLDP non sono gli ifIndex)
        SnmpNeighbor floor = Assert.Single(report.Neighbors, one => one.Name == "sw-floor1");
        Assert.Equal(("lldp", 4, "Te1/1/1", "Te1/0/48", "192.168.1.2", "00:aa:bb:cc:dd:01"), (floor.Protocol, floor.IfIndex, floor.LocalPort, floor.Port, floor.Address, floor.Mac));
        Assert.Equal("Floor switch", floor.Description);

        // un Linux con lldpd: l'identificativo della porta e' il MAC, il nome sta nella descrizione
        SnmpNeighbor nas = Assert.Single(report.Neighbors, one => one.Name == "nas");
        Assert.Equal((2, "Gi1/0/2", "eth0", "192.168.1.20"), (nas.IfIndex, nas.LocalPort, nas.Port, nas.Address));

        // CDP: un telefono Cisco, col MAC nel nome
        SnmpNeighbor phone = Assert.Single(report.Neighbors, one => one.Protocol == "cdp");
        Assert.Equal((1, "Gi1/0/1", "SEP001122334455", "00:11:22:33:44:55", "192.168.1.50", "Port 1", "Cisco IP Phone 7841"),
            (phone.IfIndex, phone.LocalPort, phone.Name, phone.Mac, phone.Address, phone.Port, phone.Description));

        // le tabelle MAC: niente multicast, niente MAC dello switch, niente porta 0
        Assert.Equal(
            ["00:11:22:33:44:55@1", "00:aa:bb:cc:dd:01@4", "00:aa:bb:cc:dd:02@2", "00:aa:bb:cc:dd:03@1", "00:aa:bb:cc:dd:10@4"],
            report.Macs.Select(one => $"{one.Mac}@{one.IfIndex}").Order(StringComparer.Ordinal));
        Assert.All(report.Macs, one => Assert.Equal(1, one.Vlan));

        // ARP
        Assert.Equal(["192.168.1.20=00:aa:bb:cc:dd:02", "192.168.1.30=00:aa:bb:cc:dd:03"], report.Arp.Select(one => $"{one.Ip}={one.Mac}"));
    }

    [Fact]
    public async Task A_recent_reading_is_the_first_sample_of_the_next()
    {
        ManualClock clock = new();
        FakeAgent agent = Switch(clock);
        List<TimeSpan> waits = [];
        SnmpReadOptions options = new() { Time = clock, Delay = (span, _) => { waits.Add(span); clock.Advance(span); return Task.CompletedTask; } };
        SnmpReport before = await SnmpTopology.ReadAsync(new SnmpSession(agent, "public"), "192.168.1.1", null, options);
        waits.Clear();

        clock.Advance(TimeSpan.FromMinutes(2));
        agent.Uptime += 12_000;
        SnmpReport after = await SnmpTopology.ReadAsync(new SnmpSession(agent, "public"), "192.168.1.1", before, options);

        Assert.Empty(waits);
        Assert.Equal(120, after.RateSeconds, 3);
        Assert.Equal(1_000_000, after.Interfaces[0].InBps!.Value, 0);
        Assert.Equal(20_000_000, after.Interfaces[3].OutBps!.Value, 0);

        // gli errori nuovi nella stessa finestra: due minuti
        Assert.Equal(240UL, after.Interfaces[1].NewInErrors);
        Assert.Equal(120, after.ErrorSeconds, 3);
    }

    [Theory]
    [InlineData(10UL, 15UL, 5UL)]
    [InlineData(10UL, 10UL, 0UL)]
    [InlineData(15UL, 10UL, null)]
    [InlineData(null, 10UL, null)]
    [InlineData(10UL, null, null)]
    public void New_errors_count_only_when_the_counter_grows(ulong? before, ulong? after, ulong? expected) =>
        Assert.Equal(expected, SnmpTopology.Grown(before, after));

    [Fact]
    public void A_port_state_lasts_from_its_last_change()
    {
        TimeSpan up = TimeSpan.FromSeconds(1000);

        Assert.Equal(TimeSpan.FromSeconds(400), SnmpTopology.SinceOf(up, 60_000));
        // zero: da prima che l'agente partisse, quindi almeno da tutto il tempo acceso
        Assert.Equal(up, SnmpTopology.SinceOf(up, 0));
        // dopo il tempo acceso: sysUpTime ha fatto il giro dei 497 giorni, non si sa
        Assert.Null(SnmpTopology.SinceOf(up, 200_000));
        Assert.Null(SnmpTopology.SinceOf(null, 100));
        Assert.Null(SnmpTopology.SinceOf(up, null));
    }

    [Fact]
    public void Api_readings_count_new_errors_from_the_reading_before()
    {
        DateTimeOffset at = new(2026, 12, 13, 9, 0, 0, TimeSpan.Zero);
        TimeSpan reuse = TimeSpan.FromMinutes(5);
        SnmpInterface port = new(1, "Port 1", "RJ45", string.Empty, 6, 1000, string.Empty, 1, 0, 0, true) { InErrors = 10, OutErrors = 2 };
        SnmpReport before = new("192.168.1.2") { TakenAt = at, Uptime = TimeSpan.FromHours(1), Interfaces = [port] };
        SnmpReport now = before with { TakenAt = at.AddMinutes(2), Uptime = TimeSpan.FromMinutes(62), Interfaces = [port with { InErrors = 25 }] };

        SnmpReport counted = SnmpTopology.WithNewErrors(now, before, reuse);
        Assert.Equal((15UL, 0UL), (counted.Interfaces[0].NewInErrors!.Value, counted.Interfaces[0].NewOutErrors!.Value));
        Assert.Equal(120, counted.ErrorSeconds, 3);

        // troppo vecchia, apparato riavviato, un altro indirizzo: niente conto
        Assert.Null(SnmpTopology.WithNewErrors(now with { TakenAt = at.AddMinutes(10) }, before, reuse).Interfaces[0].NewInErrors);
        Assert.Null(SnmpTopology.WithNewErrors(now with { Uptime = TimeSpan.FromMinutes(1) }, before, reuse).Interfaces[0].NewInErrors);
        Assert.Null(SnmpTopology.WithNewErrors(now, before with { Address = "192.168.1.3" }, reuse).Interfaces[0].NewInErrors);
        Assert.Equal(0, SnmpTopology.WithNewErrors(now, null, reuse).ErrorSeconds);

        // contatori azzerati: quello tornato indietro non ha un numero
        SnmpReport cleared = SnmpTopology.WithNewErrors(now with { Interfaces = [port with { InErrors = 3 }] }, before, reuse);
        Assert.Null(cleared.Interfaces[0].NewInErrors);
        Assert.Equal(0UL, cleared.Interfaces[0].NewOutErrors);
    }

    [Fact]
    public async Task After_a_reboot_or_a_long_pause_the_traffic_needs_a_new_second_sample()
    {
        ManualClock clock = new();
        FakeAgent agent = Switch(clock);
        List<TimeSpan> waits = [];
        SnmpReadOptions options = new() { Time = clock, Delay = (span, _) => { waits.Add(span); clock.Advance(span); return Task.CompletedTask; } };
        SnmpReport before = await SnmpTopology.ReadAsync(new SnmpSession(agent, "public"), "192.168.1.1", null, options);

        // riavviato: il tempo acceso e' piu' corto di prima
        waits.Clear();
        clock.Advance(TimeSpan.FromMinutes(1));
        agent.Uptime = 500;
        SnmpReport rebooted = await SnmpTopology.ReadAsync(new SnmpSession(agent, "public"), "192.168.1.1", before, options);
        Assert.Single(waits);
        Assert.Equal(5, rebooted.RateSeconds, 3);

        // troppo vecchia: piu' di dodici minuti (la mappa rilegge ogni dieci)
        waits.Clear();
        clock.Advance(TimeSpan.FromMinutes(15));
        agent.Uptime += 60_000;
        SnmpReport late = await SnmpTopology.ReadAsync(new SnmpSession(agent, "public"), "192.168.1.1", rebooted, options);
        Assert.Single(waits);
        Assert.Equal(1_000_000, late.Interfaces[0].InBps!.Value, 0);
    }

    [Fact]
    public async Task Without_ifxtable_the_32_bit_counters_are_used_and_names_come_from_ifdescr()
    {
        ManualClock clock = new();
        FakeAgent agent = new();
        agent.Text("1.3.6.1.2.1.1.1.0", "Old switch");
        agent.Text("1.3.6.1.2.1.1.5.0", "old");
        agent.Text("1.3.6.1.2.1.2.2.1.2.1", "port 1");
        agent.Int("1.3.6.1.2.1.2.2.1.3.1", 6);
        agent.Gauge("1.3.6.1.2.1.2.2.1.5.1", 100_000_000);
        agent.Int("1.3.6.1.2.1.2.2.1.8.1", 1);
        agent.Counter32("1.3.6.1.2.1.2.2.1.10.1", () => (uint)((3_394_000_000UL + (ulong)(clock.Seconds * 250_000)) & 0xFFFFFFFF));
        agent.Counter32("1.3.6.1.2.1.2.2.1.16.1", () => (uint)(clock.Seconds * 125_000));
        SnmpReadOptions options = new() { Time = clock, Delay = (span, _) => { clock.Advance(span); return Task.CompletedTask; } };

        SnmpReport report = await SnmpTopology.ReadAsync(new SnmpSession(agent, "public"), "10.0.0.2", null, options);

        SnmpInterface port = Assert.Single(report.Interfaces);
        Assert.Equal("port 1", port.Name);
        Assert.Equal(100, port.SpeedMbps);
        Assert.False(port.Wide);
        // il contatore d'ingresso fa il giro dei 32 bit durante i cinque secondi
        Assert.Equal(2_000_000, port.InBps!.Value, 0);
        Assert.Equal(1_000_000, port.OutBps!.Value, 0);
    }

    [Theory]
    [InlineData(100UL, 600UL, true, 5.0, 0L, 800.0)]
    [InlineData(4294967000UL, 704UL, false, 1.0, 0L, 8000.0)]
    [InlineData(5000UL, 100UL, true, 5.0, 0L, null)]
    [InlineData(0UL, 1_000_000_000UL, true, 5.0, 10L, null)]
    [InlineData(0UL, 6_250_000UL, true, 5.0, 10L, 10_000_000.0)]
    [InlineData(0UL, 10UL, true, 0.2, 0L, null)]
    public void Rates_handle_wraps_resets_jumps_and_tiny_windows(ulong before, ulong after, bool wide, double seconds, long speed, double? expected)
    {
        Assert.Equal(expected, SnmpTopology.Rate(before, after, wide, seconds, speed));
    }

    // ------------------------------------------------------------------ velocita' delle porte

    [Fact]
    public async Task A_gigabit_port_at_100_says_what_it_can_do_and_what_the_other_end_offers()
    {
        ManualClock clock = new();
        FakeAgent agent = Switch(clock);
        // la Gi1/0/2 (il NAS) va a 100 Mbit/s
        agent.Gauge("1.3.6.1.2.1.2.2.1.5.2", 100_000_000);
        agent.Gauge("1.3.6.1.2.1.31.1.1.1.15.2", 100);
        // MAU-MIB: la porta sa fare 10, 100 e 1000; il telefono sulla Gi1/0/1 offre solo 10 e 100, il
        // NAS sulla Gi1/0/2 anche 1000 (il guaio e' il cavo); sulla Gi1/0/3 la negoziazione e' spenta
        byte[] upToGigabit = [0x6C, 0x03];
        byte[] upTo100 = [0x6C, 0x00];
        foreach ((int index, int admin, byte[] received) in new[] { (1, 1, upTo100), (2, 1, upToGigabit), (3, 2, Array.Empty<byte>()) })
        {
            agent.Int($"1.3.6.1.2.1.26.5.1.1.1.{index}.1", admin);
            agent.Set($"1.3.6.1.2.1.26.5.1.1.9.{index}.1", () => new SnmpValue(SnmpValue.OctetString, upToGigabit));
            agent.Set($"1.3.6.1.2.1.26.5.1.1.10.{index}.1", () => new SnmpValue(SnmpValue.OctetString, upToGigabit));
            agent.Set($"1.3.6.1.2.1.26.5.1.1.11.{index}.1", () => new SnmpValue(SnmpValue.OctetString, received));
        }

        SnmpReadOptions options = new() { Time = clock, Delay = (span, _) => { clock.Advance(span); return Task.CompletedTask; } };
        SnmpReport report = await SnmpTopology.ReadAsync(new SnmpSession(agent, "public"), "192.168.1.1", null, options);

        // per porta: velocita', massimo (dal nome e da MAU-MIB; la Te1/1/1 solo dal nome), l'altro capo, il limite
        Assert.Equal(
            [("Gi1/0/1", 1000L, 1000L, 100L, 0L), ("Gi1/0/2", 100L, 1000L, 1000L, 0L), ("Gi1/0/3", 1000L, 1000L, 0L, 0L), ("Te1/1/1", 10_000L, 10_000L, 0L, 0L), ("Vlan1", 1000L, 0L, 0L, 0L)],
            report.Interfaces.Select(one => (one.Name, one.SpeedMbps, one.MaxSpeedMbps, one.PeerMaxSpeedMbps, one.LimitMbps)));
    }

    [Fact]
    public void A_port_with_fixed_speed_or_fewer_speeds_announced_has_a_limit()
    {
        SnmpInterface up = new(1, "Gi1/0/1", "GigabitEthernet1/0/1", string.Empty, 6, 100, string.Empty, 1, null, null, true) { MaxSpeedMbps = 1000 };

        // negoziazione spenta: la velocita' che ha e' quella fissata; l'altro capo non si sa
        Assert.Equal((1000L, 0L, 100L), Said(SnmpTopology.Negotiated(up, new SnmpTopology.Negotiation(1000, 1000, 1000, true))));
        // annuncia solo fino a 100 (chi gestisce lo switch ha tolto il Gigabit)
        Assert.Equal((1000L, 1000L, 100L), Said(SnmpTopology.Negotiated(up, new SnmpTopology.Negotiation(1000, 100, 1000, false))));
        // i bit di MAU-MIB non vanno oltre 1 Gbit/s: una porta da 10G che li annuncia tutti non e' limitata
        SnmpInterface ten = up with { Name = "Te1/1/1", SpeedMbps = 100, MaxSpeedMbps = 10_000 };
        Assert.Equal((10_000L, 1000L, 0L), Said(SnmpTopology.Negotiated(ten, new SnmpTopology.Negotiation(1000, 1000, 1000, false))));
        // giu': dell'altro capo non si sa niente
        Assert.Equal((1000L, 0L, 0L), Said(SnmpTopology.Negotiated(up with { Status = 2 }, new SnmpTopology.Negotiation(1000, 1000, 1000, false))));

        static (long, long, long) Said(SnmpInterface one) => (one.MaxSpeedMbps, one.PeerMaxSpeedMbps, one.LimitMbps);
    }

    [Theory]
    [InlineData(new byte[] { 0x6C, 0x03 }, 1000L)]
    [InlineData(new byte[] { 0x00, 0x08 }, 1000L)]
    [InlineData(new byte[] { 0x6C }, 100L)]
    [InlineData(new byte[] { 0x6C, 0x00 }, 100L)]
    [InlineData(new byte[] { 0x60 }, 10L)]
    [InlineData(new byte[] { 0x80, 0xF0 }, 0L)]
    [InlineData(new byte[0], 0L)]
    public void Negotiation_bits_give_the_fastest_speed(byte[] bits, long mbps)
    {
        Assert.Equal(mbps, SnmpTopology.FastestOf(bits));
    }

    [Theory]
    [InlineData("Gi1/0/1", "GigabitEthernet1/0/1", 1000L)]
    [InlineData("Te1/1/1", "", 10_000L)]
    [InlineData("Tw1/0/1", "", 2_500L)]
    [InlineData("Fa0/1", "FastEthernet0/1", 100L)]
    [InlineData("ge-0/0/1", "", 1000L)]
    [InlineData("xe-0/0/1", "", 10_000L)]
    [InlineData("gi1", "gigabitethernet1", 1000L)]
    [InlineData("", "gigabitEthernet 1/0/1 : copper", 1000L)]
    [InlineData("g1", "Unit: 1 Slot: 0 Port: 1 Gigabit - Level", 1000L)]
    [InlineData("Port 25", "Unit: 1 Slot: 0 Port: 25 10G - Level", 10_000L)]
    [InlineData("1", "10/100/1000BASE-T", 1000L)]
    [InlineData("1", "10/100 TX", 100L)]
    [InlineData("eth0", "eth0", 0L)]
    [InlineData("ether1", "ether1", 0L)]
    [InlineData("Port 1", "Port 1", 0L)]
    [InlineData("1/1/1", "1/1/1", 0L)]
    public void A_port_name_says_how_fast_the_port_can_go(string name, string description, long mbps)
    {
        Assert.Equal(mbps, SnmpPorts.MaxSpeedOf(name, description));
    }

    // ------------------------------------------------------------------ indirizzi

    [Theory]
    [InlineData("192.168.1.1", "192.168.1.1")]
    [InlineData("10.20.30.40", "10.20.30.40")]
    [InlineData("172.31.0.1", "172.31.0.1")]
    [InlineData("100.64.0.9", "100.64.0.9")]
    [InlineData("169.254.10.1", "169.254.10.1")]
    [InlineData("127.0.0.1", "127.0.0.1")]
    [InlineData("fe80::1", "fe80::1")]
    [InlineData("fd00::10", "fd00::10")]
    [InlineData("::ffff:10.0.0.1", "10.0.0.1")]
    [InlineData(" 192.168.0.5 ", "192.168.0.5")]
    [InlineData("8.8.8.8", null)]
    [InlineData("172.32.0.1", null)]
    [InlineData("100.128.0.1", null)]
    [InlineData("2001:db8::1", null)]
    [InlineData("10.1", null)]
    [InlineData("10", null)]
    [InlineData("", null)]
    [InlineData("nome con spazi", null)]
    [InlineData("http://192.168.1.1", null)]
    public async Task Snmp_goes_only_to_the_local_network(string host, string? expected)
    {
        IPAddress? address = await SnmpTarget.ResolveAsync(host);

        Assert.Equal(expected, address?.ToString());
    }

    [Fact]
    public async Task A_name_is_resolved_and_kept_only_when_it_stays_local()
    {
        IPAddress? address = await SnmpTarget.ResolveAsync("localhost");

        Assert.NotNull(address);
        Assert.True(IPAddress.IsLoopback(address));
    }

    // ------------------------------------------------------------------ UDP vero

    [Fact]
    public async Task The_udp_transport_talks_to_an_agent_on_a_real_socket()
    {
        ManualClock clock = new();
        FakeAgent agent = Switch(clock);
        using UdpClient server = new(new IPEndPoint(IPAddress.Loopback, 0));
        IPEndPoint endpoint = (IPEndPoint)server.Client.LocalEndPoint!;
        using CancellationTokenSource stop = new(TimeSpan.FromSeconds(30));
        Task loop = Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                UdpReceiveResult got = await server.ReceiveAsync(stop.Token);
                if (agent.Answer(got.Buffer) is { } answer)
                {
                    await server.SendAsync(answer, got.RemoteEndPoint, stop.Token);
                }
            }
        });

        SnmpReadOptions options = new() { Time = clock, Delay = (span, _) => { clock.Advance(span); return Task.CompletedTask; } };
        SnmpReport report = await SnmpTopology.ReadAsync(new SnmpSession(new UdpSnmpTransport(endpoint, TimeSpan.FromSeconds(2)), "public"), "127.0.0.1", null, options, stop.Token);

        // e chi non risponde: il tempo scade, niente eccezioni
        using UdpClient silent = new(new IPEndPoint(IPAddress.Loopback, 0));
        byte[]? none = await new UdpSnmpTransport((IPEndPoint)silent.Client.LocalEndPoint!, TimeSpan.FromMilliseconds(200)).AskAsync([0x30, 0x00], CancellationToken.None);

        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => loop);

        Assert.True(report.Ok);
        Assert.Equal("sw-core", report.Name);
        Assert.Equal(5, report.Interfaces.Count);
        Assert.Equal(3, report.Neighbors.Count);
        Assert.Null(none);
    }

    private static FakeAgent Switch(ManualClock clock) => SnmpFakes.Switch(clock);
}
