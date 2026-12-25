using System.Globalization;
using System.Text.RegularExpressions;

namespace DuckNote.Scan.Snmp;

/// <summary>
/// I dischi e i volumi di un NAS: Synology (SYNOLOGY-DISK-MIB e SYNOLOGY-RAID-MIB), QNAP (NAS-MIB,
/// la tabella estesa e quella vecchia), gli altri da HOST-RESOURCES-MIB (TrueNAS, ReadyNAS, un
/// Linux qualunque). Quanti alloggiamenti ha: dal modello (i NAS piu' comuni), dalle righe della
/// tabella (QNAP le scrive anche vuote) o dai dischi trovati.
/// </summary>
public static partial class SnmpTopology
{
    // SYNOLOGY-DISK-MIB: diskID, diskModel, diskType, diskStatus, diskTemperature
    private static readonly uint[] SynologyDiskId = SnmpPdu.Oid("1.3.6.1.4.1.6574.2.1.1.2");
    private static readonly uint[] SynologyDiskModel = SnmpPdu.Oid("1.3.6.1.4.1.6574.2.1.1.3");
    private static readonly uint[] SynologyDiskType = SnmpPdu.Oid("1.3.6.1.4.1.6574.2.1.1.4");
    private static readonly uint[] SynologyDiskStatus = SnmpPdu.Oid("1.3.6.1.4.1.6574.2.1.1.5");
    private static readonly uint[] SynologyDiskTemperature = SnmpPdu.Oid("1.3.6.1.4.1.6574.2.1.1.6");

    // SYNOLOGY-DISK-MIB, DSM 6.2 e successivi: ruolo, tentativi, settori danneggiati, vita residua, salute
    private static readonly uint[] SynologyDiskRole = SnmpPdu.Oid("1.3.6.1.4.1.6574.2.1.1.7");
    private static readonly uint[] SynologyDiskRetry = SnmpPdu.Oid("1.3.6.1.4.1.6574.2.1.1.8");
    private static readonly uint[] SynologyDiskBadSector = SnmpPdu.Oid("1.3.6.1.4.1.6574.2.1.1.9");
    private static readonly uint[] SynologyDiskLife = SnmpPdu.Oid("1.3.6.1.4.1.6574.2.1.1.11");
    private static readonly uint[] SynologyDiskHealth = SnmpPdu.Oid("1.3.6.1.4.1.6574.2.1.1.13");

    // SYNOLOGY-RAID-MIB: raidName, raidStatus, raidFreeSize, raidTotalSize
    private static readonly uint[] SynologyRaidName = SnmpPdu.Oid("1.3.6.1.4.1.6574.3.1.1.2");
    private static readonly uint[] SynologyRaidStatus = SnmpPdu.Oid("1.3.6.1.4.1.6574.3.1.1.3");
    private static readonly uint[] SynologyRaidFree = SnmpPdu.Oid("1.3.6.1.4.1.6574.3.1.1.4");
    private static readonly uint[] SynologyRaidTotal = SnmpPdu.Oid("1.3.6.1.4.1.6574.3.1.1.5");

    // QNAP NAS-MIB, tabella estesa (QTS 4 e successivi): descrizione, temperatura, stato, modello, capacita' in byte, SMART
    private static readonly uint[] QnapDiskDescrEx = SnmpPdu.Oid("1.3.6.1.4.1.24681.1.3.11.1.2");
    private static readonly uint[] QnapDiskTemperatureEx = SnmpPdu.Oid("1.3.6.1.4.1.24681.1.3.11.1.3");
    private static readonly uint[] QnapDiskStatusEx = SnmpPdu.Oid("1.3.6.1.4.1.24681.1.3.11.1.4");
    private static readonly uint[] QnapDiskModelEx = SnmpPdu.Oid("1.3.6.1.4.1.24681.1.3.11.1.5");
    private static readonly uint[] QnapDiskCapacityEx = SnmpPdu.Oid("1.3.6.1.4.1.24681.1.3.11.1.6");
    private static readonly uint[] QnapDiskSmartEx = SnmpPdu.Oid("1.3.6.1.4.1.24681.1.3.11.1.7");

