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

        // troppo vecchia: piu' di cinque minuti
        waits.Clear();
        clock.Advance(TimeSpan.FromMinutes(10));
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

    // ------------------------------------------------------------------ lo switch finto

    /// <summary>
    /// Uno switch a 24 porte con quattro interfacce in uso, una VLAN, un vicino LLDP che e' uno
    /// switch (Te1/1/1), un NAS con lldpd (Gi1/0/2), un telefono Cisco in CDP (Gi1/0/1) con un PC
    /// dietro, e i contatori che crescono col tempo dell'orologio finto.
    /// </summary>
    private static FakeAgent Switch(ManualClock clock)
    {
        FakeAgent agent = new();
        agent.Text("1.3.6.1.2.1.1.1.0", "DuckSwitch 24");
        agent.Set("1.3.6.1.2.1.1.2.0", () => new SnmpValue(SnmpValue.ObjectId, Ber.Oid(SnmpPdu.Oid("1.3.6.1.4.1.99999.1"))));
        agent.Set("1.3.6.1.2.1.1.3.0", () => new SnmpValue(SnmpValue.TimeTicks, Ber.Unsigned(agent.Uptime)));
        agent.Text("1.3.6.1.2.1.1.5.0", "sw-core");
        agent.Text("1.3.6.1.2.1.1.6.0", "Rack 1");

        (int Index, string Descr, string Name, int Type, long Mbps, string Mac, int Status, double In, double Out)[] ports =
        [
            (1, "GigabitEthernet1/0/1", "Gi1/0/1", 6, 1000, "001122000001", 1, 125_000, 1_250_000),
            (2, "GigabitEthernet1/0/2", "Gi1/0/2", 6, 1000, "001122000002", 1, 50_000, 60_000),
            (3, "GigabitEthernet1/0/3", "Gi1/0/3", 6, 1000, "001122000003", 2, 0, 0),
            (4, "TenGigabitEthernet1/1/1", "Te1/1/1", 6, 10000, "001122000004", 1, 12_500_000, 2_500_000),
            (100, "Vlan1", "Vlan1", 53, 1000, "001122000064", 1, 1_000, 1_000)
        ];
        foreach ((int index, string descr, string name, int type, long mbps, string mac, int status, double inRate, double outRate) in ports)
        {
            agent.Text($"1.3.6.1.2.1.2.2.1.2.{index}", descr);
            agent.Int($"1.3.6.1.2.1.2.2.1.3.{index}", type);
            agent.Gauge($"1.3.6.1.2.1.2.2.1.5.{index}", (uint)Math.Min(mbps * 1_000_000, uint.MaxValue));
            agent.Set($"1.3.6.1.2.1.2.2.1.6.{index}", () => new SnmpValue(SnmpValue.OctetString, Convert.FromHexString(mac)));
            agent.Int($"1.3.6.1.2.1.2.2.1.8.{index}", status);
            agent.Text($"1.3.6.1.2.1.31.1.1.1.1.{index}", name);
            agent.Counter64($"1.3.6.1.2.1.31.1.1.1.6.{index}", () => 5_000_000_000UL + (ulong)(clock.Seconds * inRate));
            agent.Counter64($"1.3.6.1.2.1.31.1.1.1.10.{index}", () => 7_000_000_000UL + (ulong)(clock.Seconds * outRate));
            agent.Gauge($"1.3.6.1.2.1.31.1.1.1.15.{index}", (uint)mbps);
            agent.Text($"1.3.6.1.2.1.31.1.1.1.18.{index}", index == 1 ? "Telefono reception" : string.Empty);
        }

        // LLDP: le porte locali hanno numeri suoi (101-104), i nomi dicono quali interfacce sono
        foreach ((int number, string id, string desc) in new[] { (101, "Gi1/0/1", "GigabitEthernet1/0/1"), (102, "Gi1/0/2", "GigabitEthernet1/0/2"), (104, "Te1/1/1", "TenGigabitEthernet1/1/1") })
        {
            agent.Text($"1.0.8802.1.1.2.1.3.7.1.3.{number}", id);
            agent.Text($"1.0.8802.1.1.2.1.3.7.1.4.{number}", desc);
        }

        // un vicino sulla 104 (Te1/1/1): uno switch col MAC come chassis e il nome della porta
        const string Floor = "0.104.1";
        agent.Int($"1.0.8802.1.1.2.1.4.1.1.4.{Floor}", 4);
        agent.Set($"1.0.8802.1.1.2.1.4.1.1.5.{Floor}", () => new SnmpValue(SnmpValue.OctetString, Convert.FromHexString("00AABBCCDD01")));
        agent.Int($"1.0.8802.1.1.2.1.4.1.1.6.{Floor}", 5);
        agent.Text($"1.0.8802.1.1.2.1.4.1.1.7.{Floor}", "Te1/0/48");
        agent.Text($"1.0.8802.1.1.2.1.4.1.1.8.{Floor}", "TenGigabitEthernet1/0/48");
        agent.Text($"1.0.8802.1.1.2.1.4.1.1.9.{Floor}", "sw-floor1");
        agent.Text($"1.0.8802.1.1.2.1.4.1.1.10.{Floor}", "Floor switch");
        agent.Int($"1.0.8802.1.1.2.1.4.2.1.3.{Floor}.1.4.192.168.1.2", 2);

        // un NAS con lldpd sulla 102 (Gi1/0/2): la porta e' il MAC, il nome e' nella descrizione;
        // l'indirizzo di gestione senza la lunghezza nell'indice (alcuni apparati fanno cosi')
        const string Nas = "0.102.2";
        agent.Int($"1.0.8802.1.1.2.1.4.1.1.4.{Nas}", 4);
        agent.Set($"1.0.8802.1.1.2.1.4.1.1.5.{Nas}", () => new SnmpValue(SnmpValue.OctetString, Convert.FromHexString("00AABBCCDD02")));
        agent.Int($"1.0.8802.1.1.2.1.4.1.1.6.{Nas}", 3);
        agent.Set($"1.0.8802.1.1.2.1.4.1.1.7.{Nas}", () => new SnmpValue(SnmpValue.OctetString, Convert.FromHexString("00AABBCCDD02")));
        agent.Text($"1.0.8802.1.1.2.1.4.1.1.8.{Nas}", "eth0");
        agent.Text($"1.0.8802.1.1.2.1.4.1.1.9.{Nas}", "nas");
        agent.Text($"1.0.8802.1.1.2.1.4.1.1.10.{Nas}", "Debian GNU/Linux 13");
        agent.Int($"1.0.8802.1.1.2.1.4.2.1.3.{Nas}.1.192.168.1.20", 2);

        // CDP sulla Gi1/0/1: un telefono Cisco
        agent.Int("1.3.6.1.4.1.9.9.23.1.2.1.1.3.1.1", 1);
        agent.Set("1.3.6.1.4.1.9.9.23.1.2.1.1.4.1.1", () => new SnmpValue(SnmpValue.OctetString, [192, 168, 1, 50]));
        agent.Text("1.3.6.1.4.1.9.9.23.1.2.1.1.6.1.1", "SEP001122334455");
        agent.Text("1.3.6.1.4.1.9.9.23.1.2.1.1.7.1.1", "Port 1");
        agent.Text("1.3.6.1.4.1.9.9.23.1.2.1.1.8.1.1", "Cisco IP Phone 7841");

        // le porte del bridge e la tabella MAC per VLAN
        for (int port = 1; port <= 4; port++)
        {
            agent.Int($"1.3.6.1.2.1.17.1.4.1.2.{port}", port);
        }

        foreach ((string mac, int port) in new[]
        {
            ("001122334455", 1), ("00AABBCCDD03", 1), ("00AABBCCDD02", 2), ("00AABBCCDD01", 4), ("00AABBCCDD10", 4),
            ("001122000064", 0), ("01005E000001", 3), ("001122000001", 1)
        })
        {
            string arcs = string.Join('.', Convert.FromHexString(mac));
            agent.Int($"1.3.6.1.2.1.17.7.1.2.2.1.2.1.{arcs}", port);
        }

        // ARP
        agent.Set("1.3.6.1.2.1.4.22.1.2.100.192.168.1.20", () => new SnmpValue(SnmpValue.OctetString, Convert.FromHexString("00AABBCCDD02")));
        agent.Set("1.3.6.1.2.1.4.22.1.2.100.192.168.1.30", () => new SnmpValue(SnmpValue.OctetString, Convert.FromHexString("00AABBCCDD03")));
        agent.Set("1.3.6.1.2.1.4.22.1.2.100.192.168.1.99", () => new SnmpValue(SnmpValue.OctetString, Convert.FromHexString("000000000000")));
        return agent;
    }

    private sealed class ManualClock : TimeProvider
    {
        private long _ticks = TimeSpan.TicksPerHour;

        public double Seconds => (double)_ticks / TimeSpan.TicksPerSecond;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => _ticks;

        public override DateTimeOffset GetUtcNow() => new DateTimeOffset(2026, 12, 5, 9, 0, 0, TimeSpan.Zero).AddTicks(_ticks);

        public void Advance(TimeSpan span) => _ticks += span.Ticks;
    }

    // ------------------------------------------------------------------ l'agente finto

    private sealed record Decoded(int Version, string Community, byte Type, int Id, int NonRepeaters, int MaxRepetitions, List<uint[]> Oids);

    /// <summary>
    /// Un agente SNMP v1/v2c in memoria: Get, GetNext e GetBulk sul suo albero, tooBig oltre una
    /// certa dimensione, community, richieste perse, e (per le prove) uno che torna indietro.
    /// </summary>
    private sealed class FakeAgent : ISnmpTransport
    {
        private readonly SortedDictionary<uint[], Func<SnmpValue>> _tree = new(Comparer<uint[]>.Create((a, b) => SnmpPdu.Compare(a, b)));

        public string Community { get; init; } = "public";

        public bool OnlyV1 { get; init; }

        public bool Backwards { get; init; }

        public int MaxPacket { get; init; } = 60_000;

        public int Drop { get; set; }

        public int TooBig { get; private set; }

        public ulong Uptime { get; set; } = 123_456;

        public List<byte> Types { get; } = [];

        public void Set(string oid, Func<SnmpValue> value) => _tree[SnmpPdu.Oid(oid)] = value;

        public void Text(string oid, string text) => Set(oid, () => new SnmpValue(SnmpValue.OctetString, Encoding.UTF8.GetBytes(text)));

        public void Int(string oid, long value) => Set(oid, () => new SnmpValue(SnmpValue.Integer, Ber.Integer(value)));

        public void Gauge(string oid, uint value) => Set(oid, () => new SnmpValue(SnmpValue.Gauge32, Ber.Unsigned(value)));

        public void Counter32(string oid, Func<uint> value) => Set(oid, () => new SnmpValue(SnmpValue.Counter32, Ber.Unsigned(value())));

        public void Counter64(string oid, Func<ulong> value) => Set(oid, () => new SnmpValue(SnmpValue.Counter64, Ber.Unsigned(value())));

        public Task<byte[]?> AskAsync(byte[] request, CancellationToken cancellationToken) => Task.FromResult(Answer(request));

        public byte[]? Answer(byte[] request)
        {
            if (Drop > 0)
            {
                Drop--;
                return null;
            }

            Decoded asked = Ber.DecodeRequest(request);
            if (asked.Community != Community || (OnlyV1 && asked.Version != SnmpPdu.Version1))
            {
                return null;
            }

            Types.Add(asked.Type);
            bool v1 = asked.Version == SnmpPdu.Version1;
            List<(uint[] Oid, SnmpValue Value)> bindings = [];
            int error = 0;
            int errorIndex = 0;

            if (asked.Type == SnmpPdu.Get)
            {
                foreach (uint[] oid in asked.Oids)
                {
                    bool found = _tree.TryGetValue(oid, out Func<SnmpValue>? value);
                    if (!found && v1)
                    {
                        error = SnmpPdu.NoSuchName;
                        errorIndex = bindings.Count + 1;
                    }

                    bindings.Add((oid, found ? value!() : new SnmpValue(SnmpValue.NoSuchObject, [])));
                }
            }
            else
            {
                int rounds = asked.Type == SnmpPdu.GetBulk ? Math.Max(1, asked.MaxRepetitions) : 1;
                List<uint[]> cursors = [.. asked.Oids];
                for (int round = 0; round < rounds; round++)
                {
                    for (int i = 0; i < cursors.Count; i++)
                    {
                        KeyValuePair<uint[], Func<SnmpValue>>? next = Next(cursors[i]);
                        if (next is null)
                        {
                            if (v1)
                            {
                                error = SnmpPdu.NoSuchName;
                                errorIndex = i + 1;
                                bindings.Add((cursors[i], new SnmpValue(SnmpValue.Null, [])));
                                continue;
                            }

                            bindings.Add((cursors[i], new SnmpValue(SnmpValue.EndOfMibView, [])));
                            continue;
                        }

                        // l'agente guasto risponde con l'OID di partenza invece del successivo
                        uint[] at = Backwards && round > 0 ? asked.Oids[i] : next.Value.Key;
                        bindings.Add((at, next.Value.Value()));
                        cursors[i] = next.Value.Key;
                    }
                }
            }

            if (v1 && error != 0)
            {
                bindings = [.. asked.Oids.Select(oid => (oid, new SnmpValue(SnmpValue.Null, [])))];
            }

            byte[] response = Ber.Response(asked.Version, asked.Community, asked.Id, error, errorIndex, bindings);
            if (response.Length > MaxPacket)
            {
                TooBig++;
                return Ber.Response(asked.Version, asked.Community, asked.Id, SnmpPdu.TooBig, 0, []);
            }

            return response;
        }

        private KeyValuePair<uint[], Func<SnmpValue>>? Next(uint[] after)
        {
            foreach (KeyValuePair<uint[], Func<SnmpValue>> pair in _tree)
            {
                if (SnmpPdu.Compare(pair.Key, after) > 0)
                {
                    return pair;
                }
            }

            return null;
        }
    }

    /// <summary>Un codificatore e lettore BER minimo, scritto a parte da quello dell'app.</summary>
    private static class Ber
    {
        public static byte[] Tlv(byte tag, params byte[][] parts)
        {
            byte[] content = [.. parts.SelectMany(part => part)];
            List<byte> output = [tag];
            if (content.Length < 128)
            {
                output.Add((byte)content.Length);
            }
            else if (content.Length < 256)
            {
                output.AddRange([0x81, (byte)content.Length]);
            }
            else
            {
                output.AddRange([0x82, (byte)(content.Length >> 8), (byte)content.Length]);
            }

            output.AddRange(content);
            return [.. output];
        }

        public static byte[] Integer(long value)
        {
            byte[] big = BitConverter.GetBytes(value);
            Array.Reverse(big);
            int skip = 0;
            while (skip < 7 && ((big[skip] == 0x00 && (big[skip + 1] & 0x80) == 0) || (big[skip] == 0xFF && (big[skip + 1] & 0x80) != 0)))
            {
                skip++;
            }

            return big[skip..];
        }

        public static byte[] Unsigned(ulong value)
        {
            byte[] big = BitConverter.GetBytes(value);
            Array.Reverse(big);
            int skip = 0;
            while (skip < 7 && big[skip] == 0)
            {
                skip++;
            }

            byte[] trimmed = big[skip..];
            return (trimmed[0] & 0x80) != 0 ? [0x00, .. trimmed] : trimmed;
        }

        public static byte[] Oid(uint[] arcs)
        {
            List<byte> output = [];
            foreach (uint arc in new[] { (arcs[0] * 40) + arcs[1] }.Concat(arcs.Skip(2)))
            {
                Stack<byte> groups = new();
                uint rest = arc;
                groups.Push((byte)(rest & 0x7F));
                while ((rest >>= 7) > 0)
                {
                    groups.Push((byte)(0x80 | (rest & 0x7F)));
                }

                output.AddRange(groups);
            }

            return [.. output];
        }

        public static byte[] Response(int version, string community, int id, int error, int errorIndex, List<(uint[] Oid, SnmpValue Value)> bindings) =>
            Tlv(0x30,
                Tlv(0x02, Integer(version)),
                Tlv(0x04, Encoding.UTF8.GetBytes(community)),
                Tlv(0xA2,
                    Tlv(0x02, Integer(id)),
                    Tlv(0x02, Integer(error)),
                    Tlv(0x02, Integer(errorIndex)),
                    Tlv(0x30, [.. bindings.Select(binding => Tlv(0x30, Tlv(0x06, Oid(binding.Oid)), Tlv(binding.Value.Type, binding.Value.Raw)))])));

        public static Decoded DecodeRequest(byte[] data)
        {
            int at = 0;
            (byte _, byte[] message) = Read(data, ref at);
            int m = 0;
            (_, byte[] version) = Read(message, ref m);
            (_, byte[] community) = Read(message, ref m);
            (byte type, byte[] pdu) = Read(message, ref m);
            int p = 0;
            (_, byte[] id) = Read(pdu, ref p);
            (_, byte[] first) = Read(pdu, ref p);
            (_, byte[] second) = Read(pdu, ref p);
            (_, byte[] list) = Read(pdu, ref p);
            List<uint[]> oids = [];
            int l = 0;
            while (l < list.Length)
            {
                (_, byte[] pair) = Read(list, ref l);
                int q = 0;
                (_, byte[] name) = Read(pair, ref q);
                oids.Add(SnmpPdu.DecodeOid(name));
            }

            return new Decoded((int)Number(version), Encoding.UTF8.GetString(community), type, (int)Number(id), (int)Number(first), (int)Number(second), oids);
        }

        private static (byte Tag, byte[] Content) Read(byte[] data, ref int at)
        {
            byte tag = data[at++];
            int length = data[at++];
            if (length >= 0x80)
            {
                int count = length & 0x7F;
                length = 0;
                for (int i = 0; i < count; i++)
                {
                    length = (length << 8) | data[at++];
                }
            }

            byte[] content = data[at..(at + length)];
            at += length;
            return (tag, content);
        }

        private static long Number(byte[] raw)
        {
            long value = (raw[0] & 0x80) != 0 ? -1 : 0;
            foreach (byte b in raw)
            {
                value = (value << 8) | b;
            }

            return value;
        }
    }
}
