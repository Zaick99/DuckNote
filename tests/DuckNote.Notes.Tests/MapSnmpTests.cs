using System.Net;
using System.Text.Json;
using DuckNote.App.Scanning;
using DuckNote.Scan;
using DuckNote.Scan.Snmp;

namespace DuckNote.Notes.Tests;

/// <summary>
/// Le letture SNMP della mappa dal lato dell'app: cosa arriva alla pagina (mai la community, i
/// MAC raggruppati per interfaccia) e il lettore (solo rete locale, una lettura per apparato).
/// </summary>
public class MapSnmpTests
{
    [Fact]
    public void The_page_gets_interfaces_neighbours_macs_by_interface_and_arp()
    {
        SnmpReport report = new("192.168.1.1")
        {
            TakenAt = new DateTimeOffset(2026, 12, 5, 9, 30, 0, TimeSpan.Zero),
            Name = "sw-core",
            Uptime = TimeSpan.FromSeconds(3600.7),
            RateSeconds = 4.98,
            Interfaces =
            [
                new SnmpInterface(1, "Gi1/0/1", "GigabitEthernet1/0/1", "Reception", 6, 1000, "00:11:22:00:00:01", 1, 10, 20, true)
                {
                    InBps = 1_000_000.4,
                    Admin = 1,
                    Since = TimeSpan.FromSeconds(90.6),
                    InErrors = 5_000_000_000,
                    OutErrors = 0,
                    NewInErrors = 12,
                    NewOutErrors = 0,
                    Duplex = "half",
                    MaxSpeedMbps = 1000,
                    PeerMaxSpeedMbps = 100,
                    LimitMbps = 0
                },
                new SnmpInterface(3, "Gi1/0/3", "GigabitEthernet1/0/3", string.Empty, 6, 1000, string.Empty, 2, null, null, true) { Admin = 2 }
            ],
            ErrorSeconds = 119.6,
            Neighbors = [new SnmpNeighbor(1, "Gi1/0/1", "lldp", "nas", "00:aa:bb:cc:dd:02", "192.168.1.20", "eth0", "Debian")],
            Macs = [new SnmpMacEntry("00:aa:bb:cc:dd:02", 1, 1), new SnmpMacEntry("00:aa:bb:cc:dd:02", 1, 20), new SnmpMacEntry("00:aa:bb:cc:dd:10", 4, 1)],
            Arp = [new SnmpArpEntry("192.168.1.20", "00:aa:bb:cc:dd:02", 100)]
        };

        using JsonDocument json = JsonDocument.Parse(JsonSerializer.Serialize(MapFeed.Snmp("sw-core.local", report)));
        JsonElement feed = json.RootElement;

        Assert.True(feed.GetProperty("ok").GetBoolean());
        Assert.Equal(string.Empty, feed.GetProperty("error").GetString());
        Assert.Equal("sw-core", feed.GetProperty("name").GetString());
        Assert.Equal(3600, feed.GetProperty("uptime").GetInt64());
        Assert.Equal(5, feed.GetProperty("window").GetDouble());
        Assert.Equal("v2c", feed.GetProperty("version").GetString());

        JsonElement first = feed.GetProperty("interfaces")[0];
        Assert.Equal(("Gi1/0/1", "Reception", 1000, true), (first.GetProperty("name").GetString(), first.GetProperty("alias").GetString(), first.GetProperty("speed").GetInt64(), first.GetProperty("up").GetBoolean()));
        Assert.Equal(1_000_000, first.GetProperty("inBps").GetDouble());
        Assert.Equal(JsonValueKind.Null, first.GetProperty("outBps").ValueKind);
        Assert.False(feed.GetProperty("interfaces")[1].GetProperty("up").GetBoolean());

        // lo stato della porta: com'e', se e' spenta da chi gestisce l'apparato, da quando, gli errori, il duplex
        Assert.Equal((1, 1, 90L, "half"), (first.GetProperty("status").GetInt32(), first.GetProperty("admin").GetInt32(), first.GetProperty("since").GetInt64(), first.GetProperty("duplex").GetString()));
        Assert.Equal((5_000_000_000UL, 0UL, 12UL, 0UL),
            (first.GetProperty("inErrors").GetUInt64(), first.GetProperty("outErrors").GetUInt64(), first.GetProperty("newInErrors").GetUInt64(), first.GetProperty("newOutErrors").GetUInt64()));
        Assert.Equal(120, feed.GetProperty("errorWindow").GetDouble());
        JsonElement off = feed.GetProperty("interfaces")[1];
        Assert.Equal((2, 2, ""), (off.GetProperty("status").GetInt32(), off.GetProperty("admin").GetInt32(), off.GetProperty("duplex").GetString()));
        Assert.True(new[] { "since", "inErrors", "outErrors", "newInErrors", "newOutErrors" }.All(name => off.GetProperty(name).ValueKind == JsonValueKind.Null));

        // quanto regge la porta, quanto offre l'altro capo, a quanto e' fissata (0: non si sa)
        Assert.Equal((1000L, 100L, 0L), (first.GetProperty("maxSpeed").GetInt64(), first.GetProperty("peerMax").GetInt64(), first.GetProperty("limit").GetInt64()));
        Assert.Equal((0L, 0L, 0L), (off.GetProperty("maxSpeed").GetInt64(), off.GetProperty("peerMax").GetInt64(), off.GetProperty("limit").GetInt64()));

        JsonElement neighbour = feed.GetProperty("neighbors")[0];
        Assert.Equal(("nas", "eth0", "Gi1/0/1", "192.168.1.20"), (neighbour.GetProperty("name").GetString(), neighbour.GetProperty("remotePort").GetString(), neighbour.GetProperty("port").GetString(), neighbour.GetProperty("address").GetString()));

        // lo stesso MAC su due VLAN della stessa interfaccia conta una volta
        Assert.Equal(["00:aa:bb:cc:dd:02"], feed.GetProperty("macs").GetProperty("1").EnumerateArray().Select(mac => mac.GetString()));
        Assert.Equal(["00:aa:bb:cc:dd:10"], feed.GetProperty("macs").GetProperty("4").EnumerateArray().Select(mac => mac.GetString()));
        Assert.Equal("00:aa:bb:cc:dd:02", feed.GetProperty("arp").GetProperty("192.168.1.20").GetString());
    }

