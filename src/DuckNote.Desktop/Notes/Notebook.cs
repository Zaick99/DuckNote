using System.Security.Cryptography;
using DuckNote.Notes.Notebook;
using DuckNote.Notes.Outline;
using DuckNote.Notes.Sheets;

namespace DuckNote.Desktop.Notes;

/// <summary>
/// Un foglio della nota: il suo documento (<see cref="SheetDoc"/>), il nome dato a mano e, per
/// non rifare il lavoro a ogni domanda, il testo, i titoli e lo XAML del file, ricalcolati solo
/// quando il foglio cambia.
/// </summary>
public sealed class Sheet(string id, SheetDoc doc, string name = "")
{
    private string? _text;
    private IReadOnlyList<Heading>? _headings;
    private byte[]? _xaml;

    public string Id { get; } = id;

    public SheetDoc Doc { get; private set; } = doc;

    public string Name { get; set; } = PageIds.Clean(name);

    /// <summary>Il libro in cui sta (vedi <see cref="Notebook.Volumes"/>).</summary>
    public string VolumeId { get; set; } = string.Empty;

    public string Title => PageIds.Title(Name);

    /// <summary>Cresce a ogni modifica: chi ha fotografato il foglio sa se la foto e' vecchia.</summary>
    public int Version { get; private set; }

    public void Replace(SheetDoc doc)
    {
        Doc = doc;
        Version++;
        _text = null;
        _headings = null;
        _xaml = null;
    }

    public string Text => _text ??= Doc.PlainText();

    public IReadOnlyList<Heading> Headings() => _headings ??= Doc.Headings();

    /// <summary>Lo XAML del foglio, come lo scrive (e lo legge) la versione WPF.</summary>
    public byte[] Xaml => _xaml ??= SheetXaml.Write(Doc);

    public OutlinePage Outline() => new(Id, Title, Headings(), Text);
}

/// <summary>
/// I fogli della nota e i byte dei riquadri, e il loro passaggio da e verso il file della nota
/// (<see cref="NoteArchive"/>: uno zip con un XAML per foglio, gli stessi della versione WPF).
/// </summary>
public sealed class Notebook
{
    private readonly List<Sheet> _sheets = [];

    /// <summary>Le pagine che questa versione non sa leggere: restano tali e quali, nel loro libro.</summary>
    private readonly List<ArchivedPage> _kept = [];

    public IReadOnlyList<Sheet> Sheets => _sheets;

    /// <summary>I libri, nell'ordine della barra laterale. Ce n'e' sempre almeno uno.</summary>
    public List<NoteVolume> Volumes { get; } = [];

    public NoteVolume? VolumeById(string id) => Volumes.FirstOrDefault(volume => volume.Id == id);

    /// <summary>Le pagine di un libro, nell'ordine della nota.</summary>
    public IEnumerable<Sheet> SheetsOf(NoteVolume volume) => _sheets.Where(sheet => sheet.VolumeId == volume.Id);

    /// <summary>I byte dei riquadri, per voce dello zip (riquadri/id.tipo).</summary>
    public Dictionary<string, byte[]> Insets { get; } = new(StringComparer.Ordinal);

    /// <summary>Le mappe della rete (mappa.json), se la nota ne ha.</summary>
    public byte[]? Map { get; set; }

    /// <summary>I gruppi di scansione (gruppi.json), se la nota ne ha.</summary>
    public byte[]? Groups { get; set; }

    /// <summary>Il calendario (calendario.json), se la nota ne ha.</summary>
    public byte[]? Calendar { get; set; }

    /// <summary>Il cestino della nota (vedi <see cref="NoteTrash"/>); null se e' vuoto.</summary>
    public byte[]? Trash { get; set; }

    /// <summary>Le voci del file scritte da una versione piu' nuova: si riscrivono tali e quali.</summary>
    public Dictionary<string, byte[]> Extras { get; } = new(StringComparer.Ordinal);

    /// <summary>Il file letto era di prima dei fogli: va riscritto.</summary>
    public bool NeedsRewrite { get; private set; }

    public static Notebook Of(SheetDoc first)
    {
        Notebook book = new();
        NoteVolume volume = NoteVolume.Fresh();
        book.Volumes.Add(volume);
        book._sheets.Add(new Sheet(PageIds.Fresh(), first) { VolumeId = volume.Id });
        return book;
    }

