using System.Globalization;
using System.Text.RegularExpressions;

namespace DuckNote.Scan.Snmp;

/// <summary>
/// La salute dell'apparato: CPU e memoria (HOST-RESOURCES, UCD-SNMP, Cisco, Fortinet, HP, QNAP),
/// i sensori (ENTITY-SENSOR, Cisco ENVMON, MikroTik, Synology, QNAP), il budget PoE e lo stato
/// PoE di ogni porta (POWER-ETHERNET-MIB), lo Spanning Tree (BRIDGE-MIB: i cambi di topologia e
/// lo stato di ogni porta). Solo letture: niente che cambi l'apparato.
/// </summary>
public static partial class SnmpTopology
{
    // HOST-RESOURCES-MIB: il carico di ogni processore (media dell'ultimo minuto) e la RAM fra gli spazi
    private static readonly uint[] HrProcessorLoad = SnmpPdu.Oid("1.3.6.1.2.1.25.3.3.1.2");
    private const string HrStorageRam = "1.3.6.1.2.1.25.2.1.2";

    // UCD-SNMP-MIB (net-snmp: Linux, Synology, QNAP, pfSense...): la CPU libera e la memoria in kB
    private static readonly uint[] SsCpuIdle = SnmpPdu.Oid("1.3.6.1.4.1.2021.11.11.0");
    private static readonly uint[] MemTotalReal = SnmpPdu.Oid("1.3.6.1.4.1.2021.4.5.0");
    private static readonly uint[] MemAvailReal = SnmpPdu.Oid("1.3.6.1.4.1.2021.4.6.0");
    private static readonly uint[] MemBuffer = SnmpPdu.Oid("1.3.6.1.4.1.2021.4.14.0");
    private static readonly uint[] MemCached = SnmpPdu.Oid("1.3.6.1.4.1.2021.4.15.0");

    // Cisco: la CPU (media di 5 minuti), la memoria (i pool) e l'ambiente (temperature, ventole, alimentatori)
    private static readonly uint[] CiscoCpu5Min = SnmpPdu.Oid("1.3.6.1.4.1.9.9.109.1.1.1.1.8");
    private static readonly uint[] CiscoPoolName = SnmpPdu.Oid("1.3.6.1.4.1.9.9.48.1.1.1.2");
    private static readonly uint[] CiscoPoolUsed = SnmpPdu.Oid("1.3.6.1.4.1.9.9.48.1.1.1.5");
    private static readonly uint[] CiscoPoolFree = SnmpPdu.Oid("1.3.6.1.4.1.9.9.48.1.1.1.6");
    private static readonly uint[] CiscoTemperatureName = SnmpPdu.Oid("1.3.6.1.4.1.9.9.13.1.3.1.2");
    private static readonly uint[] CiscoTemperatureValue = SnmpPdu.Oid("1.3.6.1.4.1.9.9.13.1.3.1.3");
    private static readonly uint[] CiscoTemperatureLimit = SnmpPdu.Oid("1.3.6.1.4.1.9.9.13.1.3.1.4");
    private static readonly uint[] CiscoTemperatureState = SnmpPdu.Oid("1.3.6.1.4.1.9.9.13.1.3.1.6");
    private static readonly uint[] CiscoFanName = SnmpPdu.Oid("1.3.6.1.4.1.9.9.13.1.4.1.2");
    private static readonly uint[] CiscoFanState = SnmpPdu.Oid("1.3.6.1.4.1.9.9.13.1.4.1.3");
    private static readonly uint[] CiscoSupplyName = SnmpPdu.Oid("1.3.6.1.4.1.9.9.13.1.5.1.2");
    private static readonly uint[] CiscoSupplyState = SnmpPdu.Oid("1.3.6.1.4.1.9.9.13.1.5.1.3");

    // Fortinet e HP/Aruba: la CPU (e su Fortinet la memoria) in percentuale
    private static readonly uint[] FortinetCpu = SnmpPdu.Oid("1.3.6.1.4.1.12356.101.4.1.3.0");
    private static readonly uint[] FortinetMemory = SnmpPdu.Oid("1.3.6.1.4.1.12356.101.4.1.4.0");
    private static readonly uint[] HpCpu = SnmpPdu.Oid("1.3.6.1.4.1.11.2.14.11.5.1.9.6.1.0");

    // ENTITY-SENSOR-MIB: tipo, scala, precisione, valore, stato; il nome da ENTITY-MIB (entPhysicalName)
    private static readonly uint[] EntSensorType = SnmpPdu.Oid("1.3.6.1.2.1.99.1.1.1.1");
    private static readonly uint[] EntSensor = SnmpPdu.Oid("1.3.6.1.2.1.99.1.1.1");
    private const uint EntPhysicalNameColumn = 7;

