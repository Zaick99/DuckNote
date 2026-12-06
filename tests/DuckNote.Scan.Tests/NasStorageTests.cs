using DuckNote.Scan.Snmp;

namespace DuckNote.Scan.Tests;

/// <summary>
/// I dischi e i volumi di un NAS letti via SNMP: Synology (SYNOLOGY-DISK-MIB e SYNOLOGY-RAID-MIB),
/// QNAP (NAS-MIB, la tabella vecchia coi testi), gli altri da HOST-RESOURCES (TrueNAS, Linux).
/// Gli alloggiamenti vengono dal modello, dalle righe della tabella o dai dischi trovati.
/// </summary>
public class NasStorageTests
{
    private static readonly SnmpReadOptions Quick = new() { SkipTraffic = true };

    [Fact]
    public async Task A_synology_says_its_disks_its_volume_and_four_bays_from_the_model()
    {
        FakeAgent agent = new();
        agent.Text("1.3.6.1.2.1.1.1.0", "Linux nas 4.4.302+ #69057 SMP Fri Jan 12 17:02:59 CST 2024 x86_64");
        agent.Set("1.3.6.1.2.1.1.2.0", () => Oid("1.3.6.1.4.1.8072.3.2.10"));
        agent.Text("1.3.6.1.4.1.6574.1.5.1.0", "DS920+");
        SynologyDisk(agent, 0, "Disk 1", "WD40EFRX-68N32N0", "SATA", 1, 36);
        SynologyDisk(agent, 1, "Disk 2", "ST4000VN008-2DR166", "SATA", 5, 41);
        SynologyDisk(agent, 2, "Disk 4", "SAMSUNG MZ7L3480HCHQ", "SSD", 1, 30);
        agent.Text("1.3.6.1.4.1.6574.3.1.1.2.0", "Volume 1");
        agent.Int("1.3.6.1.4.1.6574.3.1.1.3.0", 11);
        agent.Counter64("1.3.6.1.4.1.6574.3.1.1.4.0", () => 1_000_000_000_000);
        agent.Counter64("1.3.6.1.4.1.6574.3.1.1.5.0", () => 7_980_000_000_000);

        SnmpReport report = await SnmpTopology.ReadAsync(new SnmpSession(agent, "public"), "192.168.1.8", null, Quick);

        Assert.Equal(("Synology", "DS920+", "nas"), (report.Vendor, report.Model, report.Kind));
        // il DS920+ ha 4 alloggiamenti anche se i dischi sono 3 (il terzo sta nel quarto)
        Assert.Equal(4, report.Bays);
        Assert.Equal([1, 2, 4], report.Disks.Select(disk => disk.Slot));
        Assert.Equal(["ok", "failed", "ok"], report.Disks.Select(disk => disk.State));
        Assert.Equal(["hdd", "hdd", "ssd"], report.Disks.Select(disk => disk.Kind));
        Assert.Equal(("ST4000VN008-2DR166", "Guasto", 41), (report.Disks[1].Model, report.Disks[1].Detail, report.Disks[1].Celsius));

        SnmpVolume volume = Assert.Single(report.Volumes);
        Assert.Equal(("Volume 1", "warning", "Degradato"), (volume.Name, volume.State, volume.Detail));
        Assert.Equal((7_980_000_000_000L, 1_000_000_000_000L), (volume.Bytes, volume.FreeBytes));
    }