    /// <summary>Una pagina nuova, in fondo al libro dato (o al primo).</summary>
    public Sheet Add(NoteVolume? volume = null)
    {
        Sheet sheet = new(PageIds.Fresh(), SheetDoc.Blank()) { VolumeId = (volume ?? Volumes[0]).Id };
        int last = _sheets.FindLastIndex(other => other.VolumeId == sheet.VolumeId);
        _sheets.Insert(last < 0 ? _sheets.Count : last + 1, sheet);
        return sheet;
    }

    /// <summary>
    /// Un foglio gia' scritto (un intervento da modello), in fondo al libro col nome dato; il
    /// libro si fa, in fondo, se non c'e'.
    /// </summary>
    public Sheet Insert(string volumeName, SheetDoc doc, string name)
    {
        NoteVolume? volume = Volumes.FirstOrDefault(one => one.Title.Equals(volumeName, StringComparison.OrdinalIgnoreCase));

        if (volume is null)
        {
            volume = NoteVolume.Fresh(volumeName);
            Volumes.Add(volume);
        }

        Sheet sheet = new(PageIds.Fresh(), doc, name) { VolumeId = volume.Id };
        int last = _sheets.FindLastIndex(other => other.VolumeId == volume.Id);
        _sheets.Insert(last < 0 ? _sheets.Count : last + 1, sheet);
        return sheet;
    }

    /// <summary>Toglie una pagina. L'ultima di un libro resta: per toglierla si toglie il libro.</summary>
    public bool Remove(Sheet sheet) => _sheets.Count(other => other.VolumeId == sheet.VolumeId) > 1 && _sheets.Remove(sheet);

    /// <summary>Un libro nuovo, in fondo, con la sua prima pagina.</summary>
    public (NoteVolume Volume, Sheet First) AddVolume(string name)
    {
        NoteVolume volume = NoteVolume.Fresh(name);
        Volumes.Add(volume);
        return (volume, Add(volume));
    }

    /// <summary>Toglie un libro e le sue pagine; l'ultimo libro resta. Torna le pagine tolte.</summary>
    public IReadOnlyList<Sheet> RemoveVolume(NoteVolume volume)
    {
        if (Volumes.Count < 2 || !Volumes.Contains(volume))
        {
            return [];
        }

        List<Sheet> gone = [.. SheetsOf(volume)];
        Volumes.Remove(volume);
        _sheets.RemoveAll(gone.Contains);
        _kept.RemoveAll(page => page.VolumeId == volume.Id);
        return gone;
    }

    /// <summary>Sposta una pagina in fondo a un altro libro. L'ultima pagina di un libro resta.</summary>
    public bool MoveTo(Sheet sheet, NoteVolume volume)
    {
        if (sheet.VolumeId == volume.Id || !Volumes.Contains(volume) || _sheets.Count(other => other.VolumeId == sheet.VolumeId) < 2)
        {
            return false;
        }

        _sheets.Remove(sheet);
        sheet.VolumeId = volume.Id;
        int last = _sheets.FindLastIndex(other => other.VolumeId == volume.Id);
        _sheets.Insert(last < 0 ? _sheets.Count : last + 1, sheet);
        return true;
    }

    /// <summary>
    /// Sposta un libro al posto <paramref name="index"/> fra i libri (trascinato nella barra
    /// laterale): le sue pagine lo seguono, nel loro ordine. Torna false se resta dov'era.
    /// </summary>
    public bool MoveVolume(NoteVolume volume, int index)
    {
        int from = Volumes.IndexOf(volume);
        int to = Math.Clamp(index, 0, Volumes.Count - 1);

        if (from < 0 || from == to)
        {
            return false;
        }

        Volumes.RemoveAt(from);
        Volumes.Insert(to, volume);

        // le pagine in ordine di libro, ognuna dov'era dentro al suo
        List<Sheet> ordered = [.. Volumes.SelectMany(book => _sheets.Where(sheet => sheet.VolumeId == book.Id))];
        ordered.AddRange(_sheets.Where(sheet => !ordered.Contains(sheet)));
        _sheets.Clear();
        _sheets.AddRange(ordered);
        return true;
    }