    // QNAP NAS-MIB, tabella vecchia (testi: "36 C/96 F", "3.64 TB") e i volumi
    private static readonly uint[] QnapDiskDescr = SnmpPdu.Oid("1.3.6.1.4.1.24681.1.2.11.1.2");
    private static readonly uint[] QnapDiskTemperature = SnmpPdu.Oid("1.3.6.1.4.1.24681.1.2.11.1.3");
    private static readonly uint[] QnapDiskStatus = SnmpPdu.Oid("1.3.6.1.4.1.24681.1.2.11.1.4");
    private static readonly uint[] QnapDiskModel = SnmpPdu.Oid("1.3.6.1.4.1.24681.1.2.11.1.5");
    private static readonly uint[] QnapDiskCapacity = SnmpPdu.Oid("1.3.6.1.4.1.24681.1.2.11.1.6");
    private static readonly uint[] QnapDiskSmart = SnmpPdu.Oid("1.3.6.1.4.1.24681.1.2.11.1.7");
    private static readonly uint[] QnapVolumeDescr = SnmpPdu.Oid("1.3.6.1.4.1.24681.1.2.17.1.2");
    private static readonly uint[] QnapVolumeTotal = SnmpPdu.Oid("1.3.6.1.4.1.24681.1.2.17.1.4");
    private static readonly uint[] QnapVolumeFree = SnmpPdu.Oid("1.3.6.1.4.1.24681.1.2.17.1.5");
    private static readonly uint[] QnapVolumeStatus = SnmpPdu.Oid("1.3.6.1.4.1.24681.1.2.17.1.6");

    // HOST-RESOURCES-MIB: i dispositivi (tipo, descrizione, stato), i dischi (supporto, rimovibile, capacita') e lo spazio
    private static readonly uint[] HrDeviceTypeColumn = SnmpPdu.Oid("1.3.6.1.2.1.25.3.2.1.2");
    private static readonly uint[] HrDeviceDescrColumn = SnmpPdu.Oid("1.3.6.1.2.1.25.3.2.1.3");
    private static readonly uint[] HrDeviceStatusColumn = SnmpPdu.Oid("1.3.6.1.2.1.25.3.2.1.5");
    private static readonly uint[] HrDiskStorageMedia = SnmpPdu.Oid("1.3.6.1.2.1.25.3.6.1.2");
    private static readonly uint[] HrDiskStorageRemovable = SnmpPdu.Oid("1.3.6.1.2.1.25.3.6.1.3");
    private static readonly uint[] HrDiskStorageCapacity = SnmpPdu.Oid("1.3.6.1.2.1.25.3.6.1.4");
    private static readonly uint[] HrStorageType = SnmpPdu.Oid("1.3.6.1.2.1.25.2.3.1.2");
    private static readonly uint[] HrStorageDescr = SnmpPdu.Oid("1.3.6.1.2.1.25.2.3.1.3");
    private static readonly uint[] HrStorageUnits = SnmpPdu.Oid("1.3.6.1.2.1.25.2.3.1.4");
    private static readonly uint[] HrStorageSize = SnmpPdu.Oid("1.3.6.1.2.1.25.2.3.1.5");
    private static readonly uint[] HrStorageUsed = SnmpPdu.Oid("1.3.6.1.2.1.25.2.3.1.6");
    private const string HrDeviceDiskStorage = "1.3.6.1.2.1.25.3.1.6";
    private const string HrStorageFixedDisk = "1.3.6.1.2.1.25.2.1.4";

    private const int MostDisks = 64;

