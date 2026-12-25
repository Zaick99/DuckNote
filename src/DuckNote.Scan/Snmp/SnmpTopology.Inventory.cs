using System.Globalization;
using System.Text.RegularExpressions;

namespace DuckNote.Scan.Snmp;

/// <summary>
/// Chi e' l'apparato: marca, modello, seriale, firmware e tipo. Le fonti, dalla piu' precisa:
/// il catalogo (UniFi), l'inventario (ENTITY-MIB: lo chassis), i MIB delle marche (Synology,
/// MikroTik, UniFi, APC), l'UPS (UPS-MIB), la stampante (Printer-MIB), il sysDescr; per i
/// Ubiquiti che rispondono come Linux qualunque anche la loro scoperta (UDP 10001).
/// </summary>
public static partial class SnmpTopology
{
    private static readonly uint[] SysServices = SnmpPdu.Oid("1.3.6.1.2.1.1.7.0");
    private static readonly uint[] LldpLocSysCapEnabled = SnmpPdu.Oid("1.0.8802.1.1.2.1.3.6.0");

    // ENTITY-MIB: la classe di ogni pezzo, lo chassis, le porte e la loro interfaccia
    private static readonly uint[] EntPhysicalClass = SnmpPdu.Oid("1.3.6.1.2.1.47.1.1.1.1.5");
    private static readonly uint[] EntPhysical = SnmpPdu.Oid("1.3.6.1.2.1.47.1.1.1.1");
    private static readonly uint[] EntAliasMappingIdentifier = SnmpPdu.Oid("1.3.6.1.2.1.47.1.3.2.1.2");
    private static readonly uint[] IfIndexColumn = SnmpPdu.Oid("1.3.6.1.2.1.2.2.1.1");
    private static readonly uint[] IfConnectorPresent = SnmpPdu.Oid("1.3.6.1.2.1.31.1.1.1.17");

    // UPS-MIB (RFC 1628)
    private static readonly uint[] UpsManufacturer = SnmpPdu.Oid("1.3.6.1.2.1.33.1.1.1.0");
    private static readonly uint[] UpsModel = SnmpPdu.Oid("1.3.6.1.2.1.33.1.1.2.0");
    private static readonly uint[] UpsSoftware = SnmpPdu.Oid("1.3.6.1.2.1.33.1.1.3.0");
    private static readonly uint[] UpsBatteryStatus = SnmpPdu.Oid("1.3.6.1.2.1.33.1.2.1.0");
    private static readonly uint[] UpsMinutes = SnmpPdu.Oid("1.3.6.1.2.1.33.1.2.3.0");
    private static readonly uint[] UpsCharge = SnmpPdu.Oid("1.3.6.1.2.1.33.1.2.4.0");
    private static readonly uint[] UpsOutputSource = SnmpPdu.Oid("1.3.6.1.2.1.33.1.4.1.0");
    private static readonly uint[] UpsOutputLoad = SnmpPdu.Oid("1.3.6.1.2.1.33.1.4.4.1.5.1");
    private static readonly uint[] UpsOutputVa = SnmpPdu.Oid("1.3.6.1.2.1.33.1.9.5.0");
    private static readonly uint[] UpsSecondsOnBattery = SnmpPdu.Oid("1.3.6.1.2.1.33.1.2.2.0");
    private static readonly uint[] UpsBatteryTemperature = SnmpPdu.Oid("1.3.6.1.2.1.33.1.2.7.0");
    private static readonly uint[] UpsInputVoltage = SnmpPdu.Oid("1.3.6.1.2.1.33.1.3.3.1.3.1");
    private static readonly uint[] UpsOutputVoltage = SnmpPdu.Oid("1.3.6.1.2.1.33.1.4.4.1.2.1");
    private static readonly uint[] UpsOutputPower = SnmpPdu.Oid("1.3.6.1.2.1.33.1.4.4.1.4.1");
    private static readonly uint[] UpsAlarmsPresent = SnmpPdu.Oid("1.3.6.1.2.1.33.1.6.1.0");
    private static readonly uint[] UpsAlarmDescr = SnmpPdu.Oid("1.3.6.1.2.1.33.1.6.2.1.2");
    private static readonly uint[] UpsTestResult = SnmpPdu.Oid("1.3.6.1.2.1.33.1.7.3.0");
    private const string UpsWellKnownAlarm = "1.3.6.1.2.1.33.1.6.3.";

