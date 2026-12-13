using DuckNote.Scan.Snmp;

namespace DuckNote.Scan.Tests;

/// <summary>
/// La salute degli apparati letta via SNMP: CPU, memoria, sensori (ENTITY-SENSOR, Cisco, MikroTik,
/// Synology, QNAP), il PoE (budget e stato di ogni porta), lo Spanning Tree, gli scarti, le porte
/// cadute e tornate, il riavvio; e i dati SMART dei dischi di un NAS.
/// </summary>
public class SnmpHealthTests
{
    private static readonly SnmpReadOptions Quick = new() { SkipTraffic = true };

    private static SnmpValue Oid(string dotted) => new(SnmpValue.ObjectId, Ber.Oid(SnmpPdu.Oid(dotted)));

    private static void Ticks(FakeAgent agent, string oid, Func<uint> ticks) =>
        agent.Set(oid, () => new SnmpValue(SnmpValue.TimeTicks, Ber.Unsigned(ticks())));

    /// <summary>
    /// Allo switch finto si aggiungono due processori, la RAM, i sensori, il PoE con tre porte,
    /// lo Spanning Tree (la Te1/1/1 bloccata) e gli scarti in uscita sulla 2.
    /// </summary>
    private static void Healthy(FakeAgent agent, ManualClock clock, Func<uint> changes, Func<uint> lastChangeOfFirst)
    {
        agent.Int("1.3.6.1.2.1.25.3.3.1.2.768", 30);
        agent.Int("1.3.6.1.2.1.25.3.3.1.2.769", 50);
        agent.Set("1.3.6.1.2.1.25.2.3.1.2.1", () => Oid("1.3.6.1.2.1.25.2.1.2"));
        agent.Set("1.3.6.1.2.1.25.2.3.1.2.2", () => Oid("1.3.6.1.2.1.25.2.1.4"));
        agent.Int("1.3.6.1.2.1.25.2.3.1.4.1", 1024);
        agent.Int("1.3.6.1.2.1.25.2.3.1.5.1", 1_048_576);
        agent.Int("1.3.6.1.2.1.25.2.3.1.6.1", 786_432);

        // ENTITY-SENSOR: una temperatura, una ventola ferma, una tensione in millivolt; il modulo
        // ottico, i dBm e un sensore che non misura non si mostrano
        foreach ((int index, int type, int scale, int precision, long value, int status, string name) in new[]
        {
            (1001, 8, 9, 0, 48L, 1, "Chassis Temperature"),
            (1002, 10, 9, 0, 0L, 3, "Fan 1"),
            (1003, 8, 9, 0, 39L, 1, "Te1/1/1 Module Temperature Sensor"),
            (1004, 4, 8, 0, 12_030L, 1, "PSU 1 Voltage"),
            (1005, 14, 9, 1, -32L, 1, "Te1/1/1 Receive Power Sensor"),
            (1006, 8, 9, 0, 0L, 2, "PSU 2 Temperature")
        })
        {
            agent.Int($"1.3.6.1.2.1.99.1.1.1.1.{index}", type);
            agent.Int($"1.3.6.1.2.1.99.1.1.1.2.{index}", scale);
            agent.Int($"1.3.6.1.2.1.99.1.1.1.3.{index}", precision);
            agent.Int($"1.3.6.1.2.1.99.1.1.1.4.{index}", value);
            agent.Int($"1.3.6.1.2.1.99.1.1.1.5.{index}", status);
            agent.Text($"1.3.6.1.2.1.47.1.1.1.1.7.{index}", name);
        }

        // PoE: un gruppo da 370 W, acceso, 120 W usati; la 1 da' corrente, la 2 in guasto, la 3 cerca
        agent.Gauge("1.3.6.1.2.1.105.1.3.1.1.2.1", 370);
        agent.Int("1.3.6.1.2.1.105.1.3.1.1.3.1", 1);
        agent.Gauge("1.3.6.1.2.1.105.1.3.1.1.4.1", 120);
        agent.Int("1.3.6.1.2.1.105.1.1.1.6.1.1", 3);
        agent.Int("1.3.6.1.2.1.105.1.1.1.6.1.2", 4);
        agent.Int("1.3.6.1.2.1.105.1.1.1.6.1.3", 2);

        // lo Spanning Tree: un'ora dall'ultimo cambio; la porta 4 del bridge (Te1/1/1) bloccata
        Ticks(agent, "1.3.6.1.2.1.17.2.3.0", () => 360_000);
        agent.Counter32("1.3.6.1.2.1.17.2.4.0", changes);
        foreach ((int port, int state) in new[] { (1, 5), (2, 5), (3, 1), (4, 2) })
        {
            agent.Int($"1.3.6.1.2.1.17.2.15.1.3.{port}", state);
        }

        // gli scarti: in uscita sulla 2, 5 al secondo; la 1 cambia stato quando lo dice la prova
        foreach (int index in new[] { 1, 2, 3, 4, 100 })
        {
            agent.Counter32($"1.3.6.1.2.1.2.2.1.13.{index}", () => 0);
            agent.Counter32($"1.3.6.1.2.1.2.2.1.19.{index}", () => index == 2 ? (uint)(clock.Seconds * 5) : 0);
        }

        Ticks(agent, "1.3.6.1.2.1.2.2.1.9.1", lastChangeOfFirst);
    }