    [Fact]
    public void The_page_gets_health_port_diagnostics_and_the_smart_data_of_the_disks()
    {
        SnmpReport report = new("192.168.1.2")
        {
            Rebooted = true,
            Interfaces =
            [
                new SnmpInterface(1, "Gi1/0/1", "GigabitEthernet1/0/1", string.Empty, 6, 1000, string.Empty, 1, 10, 20, true)
                {
                    InDiscards = 40,
                    OutDiscards = 2,
                    NewInDiscards = 30,
                    NewOutDiscards = 0,
                    Flapped = true,
                    Poe = "fault",
                    PoeWatts = 0,
                    Stp = "blocking"
                }
            ],
            Health = new SnmpHealth
            {
                Cpu = 91,
                Memory = 40,
                MemoryBytes = 1_073_741_824,
                Sensors = [new SnmpSensor("temperature", "Inlet", 52, "°C", "warning") { High = 55 }, new SnmpSensor("fan", "Fan 2", null, string.Empty, "failed")],
                Poe = new SnmpPoe(370, 351.5, "on"),
                TopologyChanges = 15,
                NewTopologyChanges = 3,
                SinceTopologyChange = TimeSpan.FromSeconds(42.8)
            },
            Disks = [new SnmpDisk(2, "Disk 2", "ST4000VN008", "ok", "hdd", 4_000_000_000_000, 58) { Health = "failing", BadSectors = 12, NewBadSectors = 4, Retries = 3, NewRetries = 0, Role = "data" }]
        };

        using JsonDocument json = JsonDocument.Parse(JsonSerializer.Serialize(MapFeed.Snmp("sw", report)));
        JsonElement feed = json.RootElement;

        Assert.True(feed.GetProperty("rebooted").GetBoolean());
        JsonElement port = feed.GetProperty("interfaces")[0];
        Assert.Equal((40UL, 30UL, 0UL), (port.GetProperty("inDiscards").GetUInt64(), port.GetProperty("newInDiscards").GetUInt64(), port.GetProperty("newOutDiscards").GetUInt64()));
        Assert.Equal((true, "fault", 0.0, "blocking"), (port.GetProperty("flapped").GetBoolean(), port.GetProperty("poe").GetString(), port.GetProperty("poeWatts").GetDouble(), port.GetProperty("stp").GetString()));

        JsonElement health = feed.GetProperty("health");
        Assert.Equal((91, 40, 1_073_741_824L), (health.GetProperty("cpu").GetInt32(), health.GetProperty("memory").GetInt32(), health.GetProperty("memoryBytes").GetInt64()));
        JsonElement inlet = health.GetProperty("sensors")[0];
        Assert.Equal(("temperature", "Inlet", 52.0, "°C", "warning", 55.0),
            (inlet.GetProperty("kind").GetString(), inlet.GetProperty("name").GetString(), inlet.GetProperty("value").GetDouble(), inlet.GetProperty("unit").GetString(), inlet.GetProperty("state").GetString(), inlet.GetProperty("high").GetDouble()));
        Assert.Equal(JsonValueKind.Null, health.GetProperty("sensors")[1].GetProperty("value").ValueKind);
        Assert.Equal((370.0, 351.5, "on"), (health.GetProperty("poe").GetProperty("budget").GetDouble(), health.GetProperty("poe").GetProperty("used").GetDouble(), health.GetProperty("poe").GetProperty("state").GetString()));
        Assert.Equal((15L, 3L, 42L), (health.GetProperty("topologyChanges").GetInt64(), health.GetProperty("newTopologyChanges").GetInt64(), health.GetProperty("sinceTopologyChange").GetInt64()));

        JsonElement disk = feed.GetProperty("disks")[0];
        Assert.Equal(("failing", 12L, 4L, 3L, 0L, "data"),
            (disk.GetProperty("health").GetString(), disk.GetProperty("badSectors").GetInt64(), disk.GetProperty("newBadSectors").GetInt64(), disk.GetProperty("retries").GetInt64(), disk.GetProperty("newRetries").GetInt64(), disk.GetProperty("role").GetString()));
        Assert.Equal(JsonValueKind.Null, disk.GetProperty("life").ValueKind);

        // senza salute: null, non un oggetto vuoto
        using JsonDocument bare = JsonDocument.Parse(JsonSerializer.Serialize(MapFeed.Snmp("sw", new SnmpReport("192.168.1.3"))));
        Assert.Equal(JsonValueKind.Null, bare.RootElement.GetProperty("health").ValueKind);
        Assert.False(bare.RootElement.GetProperty("rebooted").GetBoolean());
    }

