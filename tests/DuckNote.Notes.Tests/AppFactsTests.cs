using System.Runtime.InteropServices;
using System.Text;
using DuckNote.Notes.Calendar;
using DuckNote.Notes.Maps;
using DuckNote.Notes.Settings;

namespace DuckNote.Notes.Tests;

public sealed class AppFactsTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "ducknote-facts-" + Guid.NewGuid().ToString("N"));

    public AppFactsTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Theory]
    [InlineData(0, "0 byte")]
    [InlineData(1023, "1023 byte")]
    [InlineData(1536, "1,5 KB")]
    [InlineData(3250586, "3,1 MB")]
    [InlineData(1342177280, "1,25 GB")]
    public void Sizes_read_the_italian_way(long bytes, string said)
    {
        Assert.Equal(said, AppFacts.Size(bytes));
    }

    [Theory]
    [InlineData(10, 0, 22631, "Windows 11")]
    [InlineData(10, 0, 22000, "Windows 11")]
    [InlineData(10, 0, 19045, "Windows 10")]
    [InlineData(6, 3, 9600, "Windows 8.1")]
    public void Windows_10_and_11_are_told_apart_by_the_build(int major, int minor, int build, string name)
    {
        Assert.Equal(name, AppFacts.WindowsName(new Version(major, minor, build)));
    }

    [Fact]
    public void The_system_and_the_runtime_say_the_machine()
    {
        Assert.Contains(" · ", AppFacts.System());
        Assert.StartsWith(".NET", AppFacts.Runtime());
        Assert.Equal("x64", AppFacts.Machine(Architecture.X64));
        Assert.Equal("x86, 32 bit", AppFacts.Machine(Architecture.X86));
    }

    [Fact]
    public void The_data_folder_is_counted_with_its_subfolders()
    {
        File.WriteAllBytes(Path.Combine(_folder, "note.xaml"), new byte[1000]);
        File.WriteAllBytes(Path.Combine(_folder, "settings.json"), new byte[200]);
        Directory.CreateDirectory(Path.Combine(_folder, "copie"));
        File.WriteAllBytes(Path.Combine(_folder, "copie", "note.xaml.bak"), new byte[848]);

        (long bytes, int files) = AppFacts.Folder(_folder);

        Assert.Equal(2048, bytes);
        Assert.Equal(3, files);
        Assert.Equal("Occupa 2 KB in 3 file.", AppFacts.FolderText((bytes, files)));
        Assert.Equal((0L, 0), AppFacts.Folder(Path.Combine(_folder, "non-esiste")));
        Assert.Equal("È ancora vuota.", AppFacts.FolderText((0, 0)));
    }

    [Fact]
    public void The_note_says_sheets_maps_devices_cables_events_and_groups()
    {
        byte[] map = Encoding.UTF8.GetBytes("""
            { "v": 1, "current": "m1", "maps": [
              { "id": "m1", "name": "Sede", "nodes": [ { "id": "a" }, { "id": "b" }, { "id": "c" } ], "links": [ { "id": "l1" }, { "id": "l2" } ], "zones": [] },
              { "id": "m2", "name": "Casa", "nodes": [ { "id": "d" } ], "links": [], "zones": [] } ] }
            """);
        Agenda agenda = new();
        agenda.Items.Add(new AgendaItem { Id = Agenda.NewId(), Kind = AgendaKinds.Event, Title = "Rinnovo", Date = new DateOnly(2027, 4, 14) });
        byte[] groups = Encoding.UTF8.GetBytes("""{ "groups": [ { "id": "uffici", "name": "Uffici", "targets": ["10.0.0.0/24"] } ] }""");

        NoteFacts facts = AppFacts.Note(3, map, agenda.Write(), groups);

        Assert.Equal(new NoteFacts(3, 2, 4, 2, 1, 1), facts);
        Assert.Equal("3 pagine", facts.SheetsText);
        Assert.Equal("2 mappe, 4 apparati e 2 cavi", facts.MapsText);
        Assert.Equal("1 voce nel calendario · 1 gruppo di scansione", facts.MoreText);
        Assert.Equal($"3 pagine · 2 mappe, 4 apparati e 2 cavi{Environment.NewLine}1 voce nel calendario · 1 gruppo di scansione", facts.Text);
        Assert.Equal((2, 4, 2), NetworkMap.Totals(map));
    }

    [Fact]
    public void An_empty_note_says_so()
    {
        NoteFacts facts = AppFacts.Note(1, null, null, null);

        Assert.Equal("1 pagina", facts.SheetsText);
        Assert.Equal("nessuna mappa", facts.MapsText);
        Assert.Equal("0 voci nel calendario · 0 gruppi di scansione", facts.MoreText);
        Assert.Equal((0, 0, 0), NetworkMap.Totals(Encoding.UTF8.GetBytes("non e' json")));
    }

    [Fact]
    public async Task The_sum_of_a_file_is_its_sha256_and_a_missing_file_says_so()
    {
        string path = Path.Combine(_folder, "programma.bin");
        await File.WriteAllTextAsync(path, "abc");

        Assert.Equal("BA7816BF8F01CFEA414140DE5DAE2223B00361A396177A9CB410FF61F20015AD", await AppFacts.Sum(path));

        // la somma e' quella del programma in uso: un aggiornamento che ne scrive un altro non la cambia
        await File.WriteAllTextAsync(path, "un'altra versione");
        Assert.Equal("BA7816BF8F01CFEA414140DE5DAE2223B00361A396177A9CB410FF61F20015AD", await AppFacts.Sum(path));

        await Assert.ThrowsAsync<FileNotFoundException>(() => AppFacts.Sum(Path.Combine(_folder, "non-c-e.bin")));
    }
}