    [Fact]
    public async Task A_switch_says_cpu_memory_sensors_poe_and_spanning_tree()
    {
        ManualClock clock = new();
        FakeAgent agent = SnmpFakes.Switch(clock);
        Healthy(agent, clock, () => 12, () => 100_000);

        SnmpReport report = await SnmpTopology.ReadAsync(new SnmpSession(agent, "public"), "192.168.1.2", null, Quick);

        SnmpHealth health = Assert.IsType<SnmpHealth>(report.Health);
        Assert.Equal((40, 75, 1_073_741_824L), (health.Cpu, health.Memory, health.MemoryBytes));
        Assert.Equal(
            [("temperature", "Chassis Temperature", 48.0, "°C", "ok"), ("fan", "Fan 1", 0.0, "rpm", "failed"), ("voltage", "PSU 1 Voltage", 12.03, "V", "ok")],
            health.Sensors.Select(one => (one.Kind, one.Name, one.Value ?? -1, one.Unit, one.State)));
        Assert.Equal(new SnmpPoe(370, 120, "on"), health.Poe);
        Assert.Equal((12L, (long?)null, TimeSpan.FromHours(1)), (health.TopologyChanges!.Value, health.NewTopologyChanges, health.SinceTopologyChange!.Value));

        Dictionary<int, SnmpInterface> ports = report.Interfaces.ToDictionary(one => one.Index);
        Assert.Equal(("on", "fault", "searching", ""), (ports[1].Poe, ports[2].Poe, ports[3].Poe, ports[4].Poe));
        Assert.Equal(("forwarding", "disabled", "blocking", ""), (ports[1].Stp, ports[3].Stp, ports[4].Stp, ports[100].Stp));
        Assert.Equal((0UL, 0UL), (ports[2].InDiscards!.Value, ports[1].OutDiscards!.Value));
        Assert.Equal(TimeSpan.FromSeconds(1000), ports[1].LastChange);
        Assert.False(report.Rebooted);
        Assert.All(report.Interfaces, one => Assert.False(one.Flapped));
    }