    /// <summary>Gli alloggiamenti dei NAS piu' comuni (senza le unita' di espansione).</summary>
    private static readonly Dictionary<string, int> NasBays = new(StringComparer.OrdinalIgnoreCase)
    {
        ["DS115j"] = 1, ["DS116"] = 1, ["DS118"] = 1, ["DS124"] = 1,
        ["DS215j"] = 2, ["DS216"] = 2, ["DS216j"] = 2, ["DS216+"] = 2, ["DS216+II"] = 2, ["DS216play"] = 2, ["DS218"] = 2, ["DS218j"] = 2, ["DS218+"] = 2,
        ["DS218play"] = 2, ["DS220j"] = 2, ["DS220+"] = 2, ["DS223"] = 2, ["DS223j"] = 2, ["DS224+"] = 2, ["DS225+"] = 2, ["DS716+"] = 2, ["DS716+II"] = 2,
        ["DS718+"] = 2, ["DS720+"] = 2, ["DS723+"] = 2,
        ["DS414"] = 4, ["DS415+"] = 4, ["DS416"] = 4, ["DS416j"] = 4, ["DS416play"] = 4, ["DS418"] = 4, ["DS418j"] = 4, ["DS418play"] = 4, ["DS420j"] = 4,
        ["DS420+"] = 4, ["DS423"] = 4, ["DS423+"] = 4, ["DS425+"] = 4, ["DS916+"] = 4, ["DS918+"] = 4, ["DS920+"] = 4, ["DS923+"] = 4, ["DS925+"] = 4,
        ["DS1019+"] = 5, ["DS1515+"] = 5, ["DS1517+"] = 5, ["DS1520+"] = 5, ["DS1522+"] = 5, ["DS1525+"] = 5,
        ["DS1616+"] = 6, ["DS1618+"] = 6, ["DS1621+"] = 6, ["DS1621xs+"] = 6,
        ["DS1815+"] = 8, ["DS1817"] = 8, ["DS1817+"] = 8, ["DS1819+"] = 8, ["DS1821+"] = 8, ["DS1823xs+"] = 8,
        ["DS2415+"] = 12, ["DS2419+"] = 12, ["DS2422+"] = 12, ["DS3617xs"] = 12, ["DS3622xs+"] = 12,
        ["RS217"] = 2, ["RS422+"] = 4, ["RS816"] = 4, ["RS819"] = 4, ["RS820+"] = 4, ["RS820RP+"] = 4, ["RS822+"] = 4, ["RS822RP+"] = 4,
        ["RS1219+"] = 8, ["RS1221+"] = 8, ["RS1221RP+"] = 8, ["RS2416+"] = 12, ["RS2418+"] = 12, ["RS2421+"] = 12, ["RS2423+"] = 12,
        ["RS3617xs+"] = 12, ["RS3618xs"] = 12, ["RS3621xs+"] = 12, ["RS4021xs+"] = 16,
        ["TS-128A"] = 1, ["TS-133"] = 1, ["TS-231P"] = 2, ["TS-231K"] = 2, ["TS-251D"] = 2, ["TS-253D"] = 2, ["TS-262"] = 2, ["TS-264"] = 2, ["TS-233"] = 2,
        ["TS-431P"] = 4, ["TS-431K"] = 4, ["TS-451D2"] = 4, ["TS-453D"] = 4, ["TS-462"] = 4, ["TS-464"] = 4, ["TS-433"] = 4, ["TS-473A"] = 4,
        ["TS-653D"] = 6, ["TS-664"] = 6, ["TS-673A"] = 6, ["TS-873A"] = 8, ["TS-873AeU"] = 8, ["TS-h886"] = 6, ["TS-h973AX"] = 9, ["TS-1253D"] = 12
    };