    /// <summary>
    /// Sposta una pagina al posto <paramref name="index"/> fra le pagine di <paramref name="volume"/>
    /// (trascinata nella barra laterale; il posto e' quello che avra' dopo). Nello stesso libro
    /// cambia solo l'ordine; in un altro il suo file passera' nell'altra cartella. L'ultima pagina
    /// di un libro resta: si toglie il libro. Torna false se resta dov'era.
    /// </summary>
    public bool MovePage(Sheet sheet, NoteVolume volume, int index)
    {
        if (!_sheets.Contains(sheet) || !Volumes.Contains(volume))
        {
            return false;
        }

        bool across = sheet.VolumeId != volume.Id;

        if (across && _sheets.Count(other => other.VolumeId == sheet.VolumeId) < 2)
        {
            return false;
        }

        List<Sheet> others = [.. _sheets.Where(other => other.VolumeId == volume.Id && !ReferenceEquals(other, sheet))];
        int to = Math.Clamp(index, 0, others.Count);

        if (!across && _sheets.Where(other => other.VolumeId == volume.Id).ToList().IndexOf(sheet) == to)
        {
            return false;
        }

        _sheets.Remove(sheet);
        sheet.VolumeId = volume.Id;
        int at = to < others.Count ? _sheets.IndexOf(others[to])
            : others.Count > 0 ? _sheets.IndexOf(others[^1]) + 1
            : _sheets.Count;
        _sheets.Insert(at, sheet);
        return true;
    }

    public Sheet? ById(string id) => _sheets.FirstOrDefault(sheet => sheet.Id == id);

    public int IndexOf(Sheet sheet) => _sheets.IndexOf(sheet);

    /// <summary>Sposta un foglio al posto <paramref name="index"/> della nota (nel suo libro).</summary>
    public void Move(Sheet sheet, int index)
    {
        if (_sheets.Remove(sheet))
        {
            _sheets.Insert(Math.Clamp(index, 0, _sheets.Count), sheet);
        }
    }

    public static Notebook? Load(byte[]? bytes) => Load(NoteArchive.Load(bytes));

    /// <summary>
    /// La nota da uno zip o dalla cartella dei libri: le pagine in ordine di libro, un libro senza
    /// pagine saltato, una pagina che non si legge tenuta com'e' (vedi <see cref="_kept"/>).
    /// </summary>
    public static Notebook? Load(NoteArchive? archive)
    {
        if (archive is null)
        {
            return null;
        }

        archive.KeepInVolumes();
        Notebook book = new() { NeedsRewrite = archive.WasSingle };

        foreach (ArchivedVolume volume in archive.Volumes)
        {
            foreach (ArchivedPage page in archive.Pages.Where(page => page.VolumeId == volume.Id))
            {
                SheetDoc doc = SheetXaml.Read(page.Xaml, out bool readable);

                if (readable)
                {
                    book._sheets.Add(new Sheet(page.Id, doc, page.Name) { VolumeId = volume.Id });
                }
                else
                {
                    book._kept.Add(page);
                }
            }

            if (book._sheets.Any(sheet => sheet.VolumeId == volume.Id) || book._kept.Any(page => page.VolumeId == volume.Id))
            {
                book.Volumes.Add(new NoteVolume(volume.Id, volume.Name));
            }
        }

        foreach ((string entry, byte[] value) in archive.Insets)
        {
            book.Insets[entry] = value;
        }

        foreach ((string entry, byte[] value) in archive.Extras)
        {
            book.Extras[entry] = value;
        }

        book.Map = archive.Map;
        book.Groups = archive.Groups;
        book.Calendar = archive.Calendar;
        book.Trash = archive.Trash;

        if (book._sheets.Count == 0)
        {
            if (book._kept.Count == 0)
            {
                return null;
            }

            // solo pagine che non si leggono: restano, e accanto c'e' una pagina dove scrivere
            book.Add(book.Volumes[0]);
        }

        return book;
    }

    /// <summary>
    /// La nota come va nel file. I riquadri che nessun foglio usa piu' restano fuori; i loro byte
    /// restano in memoria finche' la nota e' aperta, per un Annulla che li rimetta.
    /// </summary>
    public NoteArchive Snapshot()
    {
        NoteArchive archive = new();
        archive.Volumes.AddRange(Volumes.Select(volume => volume.Archived()));
        archive.Pages.AddRange(_kept);

        foreach (Sheet sheet in _sheets)
        {
            archive.Pages.Add(new ArchivedPage(sheet.Id, sheet.Name, sheet.Xaml, sheet.VolumeId));

            foreach (InsetAddress inset in sheet.Doc.Insets())
            {
                if (Insets.TryGetValue(inset.Entry, out byte[]? bytes))
                {
                    archive.Insets[inset.Entry] = bytes;
                }
            }
        }

        // la mappa si sostituisce intera (mai riscritta sul posto): la foto puo' tenerne i byte
        archive.Map = Map;
        archive.Groups = Groups;
        archive.Calendar = Calendar;
        archive.Trash = Trash;

        foreach ((string entry, byte[] bytes) in Extras)
        {
            archive.Extras[entry] = bytes;
        }

        return archive;
    }