    [Fact]
    public async Task The_next_reading_counts_new_discards_new_topology_changes_and_the_ports_that_went_down_and_up()
    {
        ManualClock clock = new();
        FakeAgent agent = SnmpFakes.Switch(clock);
        uint changes = 12;
        uint lastChange = 100_000;
        Healthy(agent, clock, () => changes, () => lastChange);
        SnmpReadOptions options = new() { Time = clock, Delay = (span, _) => { clock.Advance(span); return Task.CompletedTask; } };
        SnmpReport before = await SnmpTopology.ReadAsync(new SnmpSession(agent, "public"), "192.168.1.2", null, options);

        // un minuto dopo: tre cambi di topologia, la porta 1 e' caduta ed e' tornata (stesso stato, cambio piu' recente)
        clock.Advance(TimeSpan.FromMinutes(1));
        agent.Uptime += 6_000;
        changes = 15;
        lastChange = 120_000;
        SnmpReport after = await SnmpTopology.ReadAsync(new SnmpSession(agent, "public"), "192.168.1.2", before, options);

        Assert.Equal(3L, after.Health!.NewTopologyChanges);
        Dictionary<int, SnmpInterface> ports = after.Interfaces.ToDictionary(one => one.Index);
        Assert.True(ports[1].Flapped);
        Assert.False(ports[2].Flapped);
        Assert.Equal(300UL, ports[2].NewOutDiscards);
        Assert.Equal(0UL, ports[1].NewOutDiscards);
        Assert.False(after.Rebooted);

        // poi si riavvia: niente cambi "nuovi" ne' porte cadute rispetto a prima, ma si sa che e' ripartito
        agent.Uptime = 3_000;
        changes = 1;
        lastChange = 0;
        SnmpReport restarted = await SnmpTopology.ReadAsync(new SnmpSession(agent, "public"), "192.168.1.2", after, options);
        Assert.True(restarted.Rebooted);
        Assert.Null(restarted.Health!.NewTopologyChanges);
        Assert.All(restarted.Interfaces, one => Assert.False(one.Flapped));
    }

    [Fact]
    public async Task A_cisco_says_cpu_memory_pool_temperatures_fans_and_supplies()
    {
        FakeAgent agent = new();
        agent.Text("1.3.6.1.2.1.1.1.0", "Cisco IOS Software, C2960X Software (C2960X-UNIVERSALK9-M), Version 15.2(7)E8");
        agent.Set("1.3.6.1.2.1.1.2.0", () => Oid("1.3.6.1.4.1.9.1.1208"));
        agent.Gauge("1.3.6.1.4.1.9.9.109.1.1.1.1.8.1", 23);
        agent.Text("1.3.6.1.4.1.9.9.48.1.1.1.2.1", "Processor");
        agent.Text("1.3.6.1.4.1.9.9.48.1.1.1.2.2", "I/O");
        agent.Gauge("1.3.6.1.4.1.9.9.48.1.1.1.5.1", 300);
        agent.Gauge("1.3.6.1.4.1.9.9.48.1.1.1.6.1", 700);
        agent.Gauge("1.3.6.1.4.1.9.9.48.1.1.1.5.2", 90);
        agent.Gauge("1.3.6.1.4.1.9.9.48.1.1.1.6.2", 10);
        foreach ((int index, string name, int celsius, int limit, int state) in new[] { (1, "CPU", 45, 70, 1), (2, "Inlet", 52, 55, 2) })
        {
            agent.Text($"1.3.6.1.4.1.9.9.13.1.3.1.2.{index}", name);
            agent.Gauge($"1.3.6.1.4.1.9.9.13.1.3.1.3.{index}", (uint)celsius);
            agent.Int($"1.3.6.1.4.1.9.9.13.1.3.1.4.{index}", limit);
            agent.Int($"1.3.6.1.4.1.9.9.13.1.3.1.6.{index}", state);
        }

        agent.Text("1.3.6.1.4.1.9.9.13.1.4.1.2.1", "Fan 1");
        agent.Int("1.3.6.1.4.1.9.9.13.1.4.1.3.1", 1);
        agent.Text("1.3.6.1.4.1.9.9.13.1.4.1.2.2", "Fan 2");
        agent.Int("1.3.6.1.4.1.9.9.13.1.4.1.3.2", 6);
        agent.Text("1.3.6.1.4.1.9.9.13.1.5.1.2.1", "PS1");
        agent.Int("1.3.6.1.4.1.9.9.13.1.5.1.3.1", 1);
        agent.Text("1.3.6.1.4.1.9.9.13.1.5.1.2.2", "PS2");
        agent.Int("1.3.6.1.4.1.9.9.13.1.5.1.3.2", 5);

        SnmpReport report = await SnmpTopology.ReadAsync(new SnmpSession(agent, "public"), "192.168.1.3", null, Quick);

        SnmpHealth health = Assert.IsType<SnmpHealth>(report.Health);
        Assert.Equal((23, 30), (health.Cpu, health.Memory));
        // il secondo alimentatore non c'e': non e' un guasto e non si mostra
        Assert.Equal(
            [("temperature", "CPU", "ok"), ("temperature", "Inlet", "warning"), ("fan", "Fan 1", "ok"), ("fan", "Fan 2", "failed"), ("power", "PS1", "ok")],
            health.Sensors.Select(one => (one.Kind, one.Name, one.State)));
        Assert.Equal((52.0, 55.0), (health.Sensors[1].Value, health.Sensors[1].High));
        Assert.Null(health.Poe);
    }

