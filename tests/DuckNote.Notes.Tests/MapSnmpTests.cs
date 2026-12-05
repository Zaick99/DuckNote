using System.Net;
using System.Text.Json;
using DuckNote.App.Scanning;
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
                new SnmpInterface(1, "Gi1/0/1", "GigabitEthernet1/0/1", "Reception", 6, 1000, "00:11:22:00:00:01", 1, 10, 20, true) { InBps = 1_000_000.4 },
                new SnmpInterface(3, "Gi1/0/3", "GigabitEthernet1/0/3", string.Empty, 6, 1000, string.Empty, 2, null, null, true)
            ],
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

        JsonElement neighbour = feed.GetProperty("neighbors")[0];
        Assert.Equal(("nas", "eth0", "Gi1/0/1", "192.168.1.20"), (neighbour.GetProperty("name").GetString(), neighbour.GetProperty("remotePort").GetString(), neighbour.GetProperty("port").GetString(), neighbour.GetProperty("address").GetString()));

        // lo stesso MAC su due VLAN della stessa interfaccia conta una volta
        Assert.Equal(["00:aa:bb:cc:dd:02"], feed.GetProperty("macs").GetProperty("1").EnumerateArray().Select(mac => mac.GetString()));
        Assert.Equal(["00:aa:bb:cc:dd:10"], feed.GetProperty("macs").GetProperty("4").EnumerateArray().Select(mac => mac.GetString()));
        Assert.Equal("00:aa:bb:cc:dd:02", feed.GetProperty("arp").GetProperty("192.168.1.20").GetString());
    }

    [Theory]
    [InlineData(SnmpReport.NoAnswer, "community")]
    [InlineData(SnmpReport.NotLocal, "rete locale")]
    [InlineData(SnmpReport.TooSlow, "troppo")]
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

    private sealed class GateTransport(Task<byte[]?> gate) : ISnmpTransport
    {
        public Task<byte[]?> AskAsync(byte[] request, CancellationToken cancellationToken) => gate;
    }
}