    [Fact]
    public void The_page_gets_model_serial_ports_vlans_and_the_ups()
    {
        SnmpReport report = new("192.168.1.1")
        {
            Version = SnmpPdu.Version3,
            Vendor = "Ubiquiti",
            Model = "UDM-SE",
            Serial = "245A4C000001",
            Firmware = "4.0.6",
            Kind = "router",
            Capabilities = ["router"],
            Ports = [new SnmpPort(2, "rj45", 1, "1", "lan"), new SnmpPort(10, "rj45", 9, "WAN", "wan"), new SnmpPort(12, "sfp", 2, "SFP+ LAN", "lan")],
            PortsFrom = "catalog",
            Vlans = [new SnmpVlan(10, "Uffici")],
            PortVlans = [new SnmpPortVlan(5, 1, [10, 20])],
            Ups = new SnmpUps("Eaton", "5P 1550", "2.1", 1550, 100, 42, false, 23)
            {
                Battery = "ok",
                Replace = true,
                Source = "line",
                Celsius = 28,
                InputVolts = 229,
                OutputVolts = 230,
                Watts = 610,
                SecondsOnBattery = 0,
                Test = "pass",
                Alarms = ["Batteria da sostituire"],
            },
            Neighbors = [new SnmpNeighbor(5, "eth3", "lldp", "USW-24-PoE", string.Empty, "192.168.1.2", "Port 25", string.Empty)
            {
                Capabilities = ["bridge"],
                Vendor = "Ubiquiti",
                Model = "USW-24-PoE",
                Serial = "245A4C000002",
                Firmware = "7.0.50"
            }]
        };

        using JsonDocument json = JsonDocument.Parse(JsonSerializer.Serialize(MapFeed.Snmp("udm", report)));
        JsonElement feed = json.RootElement;

        Assert.Equal("v3", feed.GetProperty("version").GetString());
        Assert.Equal(("Ubiquiti", "UDM-SE", "245A4C000001", "4.0.6", "router", "catalog"),
            (feed.GetProperty("vendor").GetString(), feed.GetProperty("model").GetString(), feed.GetProperty("serial").GetString(),
             feed.GetProperty("firmware").GetString(), feed.GetProperty("kind").GetString(), feed.GetProperty("portsFrom").GetString()));
        Assert.Equal(["router"], feed.GetProperty("capabilities").EnumerateArray().Select(one => one.GetString()));

        JsonElement wan = feed.GetProperty("ports")[1];
        Assert.Equal((10, "rj45", 9, "WAN", "wan"), (wan.GetProperty("index").GetInt32(), wan.GetProperty("kind").GetString(), wan.GetProperty("number").GetInt32(), wan.GetProperty("label").GetString(), wan.GetProperty("role").GetString()));
        Assert.Equal("sfp", feed.GetProperty("ports")[2].GetProperty("kind").GetString());

        Assert.Equal((10, "Uffici"), (feed.GetProperty("vlans")[0].GetProperty("id").GetInt32(), feed.GetProperty("vlans")[0].GetProperty("name").GetString()));
        JsonElement trunk = feed.GetProperty("portVlans").GetProperty("5");
        Assert.Equal(1, trunk.GetProperty("untagged").GetInt32());
        Assert.Equal([10, 20], trunk.GetProperty("tagged").EnumerateArray().Select(one => one.GetInt32()));

        JsonElement ups = feed.GetProperty("ups");
        Assert.Equal((1550, 42, false, 23), (ups.GetProperty("va").GetInt32(), ups.GetProperty("minutes").GetInt32(), ups.GetProperty("onBattery").GetBoolean(), ups.GetProperty("load").GetInt32()));
        Assert.Equal(("ok", true, "line", "pass"), (ups.GetProperty("battery").GetString(), ups.GetProperty("replace").GetBoolean(), ups.GetProperty("source").GetString(), ups.GetProperty("test").GetString()));
        Assert.Equal((28, 229, 230, 610, 0), (ups.GetProperty("celsius").GetInt32(), ups.GetProperty("inputVolts").GetInt32(), ups.GetProperty("outputVolts").GetInt32(), ups.GetProperty("watts").GetInt32(), ups.GetProperty("secondsOnBattery").GetInt32()));
        Assert.Equal(["Batteria da sostituire"], ups.GetProperty("alarms").EnumerateArray().Select(one => one.GetString()));

        JsonElement neighbour = feed.GetProperty("neighbors")[0];
        Assert.Equal(("Ubiquiti", "USW-24-PoE", "245A4C000002", "7.0.50"),
            (neighbour.GetProperty("vendor").GetString(), neighbour.GetProperty("model").GetString(), neighbour.GetProperty("serial").GetString(), neighbour.GetProperty("firmware").GetString()));
        Assert.Equal(["bridge"], neighbour.GetProperty("capabilities").EnumerateArray().Select(one => one.GetString()));
    }