    [Fact]
    public async Task A_mikrotik_says_its_gauges_and_memory_from_host_resources()
    {
        FakeAgent agent = new();
        agent.Text("1.3.6.1.2.1.1.1.0", "RouterOS CRS326-24G-2S+");
        agent.Set("1.3.6.1.2.1.1.2.0", () => Oid("1.3.6.1.4.1.14988.1"));
        agent.Int("1.3.6.1.2.1.25.3.3.1.2.1", 7);
        agent.Set("1.3.6.1.2.1.25.2.3.1.2.65536", () => Oid("1.3.6.1.2.1.25.2.1.2"));
        agent.Int("1.3.6.1.2.1.25.2.3.1.4.65536", 1024);
        agent.Int("1.3.6.1.2.1.25.2.3.1.5.65536", 524_288);
        agent.Int("1.3.6.1.2.1.25.2.3.1.6.65536", 131_072);
        foreach ((int index, string name, int value, int unit) in new[]
        {
            (1, "temperature", 41, 1), (2, "cpu-temperature", 52, 1), (3, "fan1-speed", 4200, 2), (4, "voltage", 243, 3), (5, "psu1-state", 0, 6)
        })
        {
            agent.Text($"1.3.6.1.4.1.14988.1.1.3.100.1.2.{index}", name);
            agent.Gauge($"1.3.6.1.4.1.14988.1.1.3.100.1.3.{index}", (uint)value);
            agent.Int($"1.3.6.1.4.1.14988.1.1.3.100.1.4.{index}", unit);
        }

        SnmpReport report = await SnmpTopology.ReadAsync(new SnmpSession(agent, "public"), "192.168.88.1", null, Quick);

        SnmpHealth health = Assert.IsType<SnmpHealth>(report.Health);
        Assert.Equal((7, 25, 536_870_912L), (health.Cpu, health.Memory, health.MemoryBytes));
        Assert.Equal(
            [("temperature", 41.0, "°C"), ("temperature", 52.0, "°C"), ("fan", 4200.0, "rpm"), ("voltage", 24.3, "V")],
            health.Sensors.Select(one => (one.Kind, one.Value ?? -1, one.Unit)));
    }

    [Fact]
    public async Task A_fortinet_says_cpu_and_memory_in_percent_and_an_agent_without_anything_has_no_health()
    {
        FakeAgent agent = new();
        agent.Text("1.3.6.1.2.1.1.1.0", "FortiGate-60F");
        agent.Set("1.3.6.1.2.1.1.2.0", () => Oid("1.3.6.1.4.1.12356.101.1.641"));
        agent.Gauge("1.3.6.1.4.1.12356.101.4.1.3.0", 9);
        agent.Gauge("1.3.6.1.4.1.12356.101.4.1.4.0", 61);

        SnmpReport report = await SnmpTopology.ReadAsync(new SnmpSession(agent, "public"), "192.168.1.99", null, Quick);
        Assert.Equal((9, 61), (report.Health!.Cpu, report.Health.Memory));

        FakeAgent bare = new();
        bare.Text("1.3.6.1.2.1.1.1.0", "Something");
        SnmpReport nothing = await SnmpTopology.ReadAsync(new SnmpSession(bare, "public"), "192.168.1.98", null, Quick);
        Assert.True(nothing.Ok);
        Assert.Null(nothing.Health);
    }