    // APC PowerNet-MIB
    private static readonly uint[] ApcModel = SnmpPdu.Oid("1.3.6.1.4.1.318.1.1.1.1.1.1.0");
    private static readonly uint[] ApcFirmware = SnmpPdu.Oid("1.3.6.1.4.1.318.1.1.1.1.2.1.0");
    private static readonly uint[] ApcSerial = SnmpPdu.Oid("1.3.6.1.4.1.318.1.1.1.1.2.3.0");
    private static readonly uint[] ApcCapacity = SnmpPdu.Oid("1.3.6.1.4.1.318.1.1.1.2.2.1.0");
    private static readonly uint[] ApcRuntime = SnmpPdu.Oid("1.3.6.1.4.1.318.1.1.1.2.2.3.0");
    private static readonly uint[] ApcOutputStatus = SnmpPdu.Oid("1.3.6.1.4.1.318.1.1.1.4.1.1.0");
    private static readonly uint[] ApcLoad = SnmpPdu.Oid("1.3.6.1.4.1.318.1.1.1.4.2.3.0");
    private static readonly uint[] ApcBatteryStatus = SnmpPdu.Oid("1.3.6.1.4.1.318.1.1.1.2.1.1.0");
    private static readonly uint[] ApcTimeOnBattery = SnmpPdu.Oid("1.3.6.1.4.1.318.1.1.1.2.1.2.0");
    private static readonly uint[] ApcBatteryTemperature = SnmpPdu.Oid("1.3.6.1.4.1.318.1.1.1.2.2.2.0");
    private static readonly uint[] ApcReplaceBattery = SnmpPdu.Oid("1.3.6.1.4.1.318.1.1.1.2.2.4.0");
    private static readonly uint[] ApcInputVoltage = SnmpPdu.Oid("1.3.6.1.4.1.318.1.1.1.3.2.1.0");
    private static readonly uint[] ApcOutputVoltage = SnmpPdu.Oid("1.3.6.1.4.1.318.1.1.1.4.2.1.0");
    private static readonly uint[] ApcTestResult = SnmpPdu.Oid("1.3.6.1.4.1.318.1.1.1.7.2.3.0");

    // Printer-MIB e HOST-RESOURCES-MIB (la stampante e' di solito il dispositivo 1)
    private static readonly uint[] PrinterSerial = SnmpPdu.Oid("1.3.6.1.2.1.43.5.1.1.17.1");
    private static readonly uint[] PrinterName = SnmpPdu.Oid("1.3.6.1.2.1.43.5.1.1.16.1");
    private static readonly uint[] HrDeviceType = SnmpPdu.Oid("1.3.6.1.2.1.25.3.2.1.2.1");
    private static readonly uint[] HrDeviceDescr = SnmpPdu.Oid("1.3.6.1.2.1.25.3.2.1.3.1");
    private const string HrDevicePrinter = "1.3.6.1.2.1.25.3.1.5";

    // Synology, MikroTik, UniFi (access point)
    private static readonly uint[] SynologyModel = SnmpPdu.Oid("1.3.6.1.4.1.6574.1.5.1.0");
    private static readonly uint[] SynologySerial = SnmpPdu.Oid("1.3.6.1.4.1.6574.1.5.2.0");
    private static readonly uint[] SynologyVersion = SnmpPdu.Oid("1.3.6.1.4.1.6574.1.5.3.0");
    private static readonly uint[] MikroTikSerial = SnmpPdu.Oid("1.3.6.1.4.1.14988.1.1.7.3.0");
    private static readonly uint[] MikroTikFirmware = SnmpPdu.Oid("1.3.6.1.4.1.14988.1.1.7.4.0");
    private static readonly uint[] MikroTikBoard = SnmpPdu.Oid("1.3.6.1.4.1.14988.1.1.7.8.0");
    private static readonly uint[] MikroTikVersion = SnmpPdu.Oid("1.3.6.1.4.1.14988.1.1.4.4.0");
    private static readonly uint[] UnifiApModel = SnmpPdu.Oid("1.3.6.1.4.1.41112.1.6.3.3.0");
    private static readonly uint[] UnifiApVersion = SnmpPdu.Oid("1.3.6.1.4.1.41112.1.6.3.6.0");