    [Fact]
    public void A_reading_without_ups_sends_null()
    {
        Dictionary<string, object?> feed = MapFeed.Snmp("sw", new SnmpReport("192.168.1.2"));

        Assert.Null(feed["ups"]);
        Assert.Equal(string.Empty, feed["portsFrom"]);
    }

    [Theory]
    [InlineData(null, "")]
    [InlineData("  Ubiquiti UDM-SE  ", "Ubiquiti UDM-SE")]
    [InlineData("UDM\nSE\u0000", "UDMSE")]
    public void The_model_hint_from_the_page_is_one_clean_line(string? written, string expected)
    {
        Assert.Equal(expected, MapFeed.ModelHint(written));
        Assert.Equal(120, MapFeed.ModelHint(new string('x', 500)).Length);
    }

    [Theory]
    [InlineData(SnmpReport.NoAnswer, "community")]
    [InlineData(SnmpReport.NotLocal, "rete locale")]
    [InlineData(SnmpReport.TooSlow, "troppo")]
    [InlineData(SnmpReport.V3User, "utente")]
    [InlineData(SnmpReport.V3Auth, "SHA")]
    [InlineData(SnmpReport.V3Priv, "AES-128")]
    [InlineData(SnmpReport.V3Level, "livello")]
    [InlineData(SnmpReport.V3Context, "contesto")]
    [InlineData(SnmpReport.V3Time, "orologio")]
    [InlineData(SnmpReport.V3Access, "permesso")]
    public void A_failed_reading_says_why_in_words(string error, string words)
    {
        Dictionary<string, object?> feed = MapFeed.Snmp("8.8.8.8", new SnmpReport("8.8.8.8") { Error = error });

        Assert.False((bool)feed["ok"]!);
        Assert.Contains(words, (string)feed["error"]!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_reader_never_sends_the_community_outside_the_local_network()
    {
        SnmpReader reader = new(transport: _ => throw new InvalidOperationException("Nessun pacchetto deve partire."));

        Dictionary<string, object?>? feed = await reader.ReadAsync("8.8.8.8", "segreta");

        Assert.NotNull(feed);
        Assert.False((bool)feed["ok"]!);
        Assert.Contains("rete locale", (string)feed["error"]!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_reader_never_sends_the_v3_user_outside_the_local_network()
    {
        SnmpReader reader = new(transport: _ => throw new InvalidOperationException("Nessun pacchetto deve partire."));
        SnmpCredentials v3 = new() { Version = 3, User = "duck", AuthPassword = "segreta-auth" };

        Dictionary<string, object?>? feed = await reader.ReadAsync("8.8.8.8", v3, "UDM SE");

        Assert.NotNull(feed);
        Assert.False((bool)feed["ok"]!);
        Assert.Contains("rete locale", (string)feed["error"]!, StringComparison.Ordinal);
        Assert.DoesNotContain("segreta", JsonSerializer.Serialize(feed), StringComparison.Ordinal);
    }

    [Fact]
    public async Task One_reading_per_device_at_a_time_and_the_second_request_waits_for_the_first()
    {
        TaskCompletionSource<byte[]?> gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        List<IPEndPoint> asked = [];
        SnmpReader reader = new(
            transport: endpoint => { asked.Add(endpoint); return new GateTransport(gate.Task); },
            resolve: (_, _) => Task.FromResult<IPAddress?>(IPAddress.Parse("192.168.1.1")));

        Task<Dictionary<string, object?>?> first = reader.ReadAsync("sw-core", "public");
        Dictionary<string, object?>? again = await reader.ReadAsync(" sw-core ", "public");
        gate.SetResult(null);
        Dictionary<string, object?>? done = await first;

        Assert.Null(again);
        Assert.NotNull(done);
        Assert.False((bool)done["ok"]!);
        Assert.Contains("Nessuna risposta", (string)done["error"]!, StringComparison.Ordinal);
        Assert.Equal([new IPEndPoint(IPAddress.Parse("192.168.1.1"), 161)], asked);

        // finita quella, se ne puo' chiedere un'altra
        Assert.NotNull(await reader.ReadAsync("sw-core", "public"));
    }

    [Fact]
    public async Task One_exploration_at_a_time_and_only_towards_the_local_network()
    {
        TaskCompletionSource<byte[]?> gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        List<IPEndPoint> asked = [];
        SnmpReader reader = new(
            transport: endpoint =>
            {
                lock (asked)
                {
                    asked.Add(endpoint);
                }

                return new GateTransport(gate.Task);
            },
            resolve: (host, _) => Task.FromResult<IPAddress?>(host == "sw-core" ? IPAddress.Parse("192.168.1.1") : null));
        List<SnmpExploreStep> steps = [];

        Task<SnmpExploreResult?> first = reader.ExploreAsync(" sw-core ", SnmpCredentials.FromCommunity("public"), "UDM SE", new Steps(steps));
        SnmpExploreResult? busy = await reader.ExploreAsync("sw-core", SnmpCredentials.FromCommunity("public"), string.Empty, null);
        gate.SetResult(null);
        SnmpExploreResult? done = await first;

        Assert.Null(busy);
        Assert.NotNull(done);
        Assert.Empty(done.Read);
        Assert.Equal(1, done.Silent);
        Assert.False(done.Cut);
        Assert.Equal([new IPEndPoint(IPAddress.Parse("192.168.1.1"), 161)], asked.Distinct());
        Assert.Single(steps);
        // la partenza che non risponde arriva con la sua lettura fallita: la scheda dice perche'
        Assert.True(steps[0].Seed);
        Assert.NotNull(steps[0].Report);
        Assert.False(steps[0].Report!.Ok);
        Assert.Equal(SnmpReport.NoAnswer, steps[0].Report!.Error);

        // un nome che non porta alla rete locale: nessun pacchetto, un muto
        SnmpExploreResult? outside = await reader.ExploreAsync("example.com", SnmpCredentials.FromCommunity("public"), string.Empty, null);
        Assert.NotNull(outside);
        Assert.Empty(outside.Read);
        Assert.Equal(1, outside.Silent);
        Assert.Single(asked.Distinct());
    }

    [Fact]
    public void The_exploration_reaches_the_page_as_steps_and_an_end()
    {
        SnmpReport report = new("10.3.0.2")
        {
            Name = "USW-24-PoE",
            Macs = [new SnmpMacEntry("3c:22:fb:00:00:01", 3, 1), new SnmpMacEntry("00:11:22:00:00:09", 4, 1)],
            Arp = [new SnmpArpEntry("10.3.0.50", "3c:22:fb:00:00:01", 3)]
        };
        Dictionary<string, object?> step = MapFeed.ExploreStep("udm", new SnmpExploreStep("10.3.0.2", report, 2, 3, 1), new Vendors());
        Assert.Equal("running", step["state"]);
        Assert.Equal(false, step["first"]);
        Assert.Equal(new Dictionary<string, string> { ["3c:22:fb:00:00:01"] = "Apple, Inc." }, step["vendors"]);
        Assert.Equal(true, MapFeed.ExploreStep("udm", new SnmpExploreStep("10.3.0.1", null, 0, 0, 1) { Seed = true })["first"]);
        Assert.Equal("udm", step["seed"]);
        Assert.Equal("10.3.0.2", step["address"]);
        Assert.Equal(2, step["done"]);
        Assert.Equal(3, step["waiting"]);
        Assert.Equal(1, step["silent"]);
        Assert.Equal("USW-24-PoE", step["name"]);

        Dictionary<string, object?> silent = MapFeed.ExploreStep("udm", new SnmpExploreStep("10.3.0.9", null, 2, 0, 2));
        Assert.Equal(string.Empty, silent["name"]);

        string done = JsonSerializer.Serialize(MapFeed.ExploreDone("udm", new SnmpExploreResult("10.3.0.1", ["10.3.0.1", "10.3.0.2"], 1, true)));
        Assert.Equal("""{"state":"done","seed":"udm","address":"10.3.0.1","read":["10.3.0.1","10.3.0.2"],"silent":1,"cut":true}""", done);
        Assert.Equal("busy", MapFeed.ExploreDone("udm", null)["state"]);
        Assert.Equal("failed", MapFeed.ExploreDone("udm", null, failed: true)["state"]);
    }

    /// <summary>Le marche dei MAC: solo Apple (3c:22:fb).</summary>
    private sealed class Vendors : IVendorLookup
    {
        public string Describe(string mac) => mac.StartsWith("3c:22:fb", StringComparison.OrdinalIgnoreCase) ? "Apple, Inc." : string.Empty;
    }

    /// <summary>I passi come arrivano, subito.</summary>
    private sealed class Steps(List<SnmpExploreStep> steps) : IProgress<SnmpExploreStep>
    {
        public void Report(SnmpExploreStep value)
        {
            lock (steps)
            {
                steps.Add(value);
            }
        }
    }

    private sealed class GateTransport(Task<byte[]?> gate) : ISnmpTransport
    {
        public Task<byte[]?> AskAsync(byte[] request, CancellationToken cancellationToken) => gate;
    }
}