    // MIKROTIK-MIB: la tabella degli indicatori (RouterOS 6.47 e successivi) e i valori singoli di prima
    private static readonly uint[] MikrotikGaugeName = SnmpPdu.Oid("1.3.6.1.4.1.14988.1.1.3.100.1.2");
    private static readonly uint[] MikrotikGaugeValue = SnmpPdu.Oid("1.3.6.1.4.1.14988.1.1.3.100.1.3");
    private static readonly uint[] MikrotikGaugeUnit = SnmpPdu.Oid("1.3.6.1.4.1.14988.1.1.3.100.1.4");
    private static readonly uint[] MikrotikVoltage = SnmpPdu.Oid("1.3.6.1.4.1.14988.1.1.3.8.0");
    private static readonly uint[] MikrotikTemperature = SnmpPdu.Oid("1.3.6.1.4.1.14988.1.1.3.10.0");
    private static readonly uint[] MikrotikCpuTemperature = SnmpPdu.Oid("1.3.6.1.4.1.14988.1.1.3.11.0");
    private static readonly uint[] MikrotikFan1 = SnmpPdu.Oid("1.3.6.1.4.1.14988.1.1.3.17.0");
    private static readonly uint[] MikrotikFan2 = SnmpPdu.Oid("1.3.6.1.4.1.14988.1.1.3.18.0");

    // SYNOLOGY-SYSTEM-MIB: stato, temperatura, alimentazione, ventole
    private static readonly uint[] SynologySystemStatus = SnmpPdu.Oid("1.3.6.1.4.1.6574.1.1.0");
    private static readonly uint[] SynologyTemperature = SnmpPdu.Oid("1.3.6.1.4.1.6574.1.2.0");
    private static readonly uint[] SynologyPowerStatus = SnmpPdu.Oid("1.3.6.1.4.1.6574.1.3.0");
    private static readonly uint[] SynologySystemFan = SnmpPdu.Oid("1.3.6.1.4.1.6574.1.4.1.0");
    private static readonly uint[] SynologyCpuFan = SnmpPdu.Oid("1.3.6.1.4.1.6574.1.4.2.0");

    // QNAP NAS-MIB: i valori estesi (numeri) e quelli vecchi (testi: "12 %", "3.8 GB", "45 C/113 F"), le ventole
    private static readonly uint[] QnapCpuEx = SnmpPdu.Oid("1.3.6.1.4.1.24681.1.3.1.0");
    private static readonly uint[] QnapTotalMemoryEx = SnmpPdu.Oid("1.3.6.1.4.1.24681.1.3.2.0");
    private static readonly uint[] QnapFreeMemoryEx = SnmpPdu.Oid("1.3.6.1.4.1.24681.1.3.3.0");
    private static readonly uint[] QnapCpuTemperatureEx = SnmpPdu.Oid("1.3.6.1.4.1.24681.1.3.5.0");
    private static readonly uint[] QnapSystemTemperatureEx = SnmpPdu.Oid("1.3.6.1.4.1.24681.1.3.6.0");
    private static readonly uint[] QnapCpu = SnmpPdu.Oid("1.3.6.1.4.1.24681.1.2.1.0");
    private static readonly uint[] QnapTotalMemory = SnmpPdu.Oid("1.3.6.1.4.1.24681.1.2.2.0");
    private static readonly uint[] QnapFreeMemory = SnmpPdu.Oid("1.3.6.1.4.1.24681.1.2.3.0");
    private static readonly uint[] QnapCpuTemperature = SnmpPdu.Oid("1.3.6.1.4.1.24681.1.2.5.0");
    private static readonly uint[] QnapSystemTemperature = SnmpPdu.Oid("1.3.6.1.4.1.24681.1.2.6.0");
    private static readonly uint[] QnapFanNameEx = SnmpPdu.Oid("1.3.6.1.4.1.24681.1.3.15.1.2");
    private static readonly uint[] QnapFanSpeedEx = SnmpPdu.Oid("1.3.6.1.4.1.24681.1.3.15.1.3");

    // POWER-ETHERNET-MIB: il budget di ogni gruppo (W), lo stato, il consumo (W); lo stato di ogni porta
    private static readonly uint[] PethMainPower = SnmpPdu.Oid("1.3.6.1.2.1.105.1.3.1.1.2");
    private static readonly uint[] PethMainStatus = SnmpPdu.Oid("1.3.6.1.2.1.105.1.3.1.1.3");
    private static readonly uint[] PethMainConsumption = SnmpPdu.Oid("1.3.6.1.2.1.105.1.3.1.1.4");
    private static readonly uint[] PethPortDetection = SnmpPdu.Oid("1.3.6.1.2.1.105.1.1.1.6");

