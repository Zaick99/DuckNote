using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace DuckNote.Notes.Notebook;

/// <summary>
/// Una pagina come sta su disco: identificativo, nome dato a mano, XAML del documento e il libro
/// in cui sta (<see cref="ArchivedVolume"/>; vuoto: nel primo).
/// </summary>
public sealed record ArchivedPage(string Id, string Name, byte[] Xaml, string VolumeId = "");

/// <summary>
/// La nota non entra nei limiti con cui si rilegge: non si salva (il file di prima resta), e chi
/// salva lo dice. E' un errore di scrittura come un disco pieno, quindi una IOException.
/// </summary>
public sealed class NoteTooLargeException(string message) : IOException(message);

/// <summary>Un libro: un nome e le sue pagine (quelle con il suo <see cref="Id"/>), nell'ordine della nota.</summary>
public sealed record ArchivedVolume(string Id, string Name);

/// <summary>
/// Il file della nota: uno zip con una voce per pagina ("{id}.xaml"), i byte dei riquadri
/// sotto "riquadri/", le mappe della rete in "mappa.json" e "pagine.txt" con ordine e nomi
/// (id, tab, nome), e "libri.txt" con i libri (id, tab, nome, tab, le pagine separate da virgole).
/// Le note di prima delle pagine sono un XAML solo, non uno zip: si leggono come una pagina senza
/// nome; quelle di prima dei libri hanno le pagine in un libro solo (<see cref="KeepInVolumes"/>).
/// Le voci che questa versione non conosce (scritte da una versione piu' nuova) si tengono e si
/// riscrivono com'erano.
/// </summary>
public sealed class NoteArchive
{
    public const string IndexEntry = "pagine.txt";

    public const string VolumesEntry = "libri.txt";

    /// <summary>Il nome del libro in cui vanno le pagine di una nota di prima dei libri.</summary>
    public static string FirstVolumeName => L.T("Note");

    /// <summary>Il nome che DuckNote da' da solo al primo libro, in una qualsiasi delle lingue.</summary>
    public static bool IsFirstVolumeName(string title) => L.Same(title, "Note");

    public const string MapEntry = "mappa.json";

    public const string GroupsEntry = "gruppi.json";

    public const string CalendarEntry = "calendario.json";

    /// <summary>Il segno di DuckNote nella copia intera (vedi <see cref="DuckNote.Notes.Library.CopyMark"/>).</summary>
    public const string MarkEntry = "storia.json";

    /// <summary>Il cestino: i fogli e i libri tolti, per riprenderli (vedi <see cref="NoteTrash"/>).</summary>
    public const string TrashEntry = "cestino.json";

    /// <summary>Le voci di dati (JSON in UTF-8) che la nota porta oltre ai fogli.</summary>
    private static readonly string[] DataEntries = [MapEntry, GroupsEntry, CalendarEntry, TrashEntry];

    public List<ArchivedPage> Pages { get; } = [];

    /// <summary>I libri, nell'ordine della barra laterale.</summary>
    public List<ArchivedVolume> Volumes { get; } = [];

    /// <summary>Byte dei riquadri, per nome di voce (vedi <see cref="InsetAddress.Entry"/>).</summary>
    public Dictionary<string, byte[]> Insets { get; } = new(StringComparer.Ordinal);

    private readonly Dictionary<string, byte[]> _data = new(StringComparer.Ordinal);

    /// <summary>Le mappe della rete (vedi <see cref="Maps.NetworkMap"/>); null se la nota non ne ha.</summary>
    public byte[]? Map { get => Data(MapEntry); set => Data(MapEntry, value); }

    /// <summary>I gruppi di scansione (vedi <see cref="Groups.ScanGroups"/>); null se la nota non ne ha.</summary>
    public byte[]? Groups { get => Data(GroupsEntry); set => Data(GroupsEntry, value); }