    /// <summary>I nomi delle capacita' LLDP (LldpSystemCapabilitiesMap), nell'ordine dei bit.</summary>
    private static readonly string[] LldpCapabilityNames = ["other", "repeater", "bridge", "ap", "router", "phone", "docsis", "station"];

    /// <summary>Quello che si e' saputo dell'apparato oltre al gruppo system.</summary>
    private sealed class Inventory
    {
        public int Services { get; set; }

        public List<string> Capabilities { get; } = [];

        public string Vendor { get; set; } = string.Empty;

        public string Model { get; set; } = string.Empty;

        public string Serial { get; set; } = string.Empty;

        public string Firmware { get; set; } = string.Empty;

        public string Kind { get; set; } = string.Empty;

        public bool Printer { get; set; }

        public SnmpUps? Ups { get; set; }

        public DeviceModel? Catalog { get; set; }

        public List<EntityPort> EntityPorts { get; } = [];

        public Dictionary<int, bool> Connectors { get; } = [];
    }

    /// <summary>
    /// L'inventario: i valori singoli (una o due richieste), lo chassis e le porte di ENTITY-MIB,
    /// i connettori, poi il riconoscimento (catalogo, scoperta Ubiquiti) e il tipo.
    /// </summary>
    private static async Task<Inventory> InventoryAsync(
        SnmpSession session, IReadOnlyList<SnmpBinding> system, List<SnmpInterface> interfaces, SnmpReadOptions options, string address, CancellationToken cancellationToken)
    {
        Inventory found = new();
        string objectId = Text(system, SysObjectId);
        string description = Text(system, SysDescr);
        string sysName = Text(system, SysName);
        int enterprise = SnmpDevices.EnterpriseOf(objectId);
        string textVendor = VendorFromText.Identify(description);

        // i valori singoli: tutti insieme in v2c e v3 (quelli che mancano costano niente), pochi e uno alla volta in v1
        List<uint[]> wanted = [SysServices, LldpLocSysCapEnabled, UpsManufacturer, UpsModel, UpsSoftware, UpsBatteryStatus, UpsMinutes, UpsCharge, UpsOutputSource, UpsOutputLoad, UpsOutputVa,
            UpsSecondsOnBattery, UpsBatteryTemperature, UpsInputVoltage, UpsOutputVoltage, UpsOutputPower, UpsAlarmsPresent, UpsTestResult,
            PrinterSerial, PrinterName, HrDeviceType, HrDeviceDescr, SynologyModel, SynologySerial, SynologyVersion, UnifiApModel, UnifiApVersion];
        List<uint[]> few = [SysServices];
        if (enterprise == 14988)
        {
            wanted.AddRange([MikroTikSerial, MikroTikFirmware, MikroTikBoard, MikroTikVersion]);
            few.AddRange([MikroTikSerial, MikroTikBoard, MikroTikVersion]);
        }

        if (enterprise == 318)
        {
            uint[][] apc = [ApcModel, ApcFirmware, ApcSerial, ApcCapacity, ApcRuntime, ApcOutputStatus, ApcLoad,
                ApcBatteryStatus, ApcTimeOnBattery, ApcBatteryTemperature, ApcReplaceBattery, ApcInputVoltage, ApcOutputVoltage, ApcTestResult];
            wanted.AddRange(apc);
            few.AddRange(apc);
        }

        if (UpsText().IsMatch(description) || enterprise is 534 or 705 or 3808 or 935 or 5491)
        {
            few.AddRange([UpsManufacturer, UpsModel, UpsSoftware, UpsBatteryStatus, UpsMinutes, UpsCharge, UpsOutputSource, UpsOutputLoad, UpsOutputVa,
                UpsSecondsOnBattery, UpsBatteryTemperature, UpsInputVoltage, UpsOutputVoltage, UpsOutputPower, UpsAlarmsPresent, UpsTestResult]);
        }

        if (textVendor == "Synology")
        {
            few.AddRange([SynologyModel, SynologySerial, SynologyVersion]);
        }

        if (PrinterText().IsMatch(description) || enterprise is 11 or 2435 or 1602 or 367 or 253 or 1347 or 18334 or 1248 or 641)
        {
            few.AddRange([PrinterSerial, PrinterName, HrDeviceType, HrDeviceDescr]);
        }

        Dictionary<string, SnmpValue> values = await ScalarsAsync(session, wanted, few, cancellationToken).ConfigureAwait(false);
        found.Services = values.TryGetValue(Key(SysServices), out SnmpValue services) ? (int)services.AsLong() : 0;
        if (values.TryGetValue(Key(LldpLocSysCapEnabled), out SnmpValue capabilities))
        {
            found.Capabilities.AddRange(LldpCapabilities(capabilities));
        }

        // ENTITY-MIB: lo chassis (marca, modello, seriale, firmware) e le porte con la loro interfaccia
        (string Vendor, string Model, string Serial, string Firmware) chassis = await EntityAsync(session, found, options, cancellationToken).ConfigureAwait(false);

        // i connettori: solo se ci sono interfacce Ethernet da distinguere
        if (interfaces.Count(one => one.Type == 6) > 1)
        {
            foreach ((int index, SnmpValue value) in await ColumnAsync(session, IfConnectorPresent, options.MostInterfaces, cancellationToken).ConfigureAwait(false))
            {
                found.Connectors[index] = value.AsLong() == 1;
            }
        }

        found.Ups = UpsFrom(values);
        if (found.Ups is { } alarmed && values.TryGetValue(Key(UpsAlarmsPresent), out SnmpValue present) && present.AsLong() > 0)
        {
            found.Ups = WithAlarms(alarmed, await ColumnAsync(session, UpsAlarmDescr, 32, cancellationToken).ConfigureAwait(false));
        }

        string printerModel = PrinterFrom(values, out bool printer, out string printerSerial);
        found.Printer = printer;

        // la marca: dal sysObjectID, dall'inventario, dal testo, dal MAC (l'OUI delle interfacce)
        string vendor = SnmpDevices.VendorOf(objectId);
        if (vendor.Length == 0)
        {
            vendor = VendorFromText.Identify(chassis.Vendor) is { Length: > 0 } fromChassis ? fromChassis : textVendor;
        }

        string macVendor = string.Empty;
        if (options.Vendors is { } lookup)
        {
            foreach (SnmpInterface one in interfaces.Where(one => one.Mac.Length > 0 && one.Mac != "00:00:00:00:00:00").Take(8))
            {
                macVendor = VendorFromText.Identify(lookup.Describe(one.Mac));
                if (macVendor.Length > 0)
                {
                    break;
                }
            }
        }

        if (vendor.Length == 0 && macVendor == "Ubiquiti")
        {
            vendor = macVendor;
        }

        string Value(uint[] oid) => values.TryGetValue(Key(oid), out SnmpValue value) && value.Type == SnmpValue.OctetString ? value.AsText(80) : string.Empty;
        string unifiModel = Value(UnifiApModel);
        string synologyModel = Value(SynologyModel);
        string mikrotikBoard = Value(MikroTikBoard);

        // i MIB delle marche dicono la marca anche quando il sysObjectID e' quello di net-snmp
        if (vendor.Length == 0)
        {
            vendor = synologyModel.Length > 0 ? "Synology" : unifiModel.Length > 0 ? "Ubiquiti" : string.Empty;
        }

        // il catalogo: da quello che dice l'apparato (sysDescr, nome, inventario), poi dalla scheda della mappa; poi la scoperta Ubiquiti
        DeviceModel? model = SnmpDevices.Find(vendor, description, sysName, chassis.Model, unifiModel, options.ModelHint);
        bool ubiquiti = vendor == "Ubiquiti" || macVendor == "Ubiquiti" || (vendor.Length == 0 && model is not null);
        UbiquitiInfo? discovered = null;
        if (model is null && ubiquiti && options.Ubiquiti is { } ask)
        {
            discovered = await ask(address, cancellationToken).ConfigureAwait(false);
            if (discovered is not null)
            {
                model = SnmpDevices.Find("Ubiquiti", discovered.Texts);
            }
        }

        if (ubiquiti && vendor.Length == 0)
        {
            vendor = "Ubiquiti";
        }

        model ??= SnmpDevices.FromShape(vendor, interfaces);
        found.Catalog = model;

        found.Vendor = vendor.Length > 0 ? vendor
            : found.Ups is { Vendor.Length: > 0 } ups ? VendorFromText.Identify(ups.Vendor) is { Length: > 0 } upsVendor ? upsVendor : ups.Vendor
            : string.Empty;
        found.Model = First(
            model?.Model,
            discovered is null ? null : First(discovered.Model, discovered.ShortModel, discovered.Platform),
            chassis.Model,
            synologyModel,
            mikrotikBoard,
            unifiModel,
            found.Ups?.Model,
            printerModel,
            SnmpDevices.ModelOf(description));
        found.Serial = First(chassis.Serial, Value(SynologySerial), Value(MikroTikSerial), found.Ups is null ? null : Value(ApcSerial), printerSerial);
        found.Firmware = First(
            chassis.Firmware,
            Value(SynologyVersion),
            Value(MikroTikVersion),
            Value(UnifiApVersion),
            discovered?.Version,
            found.Ups?.Firmware,
            SnmpDevices.FirmwareOf(description),
            Value(MikroTikFirmware));

        int physical = interfaces.Count(one => one.Type is 6 or 62 or 69 or 117 && !SnmpPorts.IsSubinterface(one.Name) && !SnmpPorts.IsVirtual(one));
        found.Kind = SnmpDevices.KindOf(model, found.Vendor, $"{description} {found.Model}", found.Capabilities, found.Services, found.Printer, found.Ups is not null, physical);
        return found;
    }