    // BRIDGE-MIB: lo Spanning Tree (da quanto e quante volte e' cambiata la topologia; lo stato di ogni porta)
    private static readonly uint[] StpSinceChange = SnmpPdu.Oid("1.3.6.1.2.1.17.2.3.0");
    private static readonly uint[] StpTopologyChanges = SnmpPdu.Oid("1.3.6.1.2.1.17.2.4.0");
    private static readonly uint[] StpPortState = SnmpPdu.Oid("1.3.6.1.2.1.17.2.15.1.3");

    /// <summary>I sensori sulla scheda, al massimo: un apparato con cento moduli non riempie la pagina.</summary>
    public const int MostSensors = 24;

    /// <summary>La salute letta e quello che aggiunge alle porte: lo stato PoE e quello dello Spanning Tree per ifIndex.</summary>
    private sealed record HealthReading(SnmpHealth? Health, Dictionary<int, string> Poe, Dictionary<int, string> Stp)
    {
        public static readonly HealthReading None = new(null, [], []);
    }

    /// <summary>
    /// La salute dell'apparato. Gli UPS e le stampanti hanno la loro (batteria, toner): niente qui.
    /// I cambi di topologia nuovi si contano dalla lettura di prima (se l'apparato non si e' riavviato).
    /// </summary>
    private static async Task<HealthReading> HealthAsync(
        SnmpSession session, int enterprise, string kind, Dictionary<int, SnmpValue> bridge, List<SnmpPort> ports, List<SnmpInterface> interfaces,
        SnmpHealth? before, CancellationToken cancellationToken)
    {
        if (kind is "ups" or "printer" || session.Failure is not null)
        {
            return HealthReading.None;
        }

        List<uint[]> vendor = enterprise switch
        {
            12356 => [FortinetCpu, FortinetMemory],
            11 => [HpCpu],
            14988 => [MikrotikVoltage, MikrotikTemperature, MikrotikCpuTemperature, MikrotikFan1, MikrotikFan2],
            6574 => [SynologySystemStatus, SynologyTemperature, SynologyPowerStatus, SynologySystemFan, SynologyCpuFan],
            24681 => [QnapCpuEx, QnapTotalMemoryEx, QnapFreeMemoryEx, QnapCpuTemperatureEx, QnapSystemTemperatureEx,
                QnapCpu, QnapTotalMemory, QnapFreeMemory, QnapCpuTemperature, QnapSystemTemperature],
            _ => []
        };
        List<uint[]> wanted = [SsCpuIdle, MemTotalReal, MemAvailReal, MemBuffer, MemCached, StpSinceChange, StpTopologyChanges, .. vendor];
        List<uint[]> few = [SsCpuIdle, MemTotalReal, MemAvailReal, StpTopologyChanges, .. vendor];
        Dictionary<string, SnmpValue> scalars = await ScalarsAsync(session, wanted, few, cancellationToken).ConfigureAwait(false);
        SnmpValue? Scalar(uint[] oid) => scalars.TryGetValue(Key(oid), out SnmpValue value) ? value : null;

        (int? cpu, int? memory, long memoryBytes) = await LoadAsync(session, enterprise, Scalar, cancellationToken).ConfigureAwait(false);

        List<SnmpSensor> sensors = enterprise switch
        {
            9 => await CiscoSensorsAsync(session, cancellationToken).ConfigureAwait(false),
            14988 => await MikrotikSensorsAsync(session, Scalar, cancellationToken).ConfigureAwait(false),
            6574 => SynologySensors(Scalar),
            24681 => await QnapSensorsAsync(session, Scalar, cancellationToken).ConfigureAwait(false),
            _ => []
        };
        if (sensors.Count == 0 && session.Failure is null)
        {
            sensors = await EntitySensorsAsync(session, cancellationToken).ConfigureAwait(false);
        }

        // il PoE solo dove puo' esserci: uno switch, un router, un access point (o chi non si sa)
        SnmpPoe? poe = null;
        Dictionary<int, string> poePorts = [];
        if (kind is "switch" or "router" or "firewall" or "ap" or "" && session.Failure is null)
        {
            (poe, poePorts) = await PoeAsync(session, ports, interfaces, cancellationToken).ConfigureAwait(false);
        }

        // lo Spanning Tree: chi ha il contatore dei cambi lo fa girare; lo stato delle porte per ifIndex
        long? changes = Scalar(StpTopologyChanges) is { } counted ? counted.AsLong() : null;
        TimeSpan? sinceChange = changes is not null && Scalar(StpSinceChange) is { } ticks ? TimeSpan.FromMilliseconds(ticks.AsUnsigned() * 10.0) : null;
        Dictionary<int, string> stp = [];
        if (changes is not null && bridge.Count > 0 && session.Failure is null)
        {
            foreach ((int port, SnmpValue value) in await ColumnAsync(session, StpPortState, 4096, cancellationToken).ConfigureAwait(false))
            {
                string state = value.AsLong() switch
                {
                    1 => "disabled",
                    2 => "blocking",
                    3 => "listening",
                    4 => "learning",
                    5 => "forwarding",
                    6 => "broken",
                    _ => string.Empty
                };
                if (state.Length > 0 && bridge.TryGetValue(port, out SnmpValue ifIndex) && ifIndex.AsLong() is > 0 and <= int.MaxValue and long index)
                {
                    stp[(int)index] = state;
                }
            }
        }

        SnmpHealth health = new()
        {
            Cpu = cpu,
            Memory = memory,
            MemoryBytes = memoryBytes,
            Sensors = [.. sensors.Take(MostSensors)],
            Poe = poe,
            TopologyChanges = changes,
            NewTopologyChanges = changes is { } now && before?.TopologyChanges is { } was && now >= was ? now - was : null,
            SinceTopologyChange = sinceChange
        };
        return new HealthReading(health.IsEmpty ? null : health, poePorts, stp);
    }

