using System.Text.Json;
using DuckNote.Scan.Api;
using DuckNote.Scan.Snmp;

namespace DuckNote.Scan.Tests;

/// <summary>
/// Le due letture UniFi nuove: un UNAS con UniFi Drive (i dischi di ogni alloggiamento coi dati
/// SMART, gli SSD della cache, i pool, processore, memoria e porte) e la linea Internet di un
/// gateway (disponibilita', latenza, controlli in allarme, cadute, avvisi recenti della console).
/// </summary>
public class ApiUnasWanTests
{
    private static readonly DateTimeOffset At = new(2026, 12, 14, 9, 0, 0, TimeSpan.Zero);

    private static JsonElement Json(string text)
    {
        using JsonDocument document = JsonDocument.Parse(text);
        return document.RootElement.Clone();
    }

    private static List<JsonElement> Items(string text) => [.. Json(text).EnumerateArray()];

    private const string Storage = """
        {
          "pools": [
            { "number": 1, "id": "pool-a", "preferLevel": "RAID5", "type": "hdd", "status": "fullyOperational",
              "capacity": 12000000000000, "usage": 3000000000000, "activeRaidGroupId": "rg-a", "initializingStatus": "done",
              "raidGroups": [ { "number": 1, "id": "rg-a", "isSSDCache": false, "currentLevel": "RAID5", "currentProtection": 1, "expectedProtection": 1 } ] },
            { "number": 2, "id": "pool-b", "preferLevel": "RAID1", "status": "fullyOperational", "capacity": 4000000000000, "usage": 1000000000000,
              "raidGroups": [ { "number": 2, "id": "rg-b", "isSSDCache": false, "currentLevel": "RAID1", "currentProtection": 0, "expectedProtection": 1 } ] }
          ],
          "disks": [
            { "slotId": "1", "poolId": "pool-a", "type": "hdd", "state": "optimal", "rpm": 7200, "model": "WDC WD40EFPX", "size": 4000787030016,
              "temperature": 36, "powerOnHours": 9000, "badSectorCount": 0, "uncorrectableSectorCount": 0, "smartReadErrorCount": 0, "healthScore": 5, "riskReasons": [] },
            { "slotId": "2", "poolId": "pool-a", "type": "hdd", "state": "optimal", "rpm": 7200, "model": "WDC WD40EFPX", "size": 4000787030016,
              "temperature": 41, "badSectorCount": 6, "uncorrectableSectorCount": 2, "smartReadErrorCount": 3, "healthScore": 3, "riskReasons": [] },
            { "slotId": "3", "poolId": "pool-a", "type": "hdd", "state": "failed", "model": "WDC WD40EFPX", "size": 4000787030016, "temperature": 0, "healthScore": 0 },
            { "slotId": "4", "isGlobalHotSpare": true, "type": "ssd", "state": "optimal", "model": "Samsung 870 EVO", "size": 1000204886016,
              "temperature": 30, "healthScore": 5, "lifeSpan": 91, "riskReasons": [ "wearout" ] },
            { "slotId": "5", "state": "empty", "model": "" },
            { "slotId": "6", "state": "empty" },
            { "slotId": "7", "state": "empty" }
          ],
          "cacheSlots": [
            { "slotId": "1", "type": "ssd", "state": "optimal", "model": "NVMe SSD 1TB", "nvmeVersion": "1.4", "size": 1000204886016, "temperature": 44, "healthScore": 5, "lifeSpan": 97 },
            { "slotId": "2", "state": "empty", "model": "" }
          ],
          "expansions": null
        }
        """;

    private const string DeviceInfo = """
        {
          "networkInterfaces": [
            { "interface": "eth0", "interfaceName": "Port 1", "connected": true, "maxSpeed": "1000", "linkSpeed": "1000", "address": "192.168.10.20", "mac": "00:11:22:33:44:20" },
            { "interface": "sfp0", "interfaceName": "SFP+ 1", "connected": false, "maxSpeed": "10000", "linkSpeed": "0" }
          ],
          "version": "4.1.16", "name": "Archivio", "model": "UNASPro", "startupTime": "2026-12-04T09:00:00Z",
          "memory": { "free": 1000000000, "total": 8000000000, "available": 6000000000 },
          "cpu": { "currentLoad": 12.6, "temperature": 52 },
          "firmwareVersion": "4.3.6", "status": "STATE_RUNNING"
        }
        """;