    /// <summary>
    /// Lo chassis e le porte dell'inventario. Lo chassis e' il primo pezzo di classe 3 (in uno
    /// stack, il primo switch); le porte sono quelli di classe 10, con la loro interfaccia nella
    /// tabella degli alias (entAliasMappingIdentifier = ifIndex.N).
    /// </summary>
    private static async Task<(string Vendor, string Model, string Serial, string Firmware)> EntityAsync(SnmpSession session, Inventory found, SnmpReadOptions options, CancellationToken cancellationToken)
    {
        Dictionary<int, SnmpValue> classes = await ColumnAsync(session, EntPhysicalClass, options.MostEntities, cancellationToken).ConfigureAwait(false);
        if (classes.Count == 0)
        {
            return (string.Empty, string.Empty, string.Empty, string.Empty);
        }

        (string Vendor, string Model, string Serial, string Firmware) chassis = (string.Empty, string.Empty, string.Empty, string.Empty);
        int first = classes.Where(pair => pair.Value.AsLong() == 3).Select(pair => pair.Key).DefaultIfEmpty(0).Min();
        if (first > 0)
        {
            uint at = (uint)first;
            uint[] Column(uint column) => [.. EntPhysical, column, at];
            IReadOnlyList<SnmpBinding>? row = await session.GetAsync([Column(2), Column(8), Column(9), Column(10), Column(11), Column(12), Column(13)], cancellationToken).ConfigureAwait(false);
            if (row is not null)
            {
                string Cell(uint column) => Find(row, Column(column)) is { IsMissing: false } value ? value.AsText(80) : string.Empty;
                string descr = Cell(2);
                string modelName = Cell(13);
                chassis = (
                    Cell(12),
                    modelName.Length > 0 && !Placeholder().IsMatch(modelName) ? modelName : descr.Length is > 0 and <= 60 ? descr : string.Empty,
                    Placeholder().IsMatch(Cell(11)) ? string.Empty : Cell(11),
                    First(Cell(10), Cell(9)));
            }
        }

        if (classes.Any(pair => pair.Value.AsLong() == 10))
        {
            HashSet<int> ports = [.. classes.Where(pair => pair.Value.AsLong() == 10).Select(pair => pair.Key)];
            foreach ((uint[] index, SnmpValue value) in await RowsAsync(session, EntAliasMappingIdentifier, options.MostEntities, cancellationToken).ConfigureAwait(false))
            {
                if (index.Length >= 1 && index[0] <= int.MaxValue && ports.Contains((int)index[0]) && value.Type == SnmpValue.ObjectId)
                {
                    uint[] target = SnmpPdu.DecodeOid(value.Raw);
                    if (target.Length == IfIndexColumn.Length + 1 && SnmpPdu.StartsWith(target, IfIndexColumn) && target[^1] is > 0 and <= int.MaxValue)
                    {
                        found.EntityPorts.Add(new EntityPort((int)target[^1], string.Empty, string.Empty));
                    }
                }
            }
        }

        return chassis;
    }