    // ------------------------------------------------------------------ CPU e memoria

    /// <summary>
    /// La CPU in % (la media dei processori) e la memoria usata in % con il totale in byte: dai MIB
    /// del produttore, poi da HOST-RESOURCES e UCD-SNMP. La memoria usata non conta la cache di Linux.
    /// </summary>
    private static async Task<(int? Cpu, int? Memory, long MemoryBytes)> LoadAsync(
        SnmpSession session, int enterprise, Func<uint[], SnmpValue?> scalar, CancellationToken cancellationToken)
    {
        int? cpu = null;
        int? memory = null;
        long bytes = 0;

        switch (enterprise)
        {
            case 9:
                cpu = Average((await ColumnAsync(session, CiscoCpu5Min, 64, cancellationToken).ConfigureAwait(false)).Values);
                Dictionary<int, SnmpValue> names = await ColumnAsync(session, CiscoPoolName, 32, cancellationToken).ConfigureAwait(false);
                int pool = names.Where(pair => pair.Value.AsText().Contains("processor", StringComparison.OrdinalIgnoreCase)).Select(pair => pair.Key).DefaultIfEmpty(names.Count > 0 ? names.Keys.Min() : 0).First();
                if (pool > 0)
                {
                    Dictionary<int, SnmpValue> used = await ColumnAsync(session, CiscoPoolUsed, 32, cancellationToken).ConfigureAwait(false);
                    Dictionary<int, SnmpValue> free = await ColumnAsync(session, CiscoPoolFree, 32, cancellationToken).ConfigureAwait(false);
                    if (used.TryGetValue(pool, out SnmpValue u) && free.TryGetValue(pool, out SnmpValue f))
                    {
                        (memory, bytes) = Used(u.AsLong() + f.AsLong(), u.AsLong());
                    }
                }

                break;
            case 12356:
                cpu = Percent(scalar(FortinetCpu));
                memory = Percent(scalar(FortinetMemory));
                break;
            case 11:
                cpu = Percent(scalar(HpCpu));
                break;
            case 24681:
                cpu = Percent(scalar(QnapCpuEx)) ?? (scalar(QnapCpu) is { } text ? Percent(FirstNumber(text.AsText())) : null);
                if (scalar(QnapTotalMemoryEx) is { } totalEx && scalar(QnapFreeMemoryEx) is { } freeEx && totalEx.AsLong() > 0)
                {
                    // qualche QTS scrive i kB invece dei byte: un NAS ha almeno 64 MB
                    long scale = totalEx.AsLong() < 64L * 1024 * 1024 ? 1024 : 1;
                    (memory, bytes) = Used(totalEx.AsLong() * scale, (totalEx.AsLong() - freeEx.AsLong()) * scale);
                }
                else if (scalar(QnapTotalMemory) is { } total && scalar(QnapFreeMemory) is { } free && Bytes(total.AsText()) is > 0 and long all)
                {
                    (memory, bytes) = Used(all, all - Bytes(free.AsText()));
                }

                break;
        }

        if (cpu is null && session.Failure is null)
        {
            cpu = Average((await ColumnAsync(session, HrProcessorLoad, 256, cancellationToken).ConfigureAwait(false)).Values);
        }

        // ssCpuIdle a 0 e' quasi sempre un agente che non l'ha ancora calcolato, non una CPU al 100%
        if (cpu is null && scalar(SsCpuIdle) is { } idle && idle.AsLong() is > 0 and <= 100 and long spare)
        {
            cpu = (int)(100 - spare);
        }

        if (memory is null && scalar(MemTotalReal) is { } realTotal && scalar(MemAvailReal) is { } available && realTotal.AsLong() > 0)
        {
            long kb = realTotal.AsLong();
            long taken = kb - available.AsLong() - (scalar(MemBuffer)?.AsLong() ?? 0) - (scalar(MemCached)?.AsLong() ?? 0);
            (memory, bytes) = Used(kb * 1024, Math.Max(0, taken) * 1024);
        }

        if (memory is null && session.Failure is null)
        {
            (memory, bytes) = await RamAsync(session, cancellationToken).ConfigureAwait(false);
        }

        return (cpu, memory, bytes);
    }