    [Fact]
    public void A_unas_says_its_disks_by_bay_with_smart_data_the_cache_ssds_and_the_pools()
    {
        SnmpReport nas = UniFiDriveApi.Build("192.168.10.20", Json(Storage), Json(DeviceInfo), At);

        Assert.Equal(("nas", "Ubiquiti", "UNAS Pro", "Archivio", "4.3.6", ApiAccess.UniFi), (nas.Kind, nas.Vendor, nas.Model, nas.Name, nas.Firmware, nas.Source));
        Assert.Equal("UniFi UNAS Pro · UniFi Drive 4.1.16", nas.Description);
        Assert.Equal(TimeSpan.FromDays(10), nas.Uptime);
        Assert.Equal(7, nas.Bays);

        // gli alloggiamenti: lo stato, la salute SMART (da 0 a 5), i settori, gli errori di lettura, la vita degli SSD, il ruolo
        Assert.Equal(
            [(1, "ok", "ok", "hdd", 36, "data"), (2, "ok", "warning", "hdd", 41, "data"), (3, "failed", "failing", "hdd", 0, "data"),
             (4, "ok", "warning", "ssd", 30, "spare"), (5, "empty", "", "", 0, ""), (6, "empty", "", "", 0, ""), (7, "empty", "", "", 0, ""),
             (8, "ok", "ok", "nvme", 44, "cache")],
            nas.Disks.Select(one => (one.Slot, one.State, one.Health, one.Kind, one.Celsius, one.Role)));
        SnmpDisk worn = nas.Disks[1];
        // lo stato che va bene non si ripete in inglese: lo dice gia' lo stato
        Assert.Equal((8L, 3L, ""), (worn.BadSectors!.Value, worn.Retries!.Value, worn.Detail));
        Assert.Equal((91, 4_000_787_030_016L), (nas.Disks[3].Life!.Value, nas.Disks[0].Bytes));
        Assert.Null(nas.Disks[0].Life);
        // la cache M.2 vuota non c'e'; quella piena col suo nome, dopo gli alloggiamenti
        Assert.Equal(("M.2 1", 97), (nas.Disks[7].Name, nas.Disks[7].Life!.Value));

        // i pool: il livello, lo stato (il secondo protegge meno di quanto dovrebbe), lo spazio
        Assert.Equal(
            [("Storage pool 1", "RAID 5", "ok", 12_000_000_000_000L, 9_000_000_000_000L), ("Storage pool 2", "RAID 1", "warning", 4_000_000_000_000L, 3_000_000_000_000L)],
            nas.Volumes.Select(one => (one.Name, one.Level, one.State, one.Bytes, one.FreeBytes)));
        Assert.Equal(("", "Protezione ridotta: manca un disco"), (nas.Volumes[0].Detail, nas.Volumes[1].Detail));

        // processore, memoria (usata: il totale meno la disponibile), temperatura, le porte
        SnmpHealth health = Assert.IsType<SnmpHealth>(nas.Health);
        Assert.Equal((13, 25, 8_000_000_000L), (health.Cpu, health.Memory, health.MemoryBytes));
        Assert.Equal(("temperature", "Processore", 52.0), (health.Sensors[0].Kind, health.Sensors[0].Name, health.Sensors[0].Value!.Value));
        Assert.Equal([("rj45", 1), ("sfp", 1)], nas.Ports.Select(one => (one.Kind, one.Number)));
        Assert.Equal([("Port 1", 1000L, true, "00:11:22:33:44:20"), ("SFP+ 1", 0L, false, "")], nas.Interfaces.Select(one => (one.Name, one.SpeedMbps, one.IsUp, one.Mac)));
    }

    [Theory]
    [InlineData("UNASPro", "UNAS Pro", 7)]
    [InlineData("UNAS-PRO-8", "UNAS Pro 8", 8)]
    [InlineData("UNAS Pro 4", "UNAS Pro 4", 4)]
    [InlineData("UNAS2", "UNAS 2", 2)]
    [InlineData("unas4", "UNAS 4", 4)]
    [InlineData("DS920+", "DS920+", 0)]
    public void The_unas_models_read_like_on_the_box_with_their_bays(string written, string model, int bays)
    {
        Assert.Equal((model, bays), (UniFiDriveApi.ModelName(written), UniFiDriveApi.BaysOf(written)));
    }

    [Fact]
    public void Without_device_info_the_disks_and_a_wrapped_answer_are_still_read()
    {
        SnmpReport nas = UniFiDriveApi.Build("192.168.10.21", Json("""{ "data": { "disks": [ { "slotId": "2", "state": "healthy", "model": "ST4000VN006", "size": 4000000000000 } ] } }"""), null, At);

        Assert.Equal((2, "ok", "ST4000VN006"), (nas.Disks[0].Slot, nas.Disks[0].State, nas.Disks[0].Model));
        Assert.Equal((2, "", (SnmpHealth?)null), (nas.Bays, nas.Model, nas.Health));
        Assert.Empty(nas.Ports);
    }

    private static List<JsonElement> Gateway(string wan) => Items($$"""
        [ { "mac": "00:11:22:33:44:01", "type": "udm", "uptime": 86400,
            "uplink": { "port_idx": 9, "up": true },
            {{wan}},
            "port_table": [ { "port_idx": 9, "name": "Internet 1", "enable": true, "up": true, "speed": 1000, "full_duplex": true } ] } ]
        """);

    private static readonly List<JsonElement> List = Items("""
        [ { "id": "gw", "name": "Dream Machine", "model": "UDM-SE", "macAddress": "00:11:22:33:44:01", "ipAddress": "192.168.10.1", "state": "ONLINE" } ]
        """);