    public byte[] Save() => Snapshot().Save();

    /// <summary>Via la nota dalla memoria: i byte dei riquadri azzerati, i fogli dimenticati.</summary>
    public void Forget()
    {
        foreach (byte[] bytes in Insets.Values.Concat(Extras.Values))
        {
            CryptographicOperations.ZeroMemory(bytes);
        }

        foreach (byte[]? data in (byte[]?[])[Map, Groups, Calendar, Trash])
        {
            if (data is not null)
            {
                CryptographicOperations.ZeroMemory(data);
            }
        }

        Insets.Clear();
        Extras.Clear();
        _kept.Clear();
        Volumes.Clear();
        Map = null;
        Groups = null;
        Calendar = null;
        Trash = null;
        _sheets.Clear();
    }

    /// <summary>I byte di un riquadro, cercato per id (l'estensione dipende dal tipo).</summary>
    public byte[]? InsetBytes(string id) =>
        Insets.FirstOrDefault(pair => pair.Key.StartsWith($"riquadri/{id}.", StringComparison.Ordinal)).Value;
}

/// <summary>Le note che DuckNote scrive da se': quella di benvenuto e l'avviso di contenitore rovinato.</summary>
public static class Welcome
{
    public static SheetDoc Note() => Doc(
        (LineKind.Heading1, "DuckNote"),
        (LineKind.Text, "Note tecniche e scanner di rete nella stessa finestra."),
        (LineKind.Text, string.Empty),
        (LineKind.Text, "Scrivi un indirizzo e DuckNote lo controlla: il gateway 192.168.1.1, il NAS nas.casa.lan, " +
            "i DNS 1.1.1.1 e 1.0.0.1. Ogni indirizzo riconosciuto prende il colore del suo stato: verde " +
            "raggiungibile, rosso spento, grigio mai provato."),
        (LineKind.Text, string.Empty),
        (LineKind.Heading2, "Come si scrive"),
        (LineKind.Text, "Si scrive e si preme un tasto della barra: niente marcatori da ricordare. Grassetto, corsivo, " +
            "sottolineato, barrato, evidenziato, codice, titoli, elenchi, spunte, citazioni, tabelle, collegamenti."),
        (LineKind.Text, string.Empty),
        (LineKind.Todo, "provare una spunta, cliccandoci sopra"),
        (LineKind.Bullet, "una voce di elenco"),
        (LineKind.Quote, "Una citazione, per le cose dette da altri."),
        (LineKind.Text, string.Empty),
        (LineKind.Heading2, "Disegni, immagini e grafici"),
        (LineKind.Text, "Gli ultimi tasti della barra mettono nel testo un riquadro da disegno, un'immagine o un grafico. " +
            "Il testo gli gira attorno; i bordi si trascinano per cambiarne la misura."),
        (LineKind.Text, string.Empty));

    public static SheetDoc Damaged() => Doc(
        (LineKind.Heading1, "Il contenitore non si è lasciato leggere"),
        (LineKind.Text, "La verifica di integrità non torna: il file è stato troncato, alterato, o scritto da una versione diversa."),
        (LineKind.Text, "La nota NON viene sovrascritta e il salvataggio resta sospeso, così quel che c'è dentro non va perso."),
        (LineKind.Text, "Accanto al contenitore c'è una copia di poco precedente:"),
        (LineKind.Code, Path.Combine(DuckNote.Notes.Settings.AppPaths.Folder, "store.bin.bak")),
        (LineKind.Text, "Chiudi DuckNote, rinominala in store.bin e riapri."));

    private static SheetDoc Doc(params (LineKind Kind, string Text)[] lines)
    {
        SheetDoc doc = new();

        foreach ((LineKind kind, string text) in lines)
        {
            doc.Blocks.Add(SheetLine.Of(kind, text));
        }

        return doc;
    }
}
