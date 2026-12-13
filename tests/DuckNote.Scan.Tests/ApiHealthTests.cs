using System.Text.Json;
using DuckNote.Scan.Api;
using DuckNote.Scan.Snmp;

namespace DuckNote.Scan.Tests;

/// <summary>
/// La salute degli apparati letti con l'API della marca: RouterOS (CPU, memoria, /system/health,
/// scarti e cadute delle porte) e UniFi (CPU, memoria, temperature, PoE con i watt di ogni presa,
/// Spanning Tree, scarti); poi la lettura dopo, che conta gli scarti nuovi e le porte cadute.
/// </summary>
public class ApiHealthTests
{
    private static readonly DateTimeOffset At = new(2026, 12, 6, 9, 0, 0, TimeSpan.Zero);

    private static JsonElement Json(string text)
    {
        using JsonDocument document = JsonDocument.Parse(text);
        return document.RootElement.Clone();
    }

    private static List<JsonElement> Items(string text) => [.. Json(text).EnumerateArray()];

    private static SnmpReport Router(string interfaces, JsonElement health, DateTimeOffset at) => MikroTikApi.Build(
        "192.168.88.1",
        Json("""{ "name": "rb5009" }"""),
        Json("""{ "version": "7.16 (stable)", "board-name": "RB5009UPr+S+", "uptime": "3d4h", "cpu-load": "14", "total-memory": "1073741824", "free-memory": "805306368" }"""),
        default,
        Items(interfaces),
        Items("""[ { "name": "ether1", "default-name": "ether1", "speed": "1G-baseT-full" }, { "name": "ether2", "default-name": "ether2", "speed": "1G-baseT-full" } ]"""),
        [], [], [], [], [], [],
        at,
        health);

    [Fact]
    public void A_routeros_device_says_cpu_memory_its_sensors_drops_and_link_downs()
    {
        JsonElement health = Json("""
            [
              { ".id": "*D", "name": "temperature", "value": "41", "type": "C" },
              { ".id": "*E", "name": "cpu-temperature", "value": "52.5", "type": "C" },
              { ".id": "*F", "name": "fan1-speed", "value": "4200", "type": "RPM" },
              { ".id": "*10", "name": "psu1-state", "value": "ok", "type": "" },
              { ".id": "*11", "name": "psu2-state", "value": "fail", "type": "" },
              { ".id": "*12", "name": "power-consumption", "value": "12.5", "type": "W" }
            ]
            """);
        SnmpReport report = Router("""
            [
              { ".id": "*1", "name": "ether1", "type": "ether", "running": "true", "disabled": "false", "rx-byte": "1", "tx-byte": "2", "rx-drop": "10", "tx-drop": "3", "link-downs": "2" },
              { ".id": "*2", "name": "ether2", "type": "ether", "running": "true", "disabled": "false", "rx-byte": "1", "tx-byte": "2", "link-downs": "0" }
            ]
            """, health, At);

        SnmpHealth found = Assert.IsType<SnmpHealth>(report.Health);
        Assert.Equal((14, 25, 1_073_741_824L), (found.Cpu, found.Memory, found.MemoryBytes));
        Assert.Equal(
            [("temperature", "temperature", 41.0, ""), ("temperature", "cpu-temperature", 52.5, ""), ("fan", "fan1-speed", 4200.0, ""),
             ("power", "psu1-state", -1.0, "ok"), ("power", "psu2-state", -1.0, "failed"), ("watts", "power-consumption", 12.5, "")],
            found.Sensors.Select(one => (one.Kind, one.Name, one.Value ?? -1, one.State)));
        Assert.Equal((10UL, 3UL, 2L), (report.Interfaces[0].InDiscards!.Value, report.Interfaces[0].OutDiscards!.Value, report.Interfaces[0].LinkDowns!.Value));
        Assert.Null(report.Interfaces[1].InDiscards);

        // RouterOS 6: /system/health e' un oggetto coi valori
        SnmpReport old = Router("""[ { ".id": "*1", "name": "ether1", "type": "ether", "running": "true" } ]""",
            Json("""{ "voltage": "24.1", "temperature": "38" }"""), At);
        Assert.Equal([("voltage", 24.1, "V"), ("temperature", 38.0, "°C")], old.Health!.Sensors.Select(one => (one.Kind, one.Value ?? -1, one.Unit)));
    }

    [Fact]
    public void The_next_api_reading_counts_new_drops_and_the_ports_that_went_down_and_up()
    {
        const string Before = """
            [
              { ".id": "*1", "name": "ether1", "type": "ether", "running": "true", "rx-drop": "10", "tx-drop": "3", "link-downs": "2" },
              { ".id": "*2", "name": "ether2", "type": "ether", "running": "true", "rx-drop": "0", "tx-drop": "0", "link-downs": "0" }
            ]
            """;
        const string After = """
            [
              { ".id": "*1", "name": "ether1", "type": "ether", "running": "true", "rx-drop": "70", "tx-drop": "3", "link-downs": "3" },
              { ".id": "*2", "name": "ether2", "type": "ether", "running": "true", "rx-drop": "0", "tx-drop": "0", "link-downs": "0" }
            ]
            """;
        SnmpReport before = Router(Before, default, At);
        SnmpReport after = Router(After, default, At.AddSeconds(60));

        SnmpReport counted = SnmpTopology.WithNewErrors(after, before, TimeSpan.FromMinutes(5));
        Assert.Equal((60UL, 0UL), (counted.Interfaces[0].NewInDiscards!.Value, counted.Interfaces[0].NewOutDiscards!.Value));
        Assert.Equal([true, false], counted.Interfaces.Select(one => one.Flapped));
        Assert.False(counted.Rebooted);

        // troppo tempo dopo: niente scarti "nuovi", ma la porta caduta si vede lo stesso
        SnmpReport late = SnmpTopology.WithNewErrors(Router(After, default, At.AddHours(2)), before, TimeSpan.FromMinutes(5));
        Assert.Null(late.Interfaces[0].NewInDiscards);
        Assert.True(late.Interfaces[0].Flapped);

        // riavviato: si dice, e niente conti con la lettura di prima
        SnmpReport restarted = SnmpTopology.WithNewErrors(after with { Uptime = TimeSpan.FromMinutes(2) }, before, TimeSpan.FromMinutes(5));
        Assert.True(restarted.Rebooted);
        Assert.All(restarted.Interfaces, one => Assert.False(one.Flapped));
    }