    /// <summary>
    /// I valori singoli. In v2c e v3 una richiesta ogni venti (chi non ha un oggetto risponde
    /// "manca" per quello); se l'agente rifiuta tutta la richiesta, o parla solo v1 (dove un
    /// oggetto che manca fa fallire la richiesta intera), uno alla volta e solo i pochi che servono.
    /// </summary>
    private static async Task<Dictionary<string, SnmpValue>> ScalarsAsync(SnmpSession session, List<uint[]> wanted, List<uint[]> few, CancellationToken cancellationToken)
    {
        Dictionary<string, SnmpValue> values = new(StringComparer.Ordinal);
        void Keep(IReadOnlyList<SnmpBinding> bindings)
        {
            foreach (SnmpBinding binding in bindings.Where(binding => !binding.Value.IsMissing))
            {
                values[SnmpPdu.Format(binding.Oid)] = binding.Value;
            }
        }

        if (session.Version != SnmpPdu.Version1)
        {
            bool refused = false;
            foreach (uint[][] chunk in wanted.DistinctBy(Key).Chunk(20))
            {
                IReadOnlyList<SnmpBinding>? got = await session.GetAsync(chunk, cancellationToken).ConfigureAwait(false);
                if (got is not null)
                {
                    Keep(got);
                }
                else if (session.Failure is not null)
                {
                    return values;
                }
                else
                {
                    refused = true;
                }
            }

            if (!refused)
            {
                return values;
            }
        }

        foreach (uint[] oid in few.DistinctBy(Key).Where(oid => !values.ContainsKey(Key(oid))))
        {
            IReadOnlyList<SnmpBinding>? got = await session.GetAsync([oid], cancellationToken).ConfigureAwait(false);
            if (got is not null)
            {
                Keep(got);
            }
            else if (session.Failure is not null)
            {
                break;
            }
        }

        return values;
    }