    [Fact]
    public async Task A_qnap_counts_the_empty_bays_too_and_reads_the_old_table_written_as_text()
    {
        FakeAgent agent = new();
        agent.Text("1.3.6.1.2.1.1.1.0", "Linux TS-451 4.14.24-qnap");
        agent.Set("1.3.6.1.2.1.1.2.0", () => Oid("1.3.6.1.4.1.24681.1"));
        QnapDisk(agent, 1, "HDD1", "36 C/96 F", 0, "WDC WD40EFRX-68N32N0", "3.64 TB", "GOOD");
        QnapDisk(agent, 2, "HDD2", "38 C/100 F", 0, "ST4000VN008-2DR166", "3.64 TB", "Warning");
        QnapDisk(agent, 3, "HDD3", "41 C/105 F", -9, "WDC WD40EFRX-68N32N0", "3.64 TB", "Abnormal");
        // l'alloggiamento vuoto: QNAP scrive la riga con lo stato -5
        QnapDisk(agent, 4, "HDD4", "--", -5, "--", "--", "--");
        agent.Text("1.3.6.1.4.1.24681.1.2.17.1.2.1", "[RAID 5 Disk Volume: Drive 1 2 3]");
        agent.Text("1.3.6.1.4.1.24681.1.2.17.1.4.1", "7.27 TB");
        agent.Text("1.3.6.1.4.1.24681.1.2.17.1.5.1", "2.5 TB");
        agent.Text("1.3.6.1.4.1.24681.1.2.17.1.6.1", "Ready");

        SnmpReport report = await SnmpTopology.ReadAsync(new SnmpSession(agent, "public"), "192.168.1.9", null, Quick);

        Assert.Equal(("QNAP", "nas"), (report.Vendor, report.Kind));
        Assert.Equal(4, report.Bays);
        Assert.Equal([1, 2, 3], report.Disks.Select(disk => disk.Slot));
        Assert.Equal(["ok", "warning", "failed"], report.Disks.Select(disk => disk.State));
        Assert.Equal(("Pronto, SMART GOOD", 36, 4_002_222_325_104L), (report.Disks[0].Detail, report.Disks[0].Celsius, report.Disks[0].Bytes));
        Assert.Equal("SMART: Warning", report.Disks[1].Detail);
        Assert.Equal("Errore di lettura o scrittura", report.Disks[2].Detail);

        SnmpVolume volume = Assert.Single(report.Volumes);
        Assert.Equal(("Volume 1", "RAID 5", "ok"), (volume.Name, volume.Level, volume.State));
        Assert.Equal((7_993_449_533_931L, 2_748_779_069_440L), (volume.Bytes, volume.FreeBytes));
        Assert.Equal("Ready · RAID 5 Disk Volume: Drive 1 2 3", volume.Detail);
    }

    [Fact]
    public async Task Truenas_and_linux_give_their_disks_and_data_volumes_through_host_resources()
    {
        FakeAgent agent = new();
        agent.Text("1.3.6.1.2.1.1.1.0", "TrueNAS-13.0-U6.1 (FreeBSD 13.1-RELEASE-p9) amd64");
        agent.Set("1.3.6.1.2.1.1.2.0", () => Oid("1.3.6.1.4.1.8072.3.2.8"));
        HostDevice(agent, 1, "1.3.6.1.2.1.25.3.1.6", "ada0: WDC WD20EFZX-68AWUN0", 2, 3, 2, 1_953_514_584);
        HostDevice(agent, 2, "1.3.6.1.2.1.25.3.1.6", "ada1: WDC WD20EFZX-68AWUN0", 3, 3, 2, 1_953_514_584);
        // non sono dischi del NAS: il loop, la chiavetta USB (rimovibile), il processore
        HostDevice(agent, 3, "1.3.6.1.2.1.25.3.1.6", "loop0", 2, 3, 2, 1_024);
        HostDevice(agent, 4, "1.3.6.1.2.1.25.3.1.6", "da0: SanDisk Cruzer", 2, 3, 1, 15_000_000);
        HostDevice(agent, 5, "1.3.6.1.2.1.25.3.1.3", "Intel Xeon E-2224", 2, 0, 0, 0);
        HostStorage(agent, 1, "1.3.6.1.2.1.25.2.1.4", "/mnt/tank", 65_536, 200_000_000, 50_000_000);
        HostStorage(agent, 2, "1.3.6.1.2.1.25.2.1.4", "/", 4_096, 5_000_000, 1_000_000);
        HostStorage(agent, 3, "1.3.6.1.2.1.25.2.1.2", "Physical memory", 1_024, 16_000_000, 9_000_000);

        SnmpReport report = await SnmpTopology.ReadAsync(new SnmpSession(agent, "public"), "192.168.1.10", null, Quick);

        Assert.Equal("nas", report.Kind);
        Assert.Equal(2, report.Bays);
        Assert.Equal(["ada0: WDC WD20EFZX-68AWUN0", "ada1: WDC WD20EFZX-68AWUN0"], report.Disks.Select(disk => disk.Name));
        Assert.Equal(["ok", "warning"], report.Disks.Select(disk => disk.State));
        Assert.Equal(1_953_514_584L * 1024, report.Disks[0].Bytes);

        SnmpVolume volume = Assert.Single(report.Volumes);
        Assert.Equal(("/mnt/tank", "ok", 13_107_200_000_000L, 9_830_400_000_000L), (volume.Name, volume.State, volume.Bytes, volume.FreeBytes));
    }

