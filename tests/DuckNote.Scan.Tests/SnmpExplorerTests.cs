using System.Collections.Concurrent;
using System.Net;
using DuckNote.Scan.Snmp;

namespace DuckNote.Scan.Tests;

/// <summary>L'esplorazione a cascata: chi si legge, chi no, quando ci si ferma.</summary>
public sealed class SnmpExplorerTests
{
    private static readonly Func<IPAddress, bool> OnlyTen = address => address.ToString().StartsWith("10.", StringComparison.Ordinal);

    [Fact]
    public async Task It_follows_the_neighbors_that_are_network_devices_in_the_local_network()
    {
        Dictionary<string, SnmpReport> network = new(StringComparer.Ordinal)
        {
            // il nome scritto sulla scheda: la lettura lo risolve in 10.0.0.1
            ["sw-core"] = Device("10.0.0.1", "sw-core", "S1",
                ("10.0.0.2", ["bridge"]),
                ("10.0.0.3", []),
                ("10.0.0.50", ["phone"]),
                ("10.0.0.60", ["station"]),
                ("192.0.2.10", ["bridge", "router"]),
                ("", ["bridge"])),
            ["10.0.0.2"] = Device("10.0.0.2", "sw-floor", "S2", ("10.0.0.1", ["bridge"]), ("10.0.0.4", ["router"]), ("10.0.0.2", ["bridge"])),
            ["10.0.0.3"] = new SnmpReport("10.0.0.3") { Error = SnmpReport.NoAnswer },
            ["10.0.0.4"] = Device("10.0.0.4", "fw", "S4", ("10.0.0.2", ["bridge"]))
        };
        ConcurrentBag<string> asked = [];
        Steps steps = new();

        SnmpExploreResult result = await SnmpExplorer.ExploreAsync(
            " sw-core ",
            (address, _) =>
            {
                asked.Add(address);
                return Task.FromResult(network[address]);
            },
            OnlyTen,
            steps);

        Assert.Equal("10.0.0.1", result.Seed);
        Assert.Equal("10.0.0.1", result.Read[0]);
        Assert.Equal(["10.0.0.1", "10.0.0.2", "10.0.0.4"], result.Read.Order(StringComparer.Ordinal));
        Assert.Equal(1, result.Silent);
        Assert.False(result.Cut);

        // telefoni, computer e indirizzi fuori dalla rete locale non si leggono; nessuno due volte
        Assert.Equal(["10.0.0.2", "10.0.0.3", "10.0.0.4", "sw-core"], asked.Order(StringComparer.Ordinal));

        Assert.Equal(4, steps.All.Count);
        Assert.Equal("10.0.0.1", steps.All[0].Address);
        Assert.Equal("sw-core", steps.All[0].Report!.Name);
        Assert.Contains(steps.All, step => step.Address == "10.0.0.3" && step.Report is null && step.Silent == 1);
        Assert.Equal(0, steps.All[^1].Waiting);
        Assert.Equal(3, steps.All[^1].Done);
    }

    [Fact]
    public async Task The_same_device_reached_from_two_addresses_is_read_once()
    {
        Dictionary<string, SnmpReport> network = new(StringComparer.Ordinal)
        {
            ["10.0.0.1"] = Device("10.0.0.1", "core", "S1", ("10.0.0.2", ["bridge"]), ("10.0.10.2", ["bridge"]), ("10.0.0.7", ["bridge"]), ("10.0.20.7", ["bridge"])),
            // due SVI dello stesso switch: lo dice il seriale
            ["10.0.0.2"] = Device("10.0.0.2", "floor", "S2"),
            ["10.0.10.2"] = Device("10.0.10.2", "floor", "S2"),
            // senza seriale: il MAC piu' basso delle interfacce (quello tutto zeri non conta)
            ["10.0.0.7"] = Device("10.0.0.7", "ap", "", macs: ["00:00:00:00:00:00", "24:5A:4C:00:00:09", "24:5A:4C:00:00:07"]),
            ["10.0.20.7"] = Device("10.0.20.7", "ap", "", macs: ["24:5a:4c:00:00:07"])
        };
        Steps steps = new();

        SnmpExploreResult result = await SnmpExplorer.ExploreAsync("10.0.0.1", (address, _) => Task.FromResult(network[address]), OnlyTen, steps);

        Assert.Equal(3, result.Read.Count);
        Assert.Single(result.Read, address => address is "10.0.0.2" or "10.0.10.2");
        Assert.Single(result.Read, address => address is "10.0.0.7" or "10.0.20.7");
        Assert.Equal(0, result.Silent);
        Assert.Equal(2, steps.All.Count(step => step.Report is null));
    }

    [Fact]
    public async Task It_stops_at_the_most_devices_and_says_so()
    {
        // una catena: ognuno vede il successivo
        SnmpReport Chain(string address)
        {
            int last = int.Parse(address.Split('.')[3], System.Globalization.CultureInfo.InvariantCulture);
            return Device(address, $"sw{last}", $"S{last}", ($"10.0.0.{last + 1}", ["bridge"]));
        }

        int asked = 0;
        SnmpExploreResult result = await SnmpExplorer.ExploreAsync(
            "10.0.0.1",
            (address, _) =>
            {
                Interlocked.Increment(ref asked);
                return Task.FromResult(Chain(address));
            },
            OnlyTen,
            most: 3);

        Assert.Equal(["10.0.0.1", "10.0.0.2", "10.0.0.3"], result.Read);
        Assert.True(result.Cut);
        Assert.Equal(3, asked);
    }