    /// <summary>L'UPS: da UPS-MIB (lo standard) o dal MIB di APC. Null se l'apparato non e' un UPS.</summary>
    private static SnmpUps? UpsFrom(Dictionary<string, SnmpValue> values)
    {
        string Text(uint[] oid) => values.TryGetValue(Key(oid), out SnmpValue value) && value.Type == SnmpValue.OctetString ? value.AsText(60) : string.Empty;
        long Number(uint[] oid) => values.TryGetValue(Key(oid), out SnmpValue value) && value.Type != SnmpValue.OctetString ? value.AsLong() : -1;
        // i valori che possono anche essere negativi o zero: null se non ci sono
        long? Maybe(uint[] oid) => values.TryGetValue(Key(oid), out SnmpValue value) && value.Type != SnmpValue.OctetString ? value.AsLong() : null;
        int Volts(uint[] oid) => Maybe(oid) is >= 1 and <= 1000 and var volts ? (int)volts : -1;
        int Celsius(uint[] oid) => Maybe(oid) is >= -40 and <= 150 and var celsius ? (int)celsius : -1;

        string apcModel = Text(ApcModel);
        if (apcModel.Length > 0)
        {
            long ticks = Number(ApcRuntime);
            long away = Number(ApcTimeOnBattery);
            return new SnmpUps(
                "APC",
                apcModel,
                Text(ApcFirmware),
                VoltAmps(apcModel),
                Clamp(Number(ApcCapacity), 100),
                ticks >= 0 ? (int)Math.Min(ticks / 6000, 10_000) : -1,
                Number(ApcOutputStatus) == 3,
                Clamp(Number(ApcLoad), 1000))
            {
                Battery = Number(ApcBatteryStatus) switch { 2 => "ok", 3 => "low", 4 => "fault", 5 => "absent", _ => string.Empty },
                Replace = Number(ApcReplaceBattery) == 2,
                Source = ApcSource(Number(ApcOutputStatus)),
                Celsius = Celsius(ApcBatteryTemperature),
                InputVolts = Volts(ApcInputVoltage),
                OutputVolts = Volts(ApcOutputVoltage),
                SecondsOnBattery = away >= 0 ? (int)Math.Min(away / 100, int.MaxValue) : -1,
                Test = Number(ApcTestResult) switch { 1 => "pass", 2 => "failed", 4 => "running", _ => string.Empty },
            };
        }

        string model = Text(UpsModel);
        long status = Number(UpsBatteryStatus);
        if (model.Length == 0 && status < 0 && Number(UpsCharge) < 0)
        {
            return null;
        }

        long va = Number(UpsOutputVa);
        long seconds = Number(UpsSecondsOnBattery);
        return new SnmpUps(
            Text(UpsManufacturer),
            model,
            Text(UpsSoftware),
            va > 0 ? (int)Math.Min(va, 1_000_000) : VoltAmps(model),
            Clamp(Number(UpsCharge), 100),
            Number(UpsMinutes) is >= 0 and var minutes ? (int)Math.Min(minutes, 10_000) : -1,
            Number(UpsOutputSource) == 5,
            Clamp(Number(UpsOutputLoad), 1000))
        {
            Battery = status switch { 2 => "ok", 3 => "low", 4 => "depleted", _ => string.Empty },
            Source = Number(UpsOutputSource) switch { 2 => "off", 3 => "line", 4 => "bypass", 5 => "battery", 6 => "boost", 7 => "trim", _ => string.Empty },
            Celsius = Celsius(UpsBatteryTemperature),
            InputVolts = Volts(UpsInputVoltage),
            OutputVolts = Volts(UpsOutputVoltage),
            Watts = Number(UpsOutputPower) is > 0 and var watts ? (int)Math.Min(watts, 1_000_000) : -1,
            SecondsOnBattery = seconds >= 0 ? (int)Math.Min(seconds, int.MaxValue) : -1,
            Test = Number(UpsTestResult) switch { 1 => "pass", 2 => "warning", 3 => "failed", 5 => "running", _ => string.Empty },
        };
    }