    /// <summary>La RAM fra gli spazi di HOST-RESOURCES (Windows, MikroTik, chi non ha UCD-SNMP).</summary>
    private static async Task<(int? Memory, long Bytes)> RamAsync(SnmpSession session, CancellationToken cancellationToken)
    {
        Dictionary<int, SnmpValue> types = await ColumnAsync(session, HrStorageType, 128, cancellationToken).ConfigureAwait(false);
        int ram = types.Where(pair => pair.Value.AsText() == HrStorageRam).Select(pair => pair.Key).DefaultIfEmpty(0).First();
        if (ram == 0)
        {
            return (null, 0);
        }

        uint[] Cell(uint[] column) => [.. column, (uint)ram];
        Dictionary<string, SnmpValue> cells = await ScalarsAsync(session, [Cell(HrStorageUnits), Cell(HrStorageSize), Cell(HrStorageUsed)], [Cell(HrStorageUnits), Cell(HrStorageSize), Cell(HrStorageUsed)], cancellationToken).ConfigureAwait(false);
        if (!cells.TryGetValue(Key(Cell(HrStorageUnits)), out SnmpValue units) || !cells.TryGetValue(Key(Cell(HrStorageSize)), out SnmpValue size)
            || !cells.TryGetValue(Key(Cell(HrStorageUsed)), out SnmpValue used))
        {
            return (null, 0);
        }

        long unit = Math.Max(1, units.AsLong());
        return Used(size.AsLong() * unit, used.AsLong() * unit);
    }

    private static (int? Percent, long Total) Used(long total, long used) =>
        total <= 0 ? (null, 0) : ((int)Math.Clamp(Math.Round(100.0 * Math.Clamp(used, 0, total) / total), 0, 100), total);

    private static int? Percent(SnmpValue? value) => value is { } one ? Percent(one.AsLong()) : null;

    private static int? Percent(long value) => value is >= 0 and <= 100 ? (int)value : null;

    private static int? Average(IEnumerable<SnmpValue> values)
    {
        List<long> loads = [.. values.Select(value => value.AsLong()).Where(load => load is >= 0 and <= 100)];
        return loads.Count == 0 ? null : (int)Math.Round(loads.Average());
    }

    // ------------------------------------------------------------------ sensori

    /// <summary>Lo stato di CISCO-ENVMON-MIB: normal, warning, critical, shutdown, notPresent, notFunctioning.</summary>
    private static string CiscoState(long state) => state switch
    {
        1 => "ok",
        2 => "warning",
        3 or 4 => "critical",
        5 => "absent",
        6 => "failed",
        _ => string.Empty
    };

    private static async Task<List<SnmpSensor>> CiscoSensorsAsync(SnmpSession session, CancellationToken cancellationToken)
    {
        List<SnmpSensor> sensors = [];
        Dictionary<int, SnmpValue> names = await ColumnAsync(session, CiscoTemperatureName, 64, cancellationToken).ConfigureAwait(false);
        if (names.Count > 0)
        {
            Dictionary<int, SnmpValue> values = await ColumnAsync(session, CiscoTemperatureValue, 64, cancellationToken).ConfigureAwait(false);
            Dictionary<int, SnmpValue> limits = await ColumnAsync(session, CiscoTemperatureLimit, 64, cancellationToken).ConfigureAwait(false);
            Dictionary<int, SnmpValue> states = await ColumnAsync(session, CiscoTemperatureState, 64, cancellationToken).ConfigureAwait(false);
            foreach ((int index, SnmpValue name) in names.OrderBy(pair => pair.Key))
            {
                string state = states.TryGetValue(index, out SnmpValue s) ? CiscoState(s.AsLong()) : string.Empty;
                if (state == "absent")
                {
                    continue;
                }

                sensors.Add(new SnmpSensor("temperature", name.AsText(), values.TryGetValue(index, out SnmpValue v) ? v.AsLong() : null, "°C", state)
                {
                    High = limits.TryGetValue(index, out SnmpValue l) && l.AsLong() > 0 ? l.AsLong() : null
                });
            }
        }

        foreach ((uint[] nameColumn, uint[] stateColumn, string kind) in new[] { (CiscoFanName, CiscoFanState, "fan"), (CiscoSupplyName, CiscoSupplyState, "power") })
        {
            Dictionary<int, SnmpValue> labels = await ColumnAsync(session, nameColumn, 32, cancellationToken).ConfigureAwait(false);
            if (labels.Count == 0)
            {
                continue;
            }

            Dictionary<int, SnmpValue> states = await ColumnAsync(session, stateColumn, 32, cancellationToken).ConfigureAwait(false);
            foreach ((int index, SnmpValue name) in labels.OrderBy(pair => pair.Key))
            {
                string state = states.TryGetValue(index, out SnmpValue s) ? CiscoState(s.AsLong()) : string.Empty;
                if (state != "absent")
                {
                    sensors.Add(new SnmpSensor(kind, name.AsText(), null, string.Empty, state));
                }
            }
        }

        return sensors;
    }