    [Fact]
    public async Task Silent_devices_count_too_but_not_forever()
    {
        // il primo vede 20 vicini muti: con most 4 si provano al massimo 8 indirizzi
        SnmpReport seed = Device("10.0.0.1", "core", "S1", [.. Enumerable.Range(2, 20).Select(last => ($"10.0.0.{last}", new[] { "bridge" }))]);
        int asked = 0;

        SnmpExploreResult result = await SnmpExplorer.ExploreAsync(
            "10.0.0.1",
            (address, _) =>
            {
                Interlocked.Increment(ref asked);
                return Task.FromResult(address == "10.0.0.1" ? seed : new SnmpReport(address) { Error = SnmpReport.NoAnswer });
            },
            OnlyTen,
            most: 4);

        Assert.Equal(["10.0.0.1"], result.Read);
        Assert.Equal(8, asked);
        Assert.Equal(7, result.Silent);
        Assert.True(result.Cut);
    }

    [Fact]
    public async Task It_reads_four_at_a_time()
    {
        SnmpReport seed = Device("10.0.0.1", "core", "S1", [.. Enumerable.Range(2, 9).Select(last => ($"10.0.0.{last}", new[] { "bridge" }))]);
        int now = 0;
        int most = 0;

        SnmpExploreResult result = await SnmpExplorer.ExploreAsync(
            "10.0.0.1",
            async (address, token) =>
            {
                int running = Interlocked.Increment(ref now);
                InterlockedMax(ref most, running);
                await Task.Delay(20, token);
                Interlocked.Decrement(ref now);
                return address == "10.0.0.1" ? seed : Device(address, address, address);
            },
            OnlyTen);

        Assert.Equal(10, result.Read.Count);
        Assert.InRange(most, 2, SnmpExplorer.Together);
    }

    [Fact]
    public async Task A_device_that_never_answers_is_cut_at_the_deadline()
    {
        SnmpReport seed = Device("10.0.0.1", "core", "S1", ("10.0.0.2", ["bridge"]));

        SnmpExploreResult result = await SnmpExplorer.ExploreAsync(
            "10.0.0.1",
            async (address, token) =>
            {
                if (address == "10.0.0.1")
                {
                    return seed;
                }

                await Task.Delay(Timeout.Infinite, token);
                return seed;
            },
            OnlyTen,
            longest: TimeSpan.FromMilliseconds(200));

        Assert.Equal(["10.0.0.1"], result.Read);
        Assert.Equal(1, result.Silent);
        Assert.True(result.Cut);
    }

    [Fact]
    public async Task Stopping_it_stops_it()
    {
        using CancellationTokenSource stop = new();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => SnmpExplorer.ExploreAsync(
            "10.0.0.1",
            async (_, token) =>
            {
                await stop.CancelAsync();
                await Task.Delay(Timeout.Infinite, token);
                return new SnmpReport("10.0.0.1");
            },
            OnlyTen,
            cancellationToken: stop.Token));
    }

    [Fact]
    public void The_identity_is_the_serial_or_the_lowest_mac()
    {
        Assert.Equal("s:ABC", SnmpExplorer.IdentityOf(Device("10.0.0.1", "a", "ABC", macs: ["00:11:22:33:44:55"])));
        Assert.Equal("m:00:11:22:33:44:55", SnmpExplorer.IdentityOf(Device("10.0.0.1", "a", "", macs: ["00:11:22:33:44:66", "00:11:22:33:44:55", "00:00:00:00:00:00", ""])));
        Assert.Equal(string.Empty, SnmpExplorer.IdentityOf(Device("10.0.0.1", "a", "")));
    }

    [Theory]
    [InlineData(new string[0], true)]
    [InlineData(new[] { "bridge" }, true)]
    [InlineData(new[] { "ap" }, true)]
    [InlineData(new[] { "router", "station" }, true)]
    [InlineData(new[] { "bridge", "phone" }, false)]
    [InlineData(new[] { "router", "phone" }, true)]
    [InlineData(new[] { "phone" }, false)]
    [InlineData(new[] { "station" }, false)]
    [InlineData(new[] { "other" }, false)]
    public void Only_network_devices_are_worth_a_read(string[] capabilities, bool worth) =>
        Assert.Equal(worth, SnmpExplorer.Worth(new SnmpNeighbor(1, "Gi1/0/1", "lldp", "x", string.Empty, "10.0.0.9", "eth0", string.Empty) { Capabilities = capabilities }));

    private static SnmpReport Device(string address, string name, string serial, params (string Address, string[] Capabilities)[] neighbors) =>
        Device(address, name, serial, [], neighbors);

    private static SnmpReport Device(string address, string name, string serial, string[] macs, params (string Address, string[] Capabilities)[] neighbors) => new(address)
    {
        Name = name,
        Serial = serial,
        Interfaces = [.. macs.Select((mac, i) => new SnmpInterface(i + 1, $"eth{i}", $"eth{i}", string.Empty, 6, 1000, mac, 1, null, null, false))],
        Neighbors = [.. neighbors.Select((neighbor, i) => new SnmpNeighbor(i + 1, $"Gi1/0/{i + 1}", "lldp", $"n{i}", string.Empty, neighbor.Address, "eth0", string.Empty) { Capabilities = neighbor.Capabilities })]
    };

    private static void InterlockedMax(ref int target, int value)
    {
        int seen;
        while ((seen = Volatile.Read(ref target)) < value && Interlocked.CompareExchange(ref target, value, seen) != seen)
        {
        }
    }

    /// <summary>I passi come arrivano, subito (Progress li manderebbe a un altro thread).</summary>
    private sealed class Steps : IProgress<SnmpExploreStep>
    {
        public List<SnmpExploreStep> All { get; } = [];

        public void Report(SnmpExploreStep value) => All.Add(value);
    }
}