    [Fact]
    public async Task A_synology_says_its_system_its_fans_and_the_smart_data_of_each_disk()
    {
        FakeAgent agent = new();
        agent.Text("1.3.6.1.2.1.1.1.0", "Linux nas 4.4.302+ #69057 SMP x86_64");
        agent.Set("1.3.6.1.2.1.1.2.0", () => Oid("1.3.6.1.4.1.8072.3.2.10"));
        agent.Text("1.3.6.1.4.1.6574.1.5.1.0", "DS920+");
        agent.Int("1.3.6.1.4.1.6574.1.1.0", 1);
        agent.Int("1.3.6.1.4.1.6574.1.2.0", 45);
        agent.Int("1.3.6.1.4.1.6574.1.3.0", 1);
        agent.Int("1.3.6.1.4.1.6574.1.4.1.0", 1);
        agent.Int("1.3.6.1.4.1.6574.1.4.2.0", 2);
        agent.Int("1.3.6.1.4.1.2021.11.11.0", 88);
        agent.Int("1.3.6.1.4.1.2021.4.5.0", 4_194_304);
        agent.Int("1.3.6.1.4.1.2021.4.6.0", 1_048_576);
        agent.Int("1.3.6.1.4.1.2021.4.14.0", 262_144);
        agent.Int("1.3.6.1.4.1.2021.4.15.0", 1_572_864);
        int bad = 8;
        foreach ((int index, string id, string model, string type, int health, int retries, int life, string role) in new[]
        {
            (0, "Disk 1", "WD40EFRX-68N32N0", "SATA", 1, 0, -1, "data"),
            (1, "Disk 2", "ST4000VN008-2DR166", "SATA", 4, 3, -1, "data"),
            (2, "Disk 3", "SAMSUNG MZ7L3480HCHQ", "SSD", 1, 0, 87, "ssd_cache")
        })
        {
            agent.Text($"1.3.6.1.4.1.6574.2.1.1.2.{index}", id);
            agent.Text($"1.3.6.1.4.1.6574.2.1.1.3.{index}", model);
            agent.Text($"1.3.6.1.4.1.6574.2.1.1.4.{index}", type);
            agent.Int($"1.3.6.1.4.1.6574.2.1.1.5.{index}", 1);
            agent.Int($"1.3.6.1.4.1.6574.2.1.1.6.{index}", 38);
            agent.Text($"1.3.6.1.4.1.6574.2.1.1.7.{index}", role);
            agent.Int($"1.3.6.1.4.1.6574.2.1.1.8.{index}", retries);
            agent.Set($"1.3.6.1.4.1.6574.2.1.1.9.{index}", () => new SnmpValue(SnmpValue.Integer, Ber.Integer(index == 1 ? bad : 0)));
            agent.Int($"1.3.6.1.4.1.6574.2.1.1.11.{index}", life);
            agent.Int($"1.3.6.1.4.1.6574.2.1.1.13.{index}", health);
        }

        SnmpReport report = await SnmpTopology.ReadAsync(new SnmpSession(agent, "public"), "192.168.1.8", null, Quick);

        SnmpHealth system = Assert.IsType<SnmpHealth>(report.Health);
        Assert.Equal((12, 31), (system.Cpu, system.Memory));
        Assert.Equal(
            [("temperature", "Sistema", "ok"), ("power", "Alimentazione", "ok"), ("fan", "Ventola di sistema", "ok"), ("fan", "Ventola della CPU", "failed")],
            system.Sensors.Select(one => (one.Kind, one.Name, one.State == string.Empty ? "ok" : one.State)));
        Assert.Equal(["ok", "failing", "ok"], report.Disks.Select(disk => disk.Health));
        Assert.Equal([0L, 8L, 0L], report.Disks.Select(disk => disk.BadSectors ?? -1));
        Assert.Equal([0L, 3L, 0L], report.Disks.Select(disk => disk.Retries ?? -1));
        // la vita residua solo sull'SSD; il ruolo dice chi fa da cache
        Assert.Equal([-1, -1, 87], report.Disks.Select(disk => disk.Life ?? -1));
        Assert.Equal(["data", "data", "cache"], report.Disks.Select(disk => disk.Role));
        Assert.All(report.Disks, disk => Assert.Null(disk.NewBadSectors));

        // la lettura dopo: il disco 2 ha quattro settori danneggiati in piu'
        bad = 12;
        SnmpReport after = await SnmpTopology.ReadAsync(new SnmpSession(agent, "public"), "192.168.1.8", report, Quick);
        Assert.Equal([0L, 4L, 0L], after.Disks.Select(disk => disk.NewBadSectors ?? -1));
        Assert.Equal([0L, 0L, 0L], after.Disks.Select(disk => disk.NewRetries ?? -1));
    }