    /// <summary>Da dove arriva la corrente secondo APC (upsBasicOutputStatus).</summary>
    private static string ApcSource(long status) => status switch
    {
        2 or 14 => "line",
        3 => "battery",
        4 => "boost",
        6 or 9 or 10 => "bypass",
        12 => "trim",
        13 => "eco",
        15 => "test",
        5 or 7 or 8 or 11 => "off",
        _ => string.Empty,
    };

    /// <summary>
    /// Gli allarmi accesi di UPS-MIB (la tabella upsAlarmTable, ogni riga l'OID di un allarme
    /// noto): detti in italiano, senza doppioni. «Batteria guasta» vuol dire da sostituire;
    /// «a batteria» e «prova in corso» li dicono gia' la fonte e la prova.
    /// </summary>
    private static SnmpUps WithAlarms(SnmpUps ups, Dictionary<int, SnmpValue> rows)
    {
        List<string> alarms = [];
        bool replace = ups.Replace;
        string source = ups.Source;
        foreach (SnmpValue value in rows.OrderBy(row => row.Key).Select(row => row.Value))
        {
            string oid = value.AsText(80);
            if (!oid.StartsWith(UpsWellKnownAlarm, StringComparison.Ordinal)
                || !int.TryParse(oid.AsSpan(UpsWellKnownAlarm.Length), NumberStyles.None, CultureInfo.InvariantCulture, out int alarm))
            {
                continue;
            }

            replace |= alarm == 1;
            if (alarm == 2 && source.Length == 0)
            {
                source = "battery";
            }

            string text = UpsAlarmText(alarm);
            if (text.Length > 0 && !alarms.Contains(text))
            {
                alarms.Add(text);
            }
        }

        return ups with { Alarms = alarms, Replace = replace, Source = source, OnBattery = ups.OnBattery || source == "battery" };
    }

    private static string UpsAlarmText(int alarm) => alarm switch
    {
        1 => L.T("Batteria da sostituire"),
        3 => L.T("Batteria scarica"),
        4 => L.T("Batteria esaurita"),
        5 => L.T("Temperatura fuori norma"),
        6 => L.T("Corrente in ingresso fuori norma"),
        7 => L.T("Uscita fuori norma"),
        8 => L.T("Sovraccarico"),
        9 => L.T("In bypass"),
        10 => L.T("Bypass fuori norma"),
        11 or 14 => L.T("Uscita spenta"),
        12 or 15 => L.T("UPS spento"),
        13 => L.T("Caricabatterie guasto"),
        16 => L.T("Ventola guasta"),
        17 => L.T("Fusibile guasto"),
        18 => L.T("Guasto"),
        19 => L.T("Prova della batteria fallita"),
        20 => L.T("Comunicazione con l'UPS persa"),
        21 => L.T("In attesa della corrente"),
        22 => L.T("Spegnimento in arrivo"),
        23 => L.T("Spegnimento imminente"),
        _ => string.Empty,
    };