    /// <summary>
    /// ENTITY-SENSOR-MIB: temperature, ventole, tensioni, correnti, potenze. Valore = grezzo per
    /// 10^(3*(scala-9)) per 10^-precisione. Niente sensori dei moduli ottici (sono tanti e c'e'
    /// la porta per quelli) e niente dBm.
    /// </summary>
    private static async Task<List<SnmpSensor>> EntitySensorsAsync(SnmpSession session, CancellationToken cancellationToken)
    {
        Dictionary<int, SnmpValue> types = await ColumnAsync(session, EntSensorType, 512, cancellationToken).ConfigureAwait(false);
        List<(int Index, string Kind, string Unit)> wanted = [];
        foreach ((int index, SnmpValue type) in types.OrderBy(pair => pair.Key))
        {
            (string kind, string unit) = type.AsLong() switch
            {
                3 or 4 => ("voltage", "V"),
                5 => ("current", "A"),
                6 => ("watts", "W"),
                8 => ("temperature", "°C"),
                10 => ("fan", "rpm"),
                _ => (string.Empty, string.Empty)
            };
            if (kind.Length > 0)
            {
                wanted.Add((index, kind, unit));
            }
        }

        if (wanted.Count == 0)
        {
            return [];
        }

        // i nomi prima: quelli dei moduli ottici si lasciano, e si leggono i valori solo degli altri
        List<uint[]> nameCells = [.. wanted.Take(MostSensors * 4).Select(one => Cell(EntPhysical, EntPhysicalNameColumn, one.Index))];
        Dictionary<string, SnmpValue> names = await ScalarsAsync(session, nameCells, [], cancellationToken).ConfigureAwait(false);
        List<(int Index, string Kind, string Unit, string Name)> kept = [];
        foreach ((int index, string kind, string unit) in wanted.Take(MostSensors * 4))
        {
            string name = names.TryGetValue(Key(Cell(EntPhysical, EntPhysicalNameColumn, index)), out SnmpValue n) ? n.AsText() : string.Empty;
            if (!OpticSensor().IsMatch(name))
            {
                kept.Add((index, kind, unit, name.Length > 0 ? name : L.F(CultureInfo.InvariantCulture, $"Sensore {index}")));
            }
        }

        kept = [.. kept.Take(MostSensors)];
        List<uint[]> cells = [];
        foreach ((int index, _, _, _) in kept)
        {
            for (uint column = 2; column <= 5; column++)
            {
                cells.Add(Cell(EntSensor, column, index));
            }
        }

        Dictionary<string, SnmpValue> values = await ScalarsAsync(session, cells, [], cancellationToken).ConfigureAwait(false);
        List<SnmpSensor> sensors = [];
        foreach ((int index, string kind, string unit, string name) in kept)
        {
            long Value(uint column, long fallback) => values.TryGetValue(Key(Cell(EntSensor, column, index)), out SnmpValue v) ? v.AsLong() : fallback;
            long status = Value(5, 0);
            if (status == 2)
            {
                // "unavailable": il sensore c'e' ma non misura (un alimentatore tolto, una ventola che non c'e')
                continue;
            }

            long raw = Value(4, long.MinValue);
            double? value = raw == long.MinValue ? null
                : raw * Math.Pow(10, 3 * (Value(2, 9) - 9)) * Math.Pow(10, -Math.Clamp(Value(3, 0), -9, 9));
            sensors.Add(new SnmpSensor(kind, name, value is { } v ? Math.Round(v, 2) : null, unit, status switch { 1 => "ok", 3 => "failed", _ => string.Empty }));
        }

        return sensors;
    }