    [Fact]
    public void A_poor_internet_connection_is_read_from_the_gateway_the_site_health_and_the_console_warnings()
    {
        List<JsonElement> classic = Gateway("""
            "wan1": { "name": "wan", "ifname": "eth8", "port_idx": 9, "up": true, "is_uplink": true, "latency": 31, "ip": "203.0.113.7" },
            "wan2": { "name": "wan2", "ifname": "eth9", "port_idx": 10, "up": false },
            "uptime_stats": {
              "WAN": { "availability": 97.5, "latency_average": 145, "time_period": 86400,
                "monitors": [ { "availability": 100, "latency_average": 18, "target": "1.1.1.1", "type": "icmp" },
                              { "availability": 92.5, "latency_average": 410, "target": "8.8.8.8", "type": "icmp" } ],
                "alerting_monitors": [ { "availability": 92.5, "latency_average": 410, "target": "8.8.8.8", "type": "icmp" } ] },
              "WAN2": { "downtime": 7200 } }
            """);
        List<JsonElement> health = Items("""
            [ { "subsystem": "wan", "status": "warning", "gw_mac": "00:11:22:33:44:01", "isp_name": "Provider Esempio" },
              { "subsystem": "www", "status": "warning", "latency": 150, "drops": 4, "uptime": 3600, "gw_mac": "00:11:22:33:44:01" },
              { "subsystem": "lan", "status": "ok" } ]
            """);
        long recent = At.AddHours(-3).ToUnixTimeMilliseconds();
        long old = At.AddDays(-3).ToUnixTimeMilliseconds();
        Dictionary<string, JsonElement> isp = new(StringComparer.OrdinalIgnoreCase)
        {
            ["WAN"] = Json($$"""
                { "connection_warnings": {
                    "packet_loss": [ { "timestamp": {{recent}} }, { "timestamp": {{recent}} }, { "timestamp": {{old}} } ],
                    "high_latencies": [ { "time": {{recent}} } ],
                    "downtimes": [] } }
                """)
        };

        SnmpReport gateway = Assert.Single(UniFiApi.Build(List, new Dictionary<string, JsonElement>(), [], classic, [], [], At, null, health, isp));

        Assert.Equal(2, gateway.Wans.Count);
        SnmpWan main = gateway.Wans[0];
        Assert.Equal(("WAN", 9, true, true), (main.Name, main.Port, main.Up, main.Active));
        Assert.Equal((97.5, 86400L, 145, 4L), (main.Availability!.Value, main.PeriodSeconds, main.LatencyMs!.Value, main.Drops!.Value));
        Assert.Equal(("warning", "Provider Esempio"), (main.Status, main.Isp));
        Assert.Equal([new SnmpWanCheck("8.8.8.8", "icmp", 92.5, 410)], main.Alerting);
        Assert.Equal(2, main.Checks.Count);
        Assert.Equal((2, 1, 0), (main.PacketLoss, main.HighLatency, main.Outages));

        SnmpWan backup = gateway.Wans[1];
        Assert.Equal(("WAN2", 10, false, false, 7200L), (backup.Name, backup.Port, backup.Up, backup.Active, backup.DownSeconds!.Value));
        Assert.Null(backup.Availability);
    }

    [Fact]
    public void A_healthy_line_and_other_devices_have_no_internet_worries()
    {
        List<JsonElement> classic = Gateway("""
            "wan1": { "name": "wan", "port_idx": 9, "up": true, "latency": 9 },
            "wan2": { "name": "wan2", "port_idx": 11, "up": false },
            "uptime_stats": { "WAN": { "availability": 100, "latency_average": 9, "time_period": 86400000, "monitors": [], "alerting_monitors": [] } }
            """);
        List<JsonElement> health = Items("""[ { "subsystem": "www", "status": "ok", "latency": 9, "drops": 0, "gw_mac": "00:11:22:33:44:01" } ]""");

        SnmpReport gateway = Assert.Single(UniFiApi.Build(List, new Dictionary<string, JsonElement>(), [], classic, [], [], At, null, health));

        // la seconda WAN che la console non controlla, senza indirizzo e giu', non e' una linea di scorta
        SnmpWan line = Assert.Single(gateway.Wans);
        Assert.Equal((true, 100.0, 9, 0L, "ok"), (line.Active, line.Availability!.Value, line.LatencyMs!.Value, line.Drops!.Value, line.Status));
        // alcuni firmware dicono il periodo in millisecondi: sono sempre 24 ore
        Assert.Equal(86_400L, line.PeriodSeconds);
        Assert.Empty(line.Alerting);
        Assert.Equal((0, 0, 0), (line.PacketLoss, line.HighLatency, line.Outages));

        // la salute del sito di un altro gateway non vale per questo
        List<JsonElement> other = Items("""[ { "subsystem": "www", "status": "error", "latency": 900, "drops": 12, "gw_mac": "00:11:22:33:44:99" } ]""");
        SnmpReport again = Assert.Single(UniFiApi.Build(List, new Dictionary<string, JsonElement>(), [], classic, [], [], At, null, other));
        Assert.Equal((9, (long?)null, ""), (again.Wans[0].LatencyMs!.Value, again.Wans[0].Drops, again.Wans[0].Status));
    }
}