    /// <summary>Il calendario (vedi <see cref="DuckNote.Notes.Calendar.Agenda"/>); null se la nota non ne ha.</summary>
    public byte[]? Calendar { get => Data(CalendarEntry); set => Data(CalendarEntry, value); }

    /// <summary>Il cestino (vedi <see cref="NoteTrash"/>); null se e' vuoto.</summary>
    public byte[]? Trash { get => Data(TrashEntry); set => Data(TrashEntry, value); }

    /// <summary>Il segno della copia intera; non e' contenuto della nota, e nella cartella dei libri sta nel manifesto.</summary>
    public byte[]? Mark { get; set; }

    /// <summary>L'impronta del contenuto: la stessa per la stessa nota, comunque sia compressa.</summary>
    public string Digest()
    {
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

        void Text(string text) => Bytes(Encoding.UTF8.GetBytes(text));

        void Bytes(byte[] bytes)
        {
            hash.AppendData(BitConverter.GetBytes(bytes.Length));
            hash.AppendData(bytes);
        }

        foreach (ArchivedVolume volume in Volumes)
        {
            Text("libro/" + volume.Id);
            Text(PageIds.Clean(volume.Name));

            foreach (ArchivedPage page in Pages.Where(page => page.VolumeId == volume.Id))
            {
                Text("pagina/" + page.Id);
                Text(PageIds.Clean(page.Name));
                Bytes(page.Xaml);
            }
        }

        foreach ((string entry, byte[] bytes) in Insets.Concat(_data).Concat(Extras).OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            Text(entry);
            Bytes(bytes);
        }

        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    /// <summary>Le voci sconosciute, per nome: tornano nel file tali e quali.</summary>
    public Dictionary<string, byte[]> Extras { get; } = new(StringComparer.Ordinal);

    /// <summary>Il file letto era una nota di una pagina sola, di prima che le pagine esistessero.</summary>
    public bool WasSingle { get; private init; }

    public static bool IsZip(byte[]? bytes) => bytes is { Length: > 1 } && bytes[0] == 'P' && bytes[1] == 'K';

    /// <summary>
    /// I limiti di lettura: una nota vera ci sta comoda (foto comprese), uno zip costruito per
    /// riempire la memoria (una voce che si gonfia a gigabyte, decine di migliaia di voci) no.
    /// La lettura si ferma al limite anche se l'intestazione dello zip dichiara meno.
    /// </summary>
    public const int MaxEntries = 20_000;

    public const long MaxEntryBytes = 64L * 1024 * 1024;

    public const long MaxTotalBytes = 512L * 1024 * 1024;

    /// <summary>Il posto per il lucchetto: un file sigillato pesa un poco piu' del suo contenuto.</summary>
    private const long SealRoom = 4096;

    /// <summary>
    /// La nota entra nei limiti con cui si rilegge (<see cref="MaxEntryBytes"/>, <see cref="MaxTotalBytes"/>,
    /// <see cref="MaxEntries"/>)? Se no, <see cref="NoteTooLargeException"/>: e' meglio non salvare,
    /// e dirlo, che scrivere una nota che al prossimo avvio non si apre o perde un foglio.
    /// </summary>
    public void CheckLimits()
    {
        List<(string What, long Size)> entries =
        [
            .. Pages.Select(page => (L.F($"la pagina «{(page.Name.Length > 0 ? page.Name : L.T("senza titolo"))}»"), (long)page.Xaml.Length)),
            .. Insets.Select(pair => (L.T("un riquadro (immagine, disegno o grafico)"), (long)pair.Value.Length)),
            .. _data.Where(pair => pair.Value.Length > 0).Select(pair => (L.Quote(pair.Key), (long)pair.Value.Length)),
            .. Extras.Where(pair => !IsKnown(pair.Key)).Select(pair => (L.Quote(pair.Key), (long)pair.Value.Length))
        ];

        if (entries.Count + 2 > MaxEntries)
        {
            throw new NoteTooLargeException(L.F($"La nota ha {entries.Count} parti, oltre le {MaxEntries} che DuckNote rilegge: non si salva per non scriverla illeggibile. Togli qualche riquadro e riprova."));
        }

        long total = 0;

        foreach ((string what, long size) in entries)
        {
            if (size > MaxEntryBytes - SealRoom)
            {
                throw new NoteTooLargeException(L.F($"{char.ToUpperInvariant(what[0])}{what[1..]} pesa {Megabytes(size)}, oltre i {Megabytes(MaxEntryBytes)} che DuckNote rilegge: la nota non si salva per non scriverla illeggibile. Riducilo (un'immagine più piccola) e riprova."));
            }

            total += size;
        }

        if (total > MaxTotalBytes - (SealRoom * entries.Count))
        {
            throw new NoteTooLargeException(L.F($"La nota pesa {Megabytes(total)}, oltre i {Megabytes(MaxTotalBytes)} che DuckNote rilegge: non si salva per non scriverla illeggibile. Togli o riduci qualche immagine e riprova."));
        }
    }

    private static string Megabytes(long bytes) => string.Create(System.Globalization.CultureInfo.CurrentCulture, $"{bytes / (1024.0 * 1024.0):0.#} MB");

    public byte[] Save()
    {
        CheckLimits();
        using MemoryStream stream = new();

        using (ZipArchive zip = new(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            StringBuilder index = new();

            foreach (ArchivedPage page in Pages)
            {
                index.Append(page.Id).Append('\t').Append(PageIds.Clean(page.Name)).Append('\n');
                Write(zip, $"{page.Id}.xaml", page.Xaml);
            }

            foreach ((string entry, byte[] bytes) in Insets)
            {
                Write(zip, entry, bytes);
            }

            foreach ((string entry, byte[] bytes) in _data)
            {
                if (bytes.Length > 0)
                {
                    Write(zip, entry, bytes);
                }
            }

            foreach ((string entry, byte[] bytes) in Extras)
            {
                if (!IsKnown(entry))
                {
                    Write(zip, entry, bytes);
                }
            }

            Write(zip, IndexEntry, Encoding.UTF8.GetBytes(index.ToString()));

            if (Mark is { Length: > 0 } mark)
            {
                Write(zip, MarkEntry, mark);
            }

            if (Volumes.Count > 0)
            {
                StringBuilder volumes = new();

                foreach (ArchivedVolume volume in Volumes)
                {
                    IEnumerable<string> pages = Pages.Where(page => page.VolumeId == volume.Id).Select(page => page.Id);
                    volumes.Append(volume.Id).Append('\t').Append(PageIds.Clean(volume.Name)).Append('\t').AppendJoin(',', pages).Append('\n');
                }

                Write(zip, VolumesEntry, Encoding.UTF8.GetBytes(volumes.ToString()));
            }
        }

        return stream.ToArray();
    }

    /// <summary>Null se i byte non sono una nota leggibile.</summary>
    public static NoteArchive? Load(byte[]? bytes)
    {
        if (bytes is not { Length: > 0 })
        {
            return null;
        }

        if (!IsZip(bytes))
        {
            NoteArchive single = new() { WasSingle = true };
            single.Pages.Add(new ArchivedPage(PageIds.Fresh(), string.Empty, bytes));
            single.KeepInVolumes();
            return single;
        }

        try
        {
            using MemoryStream stream = new(bytes, writable: false);
            using ZipArchive zip = new(stream, ZipArchiveMode.Read);

            if (zip.Entries.Count > MaxEntries)
            {
                return null;
            }

            NoteArchive archive = new();
            Budget budget = new();

            foreach ((string id, string name) in Index(zip, budget))
            {
                if (Read(zip, $"{id}.xaml", budget) is { } xaml)
                {
                    archive.Pages.Add(new ArchivedPage(id, name, xaml));
                }
            }

            foreach (string entry in DataEntries)
            {
                // una versione di prima si e' portata dietro la storia che sta in testa ai file della cartella
                archive.Data(entry, Read(zip, entry, budget) is { } data ? DuckNote.Notes.Library.DataStory.Split(data).Data : null);
            }

            archive.ReadVolumes(Read(zip, VolumesEntry, budget));
            archive.Mark = Read(zip, MarkEntry, budget);

            foreach (ZipArchiveEntry entry in zip.Entries)
            {
                if (entry.FullName.StartsWith("riquadri/", StringComparison.Ordinal) && Read(zip, entry.FullName, budget) is { } inset)
                {
                    archive.Insets[entry.FullName] = inset;
                }
                else if (!IsKnown(entry.FullName) && !entry.FullName.EndsWith('/') && Read(zip, entry.FullName, budget) is { } extra)
                {
                    archive.Extras[entry.FullName] = extra;
                }
            }

            if (archive.Pages.Count == 0)
            {
                return null;
            }

            archive.KeepInVolumes();
            return archive;
        }
        catch (Exception error) when (error is InvalidDataException or IOException)
        {
            return null;
        }
    }

    /// <summary>
    /// Le voci che questa versione scrive da se': l'indice, le pagine (anche quelle rimaste
    /// fuori dall'indice, che sono avanzi), i riquadri e le mappe.
    /// </summary>
    private static bool IsKnown(string entry) =>
        entry == IndexEntry
        || entry == VolumesEntry
        || entry == MarkEntry
        || DataEntries.Contains(entry)
        || entry.StartsWith("riquadri/", StringComparison.Ordinal)
        || (!entry.Contains('/') && entry.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Ogni pagina in un libro che c'e': senza libri (una nota di prima) se ne fa uno,
    /// <see cref="FirstVolumeName"/>; una pagina senza libro, o con uno che non c'e', va nel primo.
    /// I libri restano anche vuoti: un libro appena creato non ha ancora pagine.
    /// </summary>
    public void KeepInVolumes()
    {
        if (Volumes.Count == 0)
        {
            Volumes.Add(new ArchivedVolume(PageIds.Fresh(), FirstVolumeName));
        }

        HashSet<string> known = [.. Volumes.Select(volume => volume.Id)];
        string first = Volumes[0].Id;

        for (int i = 0; i < Pages.Count; i++)
        {
            if (!known.Contains(Pages[i].VolumeId))
            {
                Pages[i] = Pages[i] with { VolumeId = first };
            }
        }
    }

    /// <summary>I libri di "libri.txt": id, nome e le pagine; un id doppio o non valido si salta.</summary>
    private void ReadVolumes(byte[]? written)
    {
        if (written is null)
        {
            return;
        }

        Dictionary<string, string> owner = new(StringComparer.Ordinal);

        foreach (string line in Encoding.UTF8.GetString(written).Split('\n'))
        {
            string[] parts = line.Split('\t');
            string id = parts[0].Trim();

            if (!PageIds.IsValid(id) || Volumes.Any(volume => volume.Id == id))
            {
                continue;
            }

            Volumes.Add(new ArchivedVolume(id, parts.Length > 1 ? PageIds.Clean(parts[1]) : string.Empty));

            foreach (string page in parts.Length > 2 ? parts[2].Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries) : [])
            {
                owner.TryAdd(page, id);
            }
        }

        for (int i = 0; i < Pages.Count; i++)
        {
            if (owner.TryGetValue(Pages[i].Id, out string? volume))
            {
                Pages[i] = Pages[i] with { VolumeId = volume };
            }
        }
    }

    /// <summary>Le voci di dati che la nota porta oltre ai fogli: mappa, gruppi, calendario.</summary>
    public static IReadOnlyList<string> DataEntryNames => DataEntries;

    public byte[]? DataOf(string entry) => Data(entry);

    public void SetData(string entry, byte[]? bytes)
    {
        if (!DataEntries.Contains(entry))
        {
            throw new ArgumentException(L.F($"{entry}: non e' una voce di dati della nota."), nameof(entry));
        }

        Data(entry, bytes);
    }

    /// <summary>
    /// Lo stesso contenuto, byte per byte: libri, pagine (ordine, nomi, libro, XAML), riquadri,
    /// dati e voci sconosciute. Serve a controllare una copia appena scritta rileggendola.
    /// </summary>
    public bool SameContent(NoteArchive other)
    {
        ArgumentNullException.ThrowIfNull(other);

        return Volumes.SequenceEqual(other.Volumes)
            && Pages.Count == other.Pages.Count
            && Pages.Zip(other.Pages).All(pair => pair.First.Id == pair.Second.Id && pair.First.Name == pair.Second.Name
                && pair.First.VolumeId == pair.Second.VolumeId && pair.First.Xaml.AsSpan().SequenceEqual(pair.Second.Xaml))
            && Same(Insets, other.Insets)
            && Same(_data, other._data)
            && Same(Extras, other.Extras);
    }

    private static bool Same(Dictionary<string, byte[]> mine, Dictionary<string, byte[]> theirs) =>
        mine.Count == theirs.Count
        && mine.All(pair => theirs.TryGetValue(pair.Key, out byte[]? bytes) && bytes.AsSpan().SequenceEqual(pair.Value));

    private byte[]? Data(string entry) => _data.GetValueOrDefault(entry);

    private void Data(string entry, byte[]? bytes)
    {
        if (bytes is { Length: > 0 })
        {
            _data[entry] = bytes;
        }
        else
        {
            _data.Remove(entry);
        }
    }

    private static List<(string Id, string Name)> Index(ZipArchive zip, Budget budget)
    {
        if (Read(zip, IndexEntry, budget) is not { } index)
        {
            return [];
        }

        List<(string, string)> listed = [];

        foreach (string line in Encoding.UTF8.GetString(index).Split('\n'))
        {
            string[] parts = line.Split('\t', 2);
            string id = parts[0].Trim();

            if (PageIds.IsValid(id))
            {
                listed.Add((id, parts.Length > 1 ? PageIds.Clean(parts[1]) : string.Empty));
            }
        }

        return listed;
    }

    private static void Write(ZipArchive zip, string name, byte[] bytes)
    {
        using Stream entry = zip.CreateEntry(name, CompressionLevel.Optimal).Open();
        entry.Write(bytes);
    }

    /// <summary>Quanto si e' gia' letto dello zip, contro <see cref="MaxTotalBytes"/>.</summary>
    private sealed class Budget
    {
        public long Used { get; set; }
    }

    /// <summary>
    /// Una voce dello zip, a pezzi e contando: oltre <see cref="MaxEntryBytes"/> (o oltre il totale)
    /// lo zip non e' una nota (InvalidDataException), qualunque misura dichiari l'intestazione.
    /// </summary>
    private static byte[]? Read(ZipArchive zip, string name, Budget budget)
    {
        if (zip.GetEntry(name) is not { } entry)
        {
            return null;
        }

        if (entry.Length > MaxEntryBytes)
        {
            throw new InvalidDataException(L.F($"{name}: voce troppo grande."));
        }

        using Stream content = entry.Open();
        using MemoryStream raw = new();
        byte[] chunk = new byte[81920];
        int read;

        while ((read = content.Read(chunk, 0, chunk.Length)) > 0)
        {
            budget.Used += read;

            if (raw.Length + read > MaxEntryBytes || budget.Used > MaxTotalBytes)
            {
                throw new InvalidDataException(L.F($"{name}: oltre i limiti di lettura della nota."));
            }

            raw.Write(chunk, 0, read);
        }

        return raw.ToArray();
    }
}