    [Theory]
    [InlineData("DS920+", 4)]
    [InlineData("Synology DS1821+", 8)]
    [InlineData("ts-453d", 4)]
    [InlineData("TS-h973AX", 9)]
    [InlineData("RS4021xs+", 16)]
    [InlineData("DS9999", 0)]
    [InlineData("", 0)]
    [InlineData(null, 0)]
    public void The_bays_come_from_the_model_name(string? model, int bays)
    {
        Assert.Equal(bays, SnmpTopology.BaysOf(model));
    }

    [Theory]
    [InlineData("3.64 TB", 4_002_222_325_104L)]
    [InlineData("931.51 GB", 1_000_201_246_474L)]
    [InlineData("1,79 TB", 1_968_125_813_719L)]
    [InlineData("500 MiB", 524_288_000L)]
    [InlineData("12 KB", 12_288L)]
    [InlineData("--", 0L)]
    [InlineData(null, 0L)]
    public void The_sizes_written_as_text_are_read_in_binary_bytes(string? text, long bytes)
    {
        Assert.Equal(bytes, SnmpTopology.Bytes(text));
    }

    private static void SynologyDisk(FakeAgent agent, int index, string id, string model, string type, int status, int celsius)
    {
        agent.Text($"1.3.6.1.4.1.6574.2.1.1.2.{index}", id);
        agent.Text($"1.3.6.1.4.1.6574.2.1.1.3.{index}", model);
        agent.Text($"1.3.6.1.4.1.6574.2.1.1.4.{index}", type);
        agent.Int($"1.3.6.1.4.1.6574.2.1.1.5.{index}", status);
        agent.Int($"1.3.6.1.4.1.6574.2.1.1.6.{index}", celsius);
    }

    private static void QnapDisk(FakeAgent agent, int index, string name, string temperature, int status, string model, string capacity, string smart)
    {
        agent.Text($"1.3.6.1.4.1.24681.1.2.11.1.2.{index}", name);
        agent.Text($"1.3.6.1.4.1.24681.1.2.11.1.3.{index}", temperature);
        agent.Int($"1.3.6.1.4.1.24681.1.2.11.1.4.{index}", status);
        agent.Text($"1.3.6.1.4.1.24681.1.2.11.1.5.{index}", model);
        agent.Text($"1.3.6.1.4.1.24681.1.2.11.1.6.{index}", capacity);
        agent.Text($"1.3.6.1.4.1.24681.1.2.11.1.7.{index}", smart);
    }

    private static void HostDevice(FakeAgent agent, int index, string type, string description, int status, int media, int removable, long kilobytes)
    {
        agent.Set($"1.3.6.1.2.1.25.3.2.1.2.{index}", () => Oid(type));
        agent.Text($"1.3.6.1.2.1.25.3.2.1.3.{index}", description);
        agent.Int($"1.3.6.1.2.1.25.3.2.1.5.{index}", status);
        if (media > 0)
        {
            agent.Int($"1.3.6.1.2.1.25.3.6.1.2.{index}", media);
            agent.Int($"1.3.6.1.2.1.25.3.6.1.3.{index}", removable);
            agent.Int($"1.3.6.1.2.1.25.3.6.1.4.{index}", kilobytes);
        }
    }

    private static void HostStorage(FakeAgent agent, int index, string type, string description, int unit, int size, int used)
    {
        agent.Set($"1.3.6.1.2.1.25.2.3.1.2.{index}", () => Oid(type));
        agent.Text($"1.3.6.1.2.1.25.2.3.1.3.{index}", description);
        agent.Int($"1.3.6.1.2.1.25.2.3.1.4.{index}", unit);
        agent.Int($"1.3.6.1.2.1.25.2.3.1.5.{index}", size);
        agent.Int($"1.3.6.1.2.1.25.2.3.1.6.{index}", used);
    }

    private static SnmpValue Oid(string dotted) => new(SnmpValue.ObjectId, Ber.Oid(SnmpPdu.Oid(dotted)));
}