    /// <summary>I dischi, i volumi e gli alloggiamenti: dai MIB di Synology e QNAP, o da HOST-RESOURCES.</summary>
    private static async Task<(List<SnmpDisk> Disks, List<SnmpVolume> Volumes, int Bays)> StorageAsync(
        SnmpSession session, int enterprise, string vendor, string model, CancellationToken cancellationToken)
    {
        List<SnmpDisk> disks;
        List<SnmpVolume> volumes;
        int rows;
        if (enterprise == 6574 || vendor == "Synology")
        {
            disks = await SynologyDisksAsync(session, cancellationToken).ConfigureAwait(false);
            volumes = await SynologyVolumesAsync(session, cancellationToken).ConfigureAwait(false);
            rows = disks.Count;
        }
        else if (enterprise == 24681 || vendor == "QNAP")
        {
            (disks, rows) = await QnapDisksAsync(session, cancellationToken).ConfigureAwait(false);
            volumes = await QnapVolumesAsync(session, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            disks = await HostDisksAsync(session, cancellationToken).ConfigureAwait(false);
            volumes = [];
            rows = disks.Count;
        }

        if (volumes.Count == 0)
        {
            volumes = await HostVolumesAsync(session, cancellationToken).ConfigureAwait(false);
        }

        int bays = Math.Max(BaysOf(model), Math.Max(rows, disks.Count == 0 ? 0 : disks.Max(one => one.Slot)));
        return (disks, volumes, Math.Min(bays, MostDisks));
    }

    /// <summary>Gli alloggiamenti di un modello conosciuto ("DS920+" ne ha 4; "Synology DS920+" anche); 0 se non si sa.</summary>
    public static int BaysOf(string? model)
    {
        string text = (model ?? string.Empty).Trim();
        foreach (string word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Reverse())
        {
            if (NasBays.TryGetValue(word, out int bays))
            {
                return bays;
            }
        }

        return NasBays.TryGetValue(text, out int exact) ? exact : 0;
    }

    private static async Task<List<SnmpDisk>> SynologyDisksAsync(SnmpSession session, CancellationToken cancellationToken)
    {
        Dictionary<int, SnmpValue> ids = await ColumnAsync(session, SynologyDiskId, MostDisks, cancellationToken).ConfigureAwait(false);
        if (ids.Count == 0)
        {
            return [];
        }

        Dictionary<int, SnmpValue> models = await ColumnAsync(session, SynologyDiskModel, MostDisks, cancellationToken).ConfigureAwait(false);
        Dictionary<int, SnmpValue> types = await ColumnAsync(session, SynologyDiskType, MostDisks, cancellationToken).ConfigureAwait(false);
        Dictionary<int, SnmpValue> states = await ColumnAsync(session, SynologyDiskStatus, MostDisks, cancellationToken).ConfigureAwait(false);
        Dictionary<int, SnmpValue> temperatures = await ColumnAsync(session, SynologyDiskTemperature, MostDisks, cancellationToken).ConfigureAwait(false);

        // i dati SMART che DSM riassume: chi non ha la salute e i settori (DSM vecchio) non ha nemmeno il resto
        Dictionary<int, SnmpValue> health = await ColumnAsync(session, SynologyDiskHealth, MostDisks, cancellationToken).ConfigureAwait(false);
        Dictionary<int, SnmpValue> bad = await ColumnAsync(session, SynologyDiskBadSector, MostDisks, cancellationToken).ConfigureAwait(false);
        bool smart = health.Count > 0 || bad.Count > 0;
        Dictionary<int, SnmpValue> retries = smart ? await ColumnAsync(session, SynologyDiskRetry, MostDisks, cancellationToken).ConfigureAwait(false) : [];
        Dictionary<int, SnmpValue> life = smart ? await ColumnAsync(session, SynologyDiskLife, MostDisks, cancellationToken).ConfigureAwait(false) : [];
        Dictionary<int, SnmpValue> roles = smart ? await ColumnAsync(session, SynologyDiskRole, MostDisks, cancellationToken).ConfigureAwait(false) : [];

        List<SnmpDisk> disks = [];
        HashSet<int> slots = [];
        int order = 0;
        foreach ((int index, SnmpValue id) in ids.OrderBy(pair => pair.Key))
        {
            order++;
            string name = id.AsText().Trim();
            int slot = FirstNumber(name) is > 0 and var number && slots.Add(number) ? number : order;
            slots.Add(slot);
            string modelText = models.TryGetValue(index, out SnmpValue m) ? m.AsText().Trim() : string.Empty;
            string type = types.TryGetValue(index, out SnmpValue t) ? t.AsText().Trim() : string.Empty;
            long status = states.TryGetValue(index, out SnmpValue s) ? s.AsLong() : 0;
            (string state, string detail) = status switch
            {
                1 => ("ok", L.T("Normale")),
                2 => ("ok", L.T("Inizializzato")),
                3 => ("warning", L.T("Non inizializzato")),
                4 => ("warning", L.T("Partizione di sistema guasta")),
                5 => ("failed", L.T("Guasto")),
                _ => ("warning", L.T("Sconosciuto"))
            };
            string kind = DiskKind(type, modelText);
            disks.Add(new SnmpDisk(slot, name, modelText, state, kind, 0, temperatures.TryGetValue(index, out SnmpValue c) ? (int)Math.Clamp(c.AsLong(), 0, 150) : 0)
            {
                Detail = detail,
                Health = health.TryGetValue(index, out SnmpValue h) ? h.AsLong() switch { 1 => "ok", 2 => "warning", 3 => "critical", 4 => "failing", _ => string.Empty } : string.Empty,
                BadSectors = bad.TryGetValue(index, out SnmpValue b) && b.AsLong() >= 0 ? b.AsLong() : null,
                Retries = retries.TryGetValue(index, out SnmpValue r) && r.AsLong() >= 0 ? r.AsLong() : null,
                // la vita residua ha senso sugli SSD: un disco a piatti scrive 0 o -1
                Life = kind != "hdd" && life.TryGetValue(index, out SnmpValue l) && l.AsLong() is >= 0 and <= 100 ? (int)l.AsLong() : null,
                Role = roles.TryGetValue(index, out SnmpValue role) ? DiskRole(role.AsText()) : string.Empty
            });
        }

        return [.. disks.OrderBy(one => one.Slot)];
    }

    private static async Task<List<SnmpVolume>> SynologyVolumesAsync(SnmpSession session, CancellationToken cancellationToken)
    {
        Dictionary<int, SnmpValue> names = await ColumnAsync(session, SynologyRaidName, MostDisks, cancellationToken).ConfigureAwait(false);
        if (names.Count == 0)
        {
            return [];
        }

        Dictionary<int, SnmpValue> states = await ColumnAsync(session, SynologyRaidStatus, MostDisks, cancellationToken).ConfigureAwait(false);
        Dictionary<int, SnmpValue> free = await ColumnAsync(session, SynologyRaidFree, MostDisks, cancellationToken).ConfigureAwait(false);
        Dictionary<int, SnmpValue> total = await ColumnAsync(session, SynologyRaidTotal, MostDisks, cancellationToken).ConfigureAwait(false);
        List<SnmpVolume> volumes = [];
        foreach ((int index, SnmpValue name) in names.OrderBy(pair => pair.Key))
        {
            long status = states.TryGetValue(index, out SnmpValue s) ? s.AsLong() : 0;
            (string state, string detail) = status switch
            {
                1 => ("ok", L.T("Normale")),
                2 => ("busy", L.T("In riparazione")),
                3 => ("busy", L.T("In migrazione")),
                4 => ("busy", L.T("In espansione")),
                5 => ("busy", L.T("In eliminazione")),
                6 => ("busy", L.T("In creazione")),
                7 => ("busy", L.T("In sincronizzazione")),
                8 => ("busy", L.T("Controllo di parità")),
                9 => ("busy", L.T("In assemblaggio")),
                10 => ("busy", L.T("In annullamento")),
                11 => ("warning", L.T("Degradato")),
                12 => ("failed", L.T("Guasto")),
                13 => ("busy", "Data scrubbing"),
                _ => ("ok", string.Empty)
            };
            volumes.Add(new SnmpVolume(name.AsText().Trim(), string.Empty, state,
                total.TryGetValue(index, out SnmpValue t) ? (long)Math.Min(t.AsUnsigned(), long.MaxValue) : 0,
                free.TryGetValue(index, out SnmpValue f) ? (long)Math.Min(f.AsUnsigned(), long.MaxValue) : 0) { Detail = detail });
        }

        return volumes;
    }

    private static async Task<(List<SnmpDisk> Disks, int Rows)> QnapDisksAsync(SnmpSession session, CancellationToken cancellationToken)
    {
        // la tabella estesa (numeri veri), altrimenti quella vecchia (testi)
        bool extended = true;
        Dictionary<int, SnmpValue> descr = await ColumnAsync(session, QnapDiskDescrEx, MostDisks, cancellationToken).ConfigureAwait(false);
        if (descr.Count == 0)
        {
            extended = false;
            descr = await ColumnAsync(session, QnapDiskDescr, MostDisks, cancellationToken).ConfigureAwait(false);
            if (descr.Count == 0)
            {
                return ([], 0);
            }
        }

        Dictionary<int, SnmpValue> temperatures = await ColumnAsync(session, extended ? QnapDiskTemperatureEx : QnapDiskTemperature, MostDisks, cancellationToken).ConfigureAwait(false);
        Dictionary<int, SnmpValue> states = await ColumnAsync(session, extended ? QnapDiskStatusEx : QnapDiskStatus, MostDisks, cancellationToken).ConfigureAwait(false);
        Dictionary<int, SnmpValue> models = await ColumnAsync(session, extended ? QnapDiskModelEx : QnapDiskModel, MostDisks, cancellationToken).ConfigureAwait(false);
        Dictionary<int, SnmpValue> capacities = await ColumnAsync(session, extended ? QnapDiskCapacityEx : QnapDiskCapacity, MostDisks, cancellationToken).ConfigureAwait(false);
        Dictionary<int, SnmpValue> smart = await ColumnAsync(session, extended ? QnapDiskSmartEx : QnapDiskSmart, MostDisks, cancellationToken).ConfigureAwait(false);

        List<SnmpDisk> disks = [];
        int order = 0;
        foreach ((int index, SnmpValue name) in descr.OrderBy(pair => pair.Key))
        {
            order++;
            string label = name.AsText().Trim();
            long status = states.TryGetValue(index, out SnmpValue s) ? s.AsLong() : 0;
            string health = smart.TryGetValue(index, out SnmpValue h) ? h.AsText().Trim() : string.Empty;
            if (status == -5)
            {
                continue;
            }

            (string state, string detail) = status switch
            {
                0 when health.Contains("abnormal", StringComparison.OrdinalIgnoreCase) || health.Contains("bad", StringComparison.OrdinalIgnoreCase) => ("failed", $"SMART: {health}"),
                0 when health.Contains("warn", StringComparison.OrdinalIgnoreCase) => ("warning", $"SMART: {health}"),
                0 => ("ok", health.Length > 0 ? L.F($"Pronto, SMART {health}") : L.T("Pronto")),
                -6 => ("failed", L.T("Non valido")),
                -9 => ("failed", L.T("Errore di lettura o scrittura")),
                _ => ("warning", L.T("Sconosciuto"))
            };
            string modelText = models.TryGetValue(index, out SnmpValue m) ? m.AsText().Trim() : string.Empty;
            long bytes = !capacities.TryGetValue(index, out SnmpValue c) ? 0
                : extended ? (long)Math.Min(c.AsUnsigned(), long.MaxValue)
                : Bytes(c.AsText());
            int celsius = !temperatures.TryGetValue(index, out SnmpValue t) ? 0
                : extended ? (int)Math.Clamp(t.AsLong(), 0, 150)
                : FirstNumber(t.AsText());
            int slot = FirstNumber(label) is > 0 and var number ? number : order;
            disks.Add(new SnmpDisk(slot, label, modelText, state, DiskKind(string.Empty, modelText), bytes, Math.Clamp(celsius, 0, 150))
            {
                Detail = detail,
                Health = SmartHealth(health)
            });
        }

        return ([.. disks.OrderBy(one => one.Slot)], descr.Count);
    }

    private static async Task<List<SnmpVolume>> QnapVolumesAsync(SnmpSession session, CancellationToken cancellationToken)
    {
        Dictionary<int, SnmpValue> descr = await ColumnAsync(session, QnapVolumeDescr, MostDisks, cancellationToken).ConfigureAwait(false);
        if (descr.Count == 0)
        {
            return [];
        }

        Dictionary<int, SnmpValue> total = await ColumnAsync(session, QnapVolumeTotal, MostDisks, cancellationToken).ConfigureAwait(false);
        Dictionary<int, SnmpValue> free = await ColumnAsync(session, QnapVolumeFree, MostDisks, cancellationToken).ConfigureAwait(false);
        Dictionary<int, SnmpValue> states = await ColumnAsync(session, QnapVolumeStatus, MostDisks, cancellationToken).ConfigureAwait(false);
        List<SnmpVolume> volumes = [];
        foreach ((int index, SnmpValue value) in descr.OrderBy(pair => pair.Key))
        {
            // "[RAID 5 Disk Volume: Drive 1 2 3 4]", "[Mirror Disk Volume: Drive 1 2]", "[Single Disk Volume: Drive 1]"
            string text = value.AsText().Trim().Trim('[', ']');
            Match match = QnapVolumeText().Match(text);
            string level = !match.Success ? string.Empty : match.Groups[1].Value.Trim() switch
            {
                var raid when raid.StartsWith("RAID", StringComparison.OrdinalIgnoreCase) => raid.ToUpperInvariant(),
                var mirror when mirror.Equals("Mirror", StringComparison.OrdinalIgnoreCase) => "RAID 1",
                var single when single.Equals("Single", StringComparison.OrdinalIgnoreCase) => L.T("Disco singolo"),
                var jbod when jbod.Equals("JBOD", StringComparison.OrdinalIgnoreCase) => "JBOD",
                var other => other
            };
            string status = states.TryGetValue(index, out SnmpValue s) ? s.AsText().Trim() : string.Empty;
            string state = status.Length == 0 || status.Contains("ready", StringComparison.OrdinalIgnoreCase) ? "ok"
                : status.Contains("degrad", StringComparison.OrdinalIgnoreCase) || status.Contains("warn", StringComparison.OrdinalIgnoreCase) ? "warning"
                : status.Contains("rebuild", StringComparison.OrdinalIgnoreCase) || status.Contains("sync", StringComparison.OrdinalIgnoreCase) ? "busy"
                : status.Contains("fail", StringComparison.OrdinalIgnoreCase) || status.Contains("error", StringComparison.OrdinalIgnoreCase) || status.Contains("not active", StringComparison.OrdinalIgnoreCase) ? "failed"
                : "ok";
            volumes.Add(new SnmpVolume($"Volume {index.ToString(CultureInfo.InvariantCulture)}", level, state,
                total.TryGetValue(index, out SnmpValue t) ? Bytes(t.AsText()) : 0,
                free.TryGetValue(index, out SnmpValue f) ? Bytes(f.AsText()) : 0) { Detail = status.Length > 0 ? $"{status} · {text}" : text });
        }

        return volumes;
    }

    /// <summary>I dischi di HOST-RESOURCES: i dispositivi "disco" non rimovibili, con la capacita' (niente loop, ram, md, CD).</summary>
    private static async Task<List<SnmpDisk>> HostDisksAsync(SnmpSession session, CancellationToken cancellationToken)
    {
        Dictionary<int, SnmpValue> types = await ColumnAsync(session, HrDeviceTypeColumn, 512, cancellationToken).ConfigureAwait(false);
        List<int> indexes = [.. types.Where(pair => pair.Value.AsText().TrimStart('.') == HrDeviceDiskStorage).Select(pair => pair.Key).Order()];
        if (indexes.Count == 0)
        {
            return [];
        }

        Dictionary<int, SnmpValue> descr = await ColumnAsync(session, HrDeviceDescrColumn, 512, cancellationToken).ConfigureAwait(false);
        Dictionary<int, SnmpValue> states = await ColumnAsync(session, HrDeviceStatusColumn, 512, cancellationToken).ConfigureAwait(false);
        Dictionary<int, SnmpValue> media = await ColumnAsync(session, HrDiskStorageMedia, 512, cancellationToken).ConfigureAwait(false);
        Dictionary<int, SnmpValue> removable = await ColumnAsync(session, HrDiskStorageRemovable, 512, cancellationToken).ConfigureAwait(false);
        Dictionary<int, SnmpValue> capacity = await ColumnAsync(session, HrDiskStorageCapacity, 512, cancellationToken).ConfigureAwait(false);

        List<SnmpDisk> disks = [];
        foreach (int index in indexes)
        {
            string text = descr.TryGetValue(index, out SnmpValue d) ? d.AsText().Trim() : string.Empty;
            long kilobytes = capacity.TryGetValue(index, out SnmpValue c) ? c.AsLong() : 0;
            bool hardDisk = !media.TryGetValue(index, out SnmpValue m) || m.AsLong() is 3 or 1 or 2;
            bool loose = removable.TryGetValue(index, out SnmpValue r) && r.AsLong() == 1;
            if (!hardDisk || loose || kilobytes <= 0 || NotADisk().IsMatch(text) || disks.Count >= MostDisks)
            {
                continue;
            }

            long status = states.TryGetValue(index, out SnmpValue s) ? s.AsLong() : 2;
            (string state, string detail) = status switch
            {
                2 => ("ok", L.T("In funzione")),
                3 => ("warning", L.T("Avviso")),
                4 => ("busy", L.T("In prova")),
                5 => ("failed", L.T("Fermo")),
                _ => ("ok", string.Empty)
            };
            disks.Add(new SnmpDisk(disks.Count + 1, text, string.Empty, state, DiskKind(text, text), kilobytes * 1024, 0) { Detail = detail });
        }

        return disks;
    }

    /// <summary>I volumi dei dati da HOST-RESOURCES: i dischi fissi montati dove un NAS tiene i dati (/volume1, /mnt/pool, /share).</summary>
    private static async Task<List<SnmpVolume>> HostVolumesAsync(SnmpSession session, CancellationToken cancellationToken)
    {
        Dictionary<int, SnmpValue> types = await ColumnAsync(session, HrStorageType, 256, cancellationToken).ConfigureAwait(false);
        List<int> fixedDisks = [.. types.Where(pair => pair.Value.AsText().TrimStart('.') == HrStorageFixedDisk).Select(pair => pair.Key).Order()];
        if (fixedDisks.Count == 0)
        {
            return [];
        }

        Dictionary<int, SnmpValue> descr = await ColumnAsync(session, HrStorageDescr, 256, cancellationToken).ConfigureAwait(false);
        Dictionary<int, SnmpValue> units = await ColumnAsync(session, HrStorageUnits, 256, cancellationToken).ConfigureAwait(false);
        Dictionary<int, SnmpValue> size = await ColumnAsync(session, HrStorageSize, 256, cancellationToken).ConfigureAwait(false);
        Dictionary<int, SnmpValue> used = await ColumnAsync(session, HrStorageUsed, 256, cancellationToken).ConfigureAwait(false);
        List<SnmpVolume> volumes = [];
        foreach (int index in fixedDisks)
        {
            string mount = descr.TryGetValue(index, out SnmpValue d) ? d.AsText().Trim() : string.Empty;
            if (!DataMount().IsMatch(mount))
            {
                continue;
            }

            long unit = units.TryGetValue(index, out SnmpValue u) ? Math.Max(1, u.AsLong()) : 1;
            long total = size.TryGetValue(index, out SnmpValue s) ? (long)Math.Min(s.AsUnsigned() * (ulong)unit, long.MaxValue) : 0;
            long taken = used.TryGetValue(index, out SnmpValue t) ? (long)Math.Min(t.AsUnsigned() * (ulong)unit, long.MaxValue) : 0;
            if (total > 0 && volumes.Count < 8)
            {
                volumes.Add(new SnmpVolume(mount, string.Empty, "ok", total, Math.Max(0, total - taken)));
            }
        }

        return volumes;
    }

    /// <summary>
    /// I settori danneggiati e i tentativi nuovi dalla lettura di prima, disco per disco (lo stesso
    /// alloggiamento con lo stesso modello): un disco che peggiora. I contatori SMART restano anche
    /// dopo un riavvio; un disco cambiato non si confronta.
    /// </summary>
    private static List<SnmpDisk> WithDiskGrowth(List<SnmpDisk> disks, IReadOnlyList<SnmpDisk> before)
    {
        if (before.Count == 0)
        {
            return disks;
        }

        static long? More(long? was, long? now) => was is { } a && now is { } b && b >= a ? b - a : null;
        return
        [
            .. disks.Select(one => before.FirstOrDefault(then => then.Slot == one.Slot && then.Model == one.Model) is { } then
                ? one with { NewBadSectors = More(then.BadSectors, one.BadSectors), NewRetries = More(then.Retries, one.Retries) }
                : one)
        ];
    }

    /// <summary>Il ruolo di un disco Synology: "data", "hotspare", "ssd_cache", "none"... in "data", "spare", "cache" o niente.</summary>
    private static string DiskRole(string text) =>
        text.Contains("spare", StringComparison.OrdinalIgnoreCase) ? "spare"
        : text.Contains("cache", StringComparison.OrdinalIgnoreCase) ? "cache"
        : text.Equals("data", StringComparison.OrdinalIgnoreCase) ? "data"
        : string.Empty;

    /// <summary>La salute SMART di QNAP ("GOOD", "Warning", "Abnormal", "--"): "ok", "warning", "critical"; vuoto se non la dice.</summary>
    private static string SmartHealth(string text) =>
        text.Contains("good", StringComparison.OrdinalIgnoreCase) || text.Contains("normal", StringComparison.OrdinalIgnoreCase) && !text.Contains("abnormal", StringComparison.OrdinalIgnoreCase) ? "ok"
        : text.Contains("abnormal", StringComparison.OrdinalIgnoreCase) || text.Contains("bad", StringComparison.OrdinalIgnoreCase) || text.Contains("fail", StringComparison.OrdinalIgnoreCase) ? "critical"
        : text.Contains("warn", StringComparison.OrdinalIgnoreCase) ? "warning"
        : string.Empty;

    private static string DiskKind(string type, string model)
    {
        string text = $"{type} {model}";
        return text.Contains("nvme", StringComparison.OrdinalIgnoreCase) ? "nvme"
            : text.Contains("ssd", StringComparison.OrdinalIgnoreCase) || text.Contains("solid", StringComparison.OrdinalIgnoreCase) ? "ssd"
            : "hdd";
    }

    private static int FirstNumber(string text)
    {
        Match match = AnyNumber().Match(text ?? string.Empty);
        return match.Success && int.TryParse(match.Value, NumberStyles.None, CultureInfo.InvariantCulture, out int number) ? number : 0;
    }

    /// <summary>"3.64 TB", "931.51 GB", "1.79 TB": in byte (binari, come li scrive QNAP); 0 se non si capisce.</summary>
    public static long Bytes(string? text)
    {
        Match match = SizeText().Match(text ?? string.Empty);
        if (!match.Success || !double.TryParse(match.Groups[1].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double value))
        {
            return 0;
        }

        double scale = match.Groups[2].Value.ToUpperInvariant() switch
        {
            "K" => 1024d,
            "M" => 1024d * 1024,
            "G" => 1024d * 1024 * 1024,
            "T" => 1024d * 1024 * 1024 * 1024,
            "P" => 1024d * 1024 * 1024 * 1024 * 1024,
            _ => 1
        };
        return (long)Math.Min(value * scale, long.MaxValue);
    }

    [GeneratedRegex(@"\d+")]
    private static partial Regex AnyNumber();

    [GeneratedRegex(@"(\d+(?:[.,]\d+)?)\s*([KMGTP]?)i?B", RegexOptions.IgnoreCase)]
    private static partial Regex SizeText();

    [GeneratedRegex(@"^(RAID\s*\d+|Mirror|Single|JBOD|Linear)\b", RegexOptions.IgnoreCase)]
    private static partial Regex QnapVolumeText();

    [GeneratedRegex(@"\b(loop|ram|zram|md\d|dm-|sr\d|fd\d|cd|dvd|floppy|virtual|usb)", RegexOptions.IgnoreCase)]
    private static partial Regex NotADisk();

    [GeneratedRegex(@"^/(volume\d|mnt/|share|data|tank|pool|srv/|export|zpool|storage)", RegexOptions.IgnoreCase)]
    private static partial Regex DataMount();
}