    /// <summary>La stampante: Printer-MIB o il dispositivo 1 di tipo stampante. Il modello e il seriale.</summary>
    private static string PrinterFrom(Dictionary<string, SnmpValue> values, out bool printer, out string serial)
    {
        string Text(uint[] oid) => values.TryGetValue(Key(oid), out SnmpValue value) && value.Type == SnmpValue.OctetString ? value.AsText(80) : string.Empty;
        bool typed = values.TryGetValue(Key(HrDeviceType), out SnmpValue type) && type.Type == SnmpValue.ObjectId && type.AsText() == HrDevicePrinter;
        serial = Text(PrinterSerial);
        string name = Text(PrinterName);
        printer = typed || serial.Length > 0 || name.Length > 0;
        return printer ? First(typed ? Text(HrDeviceDescr) : null, name) : string.Empty;
    }

    /// <summary>Le capacita' LLDP da una mappa di bit (BITS: il primo bit e' il piu' alto del primo byte).</summary>
    internal static List<string> LldpCapabilities(SnmpValue value)
    {
        List<string> names = [];
        if (value.Type != SnmpValue.OctetString)
        {
            return names;
        }

        for (int bit = 0; bit < LldpCapabilityNames.Length && bit / 8 < value.Raw.Length; bit++)
        {
            if ((value.Raw[bit / 8] & (0x80 >> (bit % 8))) != 0)
            {
                names.Add(LldpCapabilityNames[bit]);
            }
        }

        return names;
    }

    /// <summary>Le capacita' CDP (una parola di 32 bit): router, bridge, switch, host, ripetitore, telefono.</summary>
    internal static List<string> CdpCapabilities(SnmpValue value)
    {
        List<string> names = [];
        if (value.Raw is not { Length: > 0 and <= 4 })
        {
            return names;
        }

        uint bits = 0;
        foreach (byte b in value.Raw)
        {
            bits = (bits << 8) | b;
        }

        if ((bits & 0x01) != 0)
        {
            names.Add("router");
        }

        if ((bits & (0x02 | 0x04 | 0x08)) != 0)
        {
            names.Add("bridge");
        }

        if ((bits & 0x10) != 0)
        {
            names.Add("station");
        }

        if ((bits & 0x40) != 0)
        {
            names.Add("repeater");
        }

        if ((bits & 0x80) != 0)
        {
            names.Add("phone");
        }

        return names;
    }

    /// <summary>I VA scritti nel nome di un UPS ("Smart-UPS 1500", "Back-UPS ES 700", "5PX 3000"); 0 se non ci sono.</summary>
    private static int VoltAmps(string model)
    {
        foreach (Match match in Digits().Matches(model ?? string.Empty))
        {
            if (int.TryParse(match.Value, NumberStyles.None, CultureInfo.InvariantCulture, out int va) && va is >= 300 and <= 40_000)
            {
                return va;
            }
        }

        return 0;
    }

    private static int Clamp(long value, int most) => value < 0 ? -1 : (int)Math.Min(value, most);

    private static string Key(uint[] oid) => SnmpPdu.Format(oid);

    private static string First(params string?[] texts) => texts.FirstOrDefault(text => !string.IsNullOrWhiteSpace(text))?.Trim() ?? string.Empty;

    [GeneratedRegex(@"\bups\b|smart-ups|back-ups|powerware|eaton|cyberpower|riello|socomec|vertiv|liebert|legrand|salicru|tripp", RegexOptions.IgnoreCase)]
    private static partial Regex UpsText();

    [GeneratedRegex(@"laserjet|officejet|deskjet|pagewide|printer|brother|canon|epson|kyocera|ricoh|xerox|lexmark|konica|sharp mx|oki|jetdirect|ethernet multi-environment", RegexOptions.IgnoreCase)]
    private static partial Regex PrinterText();

    [GeneratedRegex(@"^(n/?a|none|unknown|not available|0+|-+|\s*)$", RegexOptions.IgnoreCase)]
    private static partial Regex Placeholder();

    [GeneratedRegex(@"\d{3,5}")]
    private static partial Regex Digits();
}