    [Fact]
    public async Task A_qnap_says_cpu_memory_temperatures_fans_and_the_smart_health_of_its_disks()
    {
        FakeAgent agent = new();
        agent.Text("1.3.6.1.2.1.1.1.0", "Linux TS-453D 5.10.60-qnap");
        agent.Set("1.3.6.1.2.1.1.2.0", () => Oid("1.3.6.1.4.1.24681.1"));
        agent.Int("1.3.6.1.4.1.24681.1.3.1.0", 17);
        agent.Counter64("1.3.6.1.4.1.24681.1.3.2.0", () => 8UL * 1024 * 1024 * 1024);
        agent.Counter64("1.3.6.1.4.1.24681.1.3.3.0", () => 2UL * 1024 * 1024 * 1024);
        agent.Int("1.3.6.1.4.1.24681.1.3.5.0", 55);
        agent.Int("1.3.6.1.4.1.24681.1.3.6.0", 40);
        agent.Text("1.3.6.1.4.1.24681.1.3.15.1.2.1", "System FAN 1");
        agent.Int("1.3.6.1.4.1.24681.1.3.15.1.3.1", 1200);
        foreach ((int index, string smart) in new[] { (1, "GOOD"), (2, "Warning"), (3, "Abnormal") })
        {
            agent.Text($"1.3.6.1.4.1.24681.1.3.11.1.2.{index}", $"HDD{index}");
            agent.Int($"1.3.6.1.4.1.24681.1.3.11.1.3.{index}", 37);
            agent.Int($"1.3.6.1.4.1.24681.1.3.11.1.4.{index}", 0);
            agent.Text($"1.3.6.1.4.1.24681.1.3.11.1.5.{index}", "WDC WD40EFRX-68N32N0");
            agent.Counter64($"1.3.6.1.4.1.24681.1.3.11.1.6.{index}", () => 4_000_787_030_016);
            agent.Text($"1.3.6.1.4.1.24681.1.3.11.1.7.{index}", smart);
        }

        SnmpReport report = await SnmpTopology.ReadAsync(new SnmpSession(agent, "public"), "192.168.1.9", null, Quick);

        SnmpHealth health = Assert.IsType<SnmpHealth>(report.Health);
        Assert.Equal((17, 75, 8_589_934_592L), (health.Cpu, health.Memory, health.MemoryBytes));
        Assert.Equal(
            [("temperature", "CPU", 55.0), ("temperature", "Sistema", 40.0), ("fan", "System FAN 1", 1200.0)],
            health.Sensors.Select(one => (one.Kind, one.Name, one.Value ?? -1)));
        Assert.Equal(["ok", "warning", "critical"], report.Disks.Select(disk => disk.Health));
    }

    [Fact]
    public async Task An_ups_has_its_own_health_and_is_not_asked_for_cpu_or_sensors()
    {
        FakeAgent agent = new();
        agent.Text("1.3.6.1.2.1.1.1.0", "APC Web/SNMP Management Card");
        agent.Set("1.3.6.1.2.1.1.2.0", () => Oid("1.3.6.1.4.1.318.1.3.27"));
        agent.Int("1.3.6.1.2.1.33.1.2.4.0", 100);
        agent.Int("1.3.6.1.2.1.25.3.3.1.2.1", 99);

        SnmpReport report = await SnmpTopology.ReadAsync(new SnmpSession(agent, "public"), "192.168.1.40", null, Quick);

        Assert.Equal("ups", report.Kind);
        Assert.Null(report.Health);
    }
}