    /// <summary>
    /// MikroTik: la tabella degli indicatori (temperature in °C, ventole in giri, tensioni, correnti e
    /// potenze in decimi), o i valori singoli dei RouterOS di prima. Gli indicatori di stato no:
    /// ogni modello li scrive a modo suo.
    /// </summary>
    private static async Task<List<SnmpSensor>> MikrotikSensorsAsync(SnmpSession session, Func<uint[], SnmpValue?> scalar, CancellationToken cancellationToken)
    {
        List<SnmpSensor> sensors = [];
        Dictionary<int, SnmpValue> names = await ColumnAsync(session, MikrotikGaugeName, 64, cancellationToken).ConfigureAwait(false);
        if (names.Count > 0)
        {
            Dictionary<int, SnmpValue> values = await ColumnAsync(session, MikrotikGaugeValue, 64, cancellationToken).ConfigureAwait(false);
            Dictionary<int, SnmpValue> units = await ColumnAsync(session, MikrotikGaugeUnit, 64, cancellationToken).ConfigureAwait(false);
            foreach ((int index, SnmpValue name) in names.OrderBy(pair => pair.Key))
            {
                if (!values.TryGetValue(index, out SnmpValue value))
                {
                    continue;
                }

                (string kind, string unit, double scale) = (units.TryGetValue(index, out SnmpValue u) ? u.AsLong() : 0) switch
                {
                    1 => ("temperature", "°C", 1.0),
                    2 => ("fan", "rpm", 1.0),
                    3 => ("voltage", "V", 0.1),
                    4 => ("current", "A", 0.1),
                    5 => ("watts", "W", 0.1),
                    _ => (string.Empty, string.Empty, 0.0)
                };
                if (kind.Length > 0)
                {
                    sensors.Add(new SnmpSensor(kind, name.AsText(), Math.Round(value.AsLong() * scale, 1), unit, string.Empty));
                }
            }

            return sensors;
        }

        void Add(uint[] oid, string kind, string name, string unit, double scale)
        {
            if (scalar(oid) is { } value && value.AsLong() != 0)
            {
                sensors.Add(new SnmpSensor(kind, name, Math.Round(value.AsLong() * scale, 1), unit, string.Empty));
            }
        }

        Add(MikrotikTemperature, "temperature", "temperature", "°C", 0.1);
        Add(MikrotikCpuTemperature, "temperature", "cpu-temperature", "°C", 0.1);
        Add(MikrotikVoltage, "voltage", "voltage", "V", 0.1);
        Add(MikrotikFan1, "fan", "fan1-speed", "rpm", 1.0);
        Add(MikrotikFan2, "fan", "fan2-speed", "rpm", 1.0);
        return sensors;
    }

    /// <summary>Synology: lo stato del sistema, la temperatura, l'alimentazione e le ventole (1 normale, 2 guasto).</summary>
    private static List<SnmpSensor> SynologySensors(Func<uint[], SnmpValue?> scalar)
    {
        static string State(SnmpValue value) => value.AsLong() switch { 1 => "ok", 2 => "failed", _ => string.Empty };
        List<SnmpSensor> sensors = [];
        if (scalar(SynologyTemperature) is { } celsius && celsius.AsLong() > 0)
        {
            string state = scalar(SynologySystemStatus) is { } system && system.AsLong() == 2 ? "failed" : string.Empty;
            sensors.Add(new SnmpSensor("temperature", L.T("Sistema"), celsius.AsLong(), "°C", state));
        }
        else if (scalar(SynologySystemStatus) is { } system)
        {
            sensors.Add(new SnmpSensor("system", L.T("Sistema"), null, string.Empty, State(system)));
        }

        if (scalar(SynologyPowerStatus) is { } power)
        {
            sensors.Add(new SnmpSensor("power", L.T("Alimentazione"), null, string.Empty, State(power)));
        }

        if (scalar(SynologySystemFan) is { } systemFan)
        {
            sensors.Add(new SnmpSensor("fan", L.T("Ventola di sistema"), null, string.Empty, State(systemFan)));
        }

        if (scalar(SynologyCpuFan) is { } cpuFan)
        {
            sensors.Add(new SnmpSensor("fan", L.T("Ventola della CPU"), null, string.Empty, State(cpuFan)));
        }

        return sensors;
    }