    [Fact]
    public void A_unifi_switch_says_cpu_memory_temperatures_poe_with_watts_spanning_tree_and_drops()
    {
        List<JsonElement> list = Items("""
            [ { "id": "sw1", "name": "Switch Piano 1", "model": "USW-Lite-8-PoE", "macAddress": "F4:E2:C6:00:00:01", "ipAddress": "192.168.1.2", "state": "ONLINE" } ]
            """);
        Dictionary<string, JsonElement> details = new(StringComparer.Ordinal)
        {
            ["sw1"] = Json("""
                { "id": "sw1", "name": "Switch Piano 1", "model": "USW-Lite-8-PoE", "macAddress": "F4:E2:C6:00:00:01", "ipAddress": "192.168.1.2", "state": "ONLINE",
                  "interfaces": { "ports": [
                  { "idx": 1, "state": "UP", "connector": "RJ45", "speedMbps": 1000, "poe": { "standard": "802.3at", "enabled": true, "state": "UP" } },
                  { "idx": 2, "state": "DOWN", "connector": "RJ45", "speedMbps": 0, "poe": { "standard": "802.3at", "enabled": true, "state": "DOWN" } },
                  { "idx": 3, "state": "UP", "connector": "RJ45", "speedMbps": 1000, "poe": { "standard": "802.3at", "enabled": false, "state": "DOWN" } },
                  { "idx": 8, "state": "UP", "connector": "RJ45", "speedMbps": 1000 }
                ] } }
                """)
        };
        List<JsonElement> classic = Items("""
            [ { "mac": "f4:e2:c6:00:00:01", "type": "usw", "uptime": 86400,
                "system-stats": { "cpu": "12.6", "mem": "48.2", "uptime": "86400" },
                "sys_stats": { "mem_total": 536870912, "mem_used": 258998272 },
                "general_temperature": 61, "has_temperature": true, "overheating": true, "total_max_power": 52,
                "port_table": [
                  { "port_idx": 1, "enable": true, "poe_enable": true, "poe_power": "4.20", "poe_good": true, "stp_state": "forwarding", "rx_dropped": 5, "tx_dropped": 0 },
                  { "port_idx": 2, "enable": true, "poe_enable": true, "poe_power": "0.00", "poe_good": false, "stp_state": "disabled" },
                  { "port_idx": 3, "enable": true, "poe_enable": false, "poe_mode": "off", "poe_power": "0.00", "stp_state": "discarding" },
                  { "port_idx": 8, "enable": true, "stp_state": "forwarding", "rx_dropped": 0, "tx_dropped": 12 }
                ] } ]
            """);

        SnmpReport sw = Assert.Single(UniFiApi.Build(list, details, [], classic, [], [], At));

        SnmpHealth health = Assert.IsType<SnmpHealth>(sw.Health);
        Assert.Equal((13, 48, 536_870_912L), (health.Cpu, health.Memory, health.MemoryBytes));
        // il surriscaldamento lo dice lo switch: sulla sua temperatura
        Assert.Equal(("temperature", "Apparato", 61.0, "critical"), (health.Sensors[0].Kind, health.Sensors[0].Name, health.Sensors[0].Value!.Value, health.Sensors[0].State));
        Assert.Equal(new SnmpPoe(52, 4.2, "on"), health.Poe);
        Dictionary<int, SnmpInterface> ports = sw.Interfaces.ToDictionary(one => one.Index);
        Assert.Equal(("on", "searching", "off", ""), (ports[1].Poe, ports[2].Poe, ports[3].Poe, ports[8].Poe));
        Assert.Equal((4.2, (double?)null), (ports[1].PoeWatts!.Value, ports[8].PoeWatts));
        Assert.Equal(("forwarding", "disabled", "blocking"), (ports[1].Stp, ports[2].Stp, ports[3].Stp));
        Assert.Equal((5UL, 12UL), (ports[1].InDiscards!.Value, ports[8].OutDiscards!.Value));
    }

    [Fact]
    public void Without_the_classic_reading_cpu_and_memory_come_from_the_official_statistics()
    {
        List<JsonElement> list = Items("""
            [ { "id": "gw", "name": "Gateway", "model": "UCG-Ultra", "macAddress": "F4:E2:C6:00:00:09", "ipAddress": "192.168.1.1", "state": "ONLINE" } ]
            """);
        Dictionary<string, JsonElement> statistics = new(StringComparer.Ordinal)
        {
            ["gw"] = Json("""{ "uptimeSec": 3600, "cpuUtilizationPct": 7.4, "memoryUtilizationPct": 63.5 }""")
        };

        SnmpReport gateway = Assert.Single(UniFiApi.Build(list, new Dictionary<string, JsonElement>(), [], [], [], [], At, statistics));

        Assert.Equal((7, 64), (gateway.Health!.Cpu, gateway.Health.Memory));
        Assert.Null(gateway.Health.Poe);
    }
}