    /// <summary>QNAP: la temperatura della CPU e del sistema (numeri o testi "45 C/113 F") e le ventole in giri.</summary>
    private static async Task<List<SnmpSensor>> QnapSensorsAsync(SnmpSession session, Func<uint[], SnmpValue?> scalar, CancellationToken cancellationToken)
    {
        List<SnmpSensor> sensors = [];
        void Add(uint[] extended, uint[] text, string name)
        {
            long celsius = scalar(extended) is { } number ? number.AsLong() : scalar(text) is { } words ? FirstNumber(words.AsText()) : 0;
            if (celsius is > 0 and < 150)
            {
                sensors.Add(new SnmpSensor("temperature", name, celsius, "°C", string.Empty));
            }
        }

        Add(QnapCpuTemperatureEx, QnapCpuTemperature, "CPU");
        Add(QnapSystemTemperatureEx, QnapSystemTemperature, L.T("Sistema"));
        Dictionary<int, SnmpValue> fans = await ColumnAsync(session, QnapFanNameEx, 16, cancellationToken).ConfigureAwait(false);
        if (fans.Count > 0)
        {
            Dictionary<int, SnmpValue> speeds = await ColumnAsync(session, QnapFanSpeedEx, 16, cancellationToken).ConfigureAwait(false);
            foreach ((int index, SnmpValue name) in fans.OrderBy(pair => pair.Key))
            {
                sensors.Add(new SnmpSensor("fan", name.AsText(), speeds.TryGetValue(index, out SnmpValue rpm) ? rpm.AsLong() : null, "rpm", string.Empty));
            }
        }

        return sensors;
    }

    /// <summary>La cella di una tabella: la colonna e l'indice dopo la tabella.</summary>
    private static uint[] Cell(uint[] table, uint column, int index) => [.. table, column, (uint)index];

    // ------------------------------------------------------------------ PoE

    /// <summary>
    /// Il budget PoE (la somma dei gruppi: watt disponibili e usati) e lo stato PoE di ogni porta. La
    /// porta del MIB e' il numero della presa sul frontale: si lega all'ifIndex solo con un gruppo
    /// (con piu' unita' in stack i numeri si ripetono).
    /// </summary>
    private static async Task<(SnmpPoe? Poe, Dictionary<int, string> Ports)> PoeAsync(
        SnmpSession session, List<SnmpPort> ports, List<SnmpInterface> interfaces, CancellationToken cancellationToken)
    {
        Dictionary<int, SnmpValue> power = await ColumnAsync(session, PethMainPower, 16, cancellationToken).ConfigureAwait(false);
        if (power.Count == 0)
        {
            return (null, []);
        }

        Dictionary<int, SnmpValue> status = await ColumnAsync(session, PethMainStatus, 16, cancellationToken).ConfigureAwait(false);
        Dictionary<int, SnmpValue> used = await ColumnAsync(session, PethMainConsumption, 16, cancellationToken).ConfigureAwait(false);
        double budget = power.Values.Sum(value => (double)Math.Max(0, value.AsLong()));
        double consumption = used.Values.Sum(value => (double)Math.Max(0, value.AsLong()));
        string state = status.Values.Any(value => value.AsLong() == 3) ? "faulty"
            : status.Values.Any(value => value.AsLong() == 1) ? "on"
            : status.Count > 0 ? "off" : string.Empty;
        SnmpPoe poe = new(budget, consumption, state);

        List<(uint[] Index, SnmpValue Value)> detection = await RowsAsync(session, PethPortDetection, 512, cancellationToken).ConfigureAwait(false);
        Dictionary<int, string> states = [];
        if (detection.Select(row => row.Index.Length == 2 ? row.Index[0] : 0).Distinct().Count() != 1)
        {
            return (poe, states);
        }

        Dictionary<int, int> copper = ports.Where(port => port.Kind == "rj45" && port.IfIndex > 0).GroupBy(port => port.Number).ToDictionary(group => group.Key, group => group.First().IfIndex);
        HashSet<int> known = [.. interfaces.Select(one => one.Index)];
        foreach ((uint[] index, SnmpValue value) in detection)
        {
            int number = (int)Math.Min(index[1], int.MaxValue);
            int ifIndex = copper.Count > 0 ? copper.GetValueOrDefault(number) : known.Contains(number) ? number : 0;
            string port = value.AsLong() switch
            {
                1 => "off",
                2 => "searching",
                3 => "on",
                4 or 6 => "fault",
                5 => "test",
                _ => string.Empty
            };
            if (ifIndex > 0 && port.Length > 0)
            {
                states[ifIndex] = port;
            }
        }

        return (poe, states);
    }

    /// <summary>I sensori dei moduli ottici (SFP, XFP) e delle porte: "Te1/1/1 Module Temperature Sensor", "GigabitEthernet1/0/49 Transceiver Voltage".</summary>
    [GeneratedRegex(@"transceiver|\bsfp|\bxfp|\bqsfp|ethernet\s*\d|\b(?:gi|te|tw|fo|hu|xe|ge|et|eth)[\-]?\d+/\d", RegexOptions.IgnoreCase)]
    private static partial Regex OpticSensor();
}
