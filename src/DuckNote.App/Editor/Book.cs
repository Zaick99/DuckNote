using System.Security.Cryptography;
using System.Windows.Documents;
using DuckNote.Notes.Code;
using DuckNote.Notes.Notebook;
using DuckNote.Notes.Outline;

namespace DuckNote.App.Editor;

/// <summary>Una pagina della nota: il suo documento e il nome che le si e' dato a mano.</summary>
public sealed class Sheet(string id, FlowDocument document, string name = "")
{
    public string Id { get; } = id;

    public FlowDocument Document { get; } = document;

    /// <summary>
    /// Il nome lo mette una persona, col tasto destro; il primo titolo del testo non lo
    /// rinomina: una pagina che si rinomina mentre si scrive non si ritrova piu'.
    /// </summary>
    public string Name { get; set; } = PageIds.Clean(name);

    /// <summary>Il libro in cui sta (vedi <see cref="Book.Volumes"/>).</summary>
    public string VolumeId { get; set; } = string.Empty;

    public string Title => PageIds.Title(Name);

    /// <summary>
    /// Sale a ogni modifica del testo: chi tiene da parte qualcosa di calcolato sul foglio (il
    /// testo, i titoli, gli indirizzi, il file da salvare) lo rifa' solo se e' cambiato.
    /// </summary>
    public int Version { get; private set; }

    public void Changed()
    {
        Version++;
        _text = null;
        _headings = null;
        _frames = null;
    }

    private InsetFrame[]? _frames;

    /// <summary>I riquadri (disegni, immagini, grafici) del foglio.</summary>
    public InsetFrame[] Frames => _frames ??= InsetRafts.Frames(Document);

    private string? _text;
    private IReadOnlyList<Heading>? _headings;
    private (int Version, byte[] Xaml, IReadOnlyList<Inset> Insets)? _photo;

    /// <summary>Il foglio come va nel file. Rifatto solo se il foglio e' cambiato.</summary>
    public (byte[] Xaml, IReadOnlyList<Inset> Insets) Photograph()
    {
        if (_photo is { } kept && kept.Version == Version)
        {
            return (kept.Xaml, kept.Insets);
        }

        // segnaposti dentro e cornici di nuovo fuori, a cronologia ferma: per chi scrive non e'
        // successo niente, e Annulla non deve trovarselo davanti (ne' rimettere copie vuote)
        (byte[] xaml, IReadOnlyList<Inset> insets) = Unrecorded.Run(Document, () =>
        {
            using InsetRafts.Folding folded = InsetRafts.Fold(Document);
            return (Doc.ToXaml(Document), folded.Insets);
        });

        // i blocchi di codice: la testa (nome, lingua, chiuso) nel file, il vestito di sempre
        if (CodeBlocks.In(Document) is { Length: > 0 } code)
        {
            xaml = CodeXaml.Wrap(xaml, [.. code.Select(CodeBlocks.HeadOf)]);
        }

        _photo = (Version, xaml, insets);

        return (xaml, insets);
    }

    public string Text => _text ??= Doc.PlainText(Document);

    public IReadOnlyList<Heading> Headings() => _headings ??= ReadHeadings();

    private List<Heading> ReadHeadings()
    {
        List<Heading> found = [];
        Paragraph[] rows = Doc.Rows(Document);

        for (int i = 0; i < rows.Length; i++)
        {
            Look look = Looks.Of(rows[i]);

            if (look is Look.Heading1 or Look.Heading2 or Look.Heading3)
            {
                found.Add(new Heading(Doc.LineOf(rows[i]).Trim(), look - Look.Heading1 + 1, i));
            }
        }

        return found;
    }

    public OutlinePage Outline() => new(Id, Title, Headings(), Text);
}

/// <summary>Le pagine della nota e il loro passaggio da e verso il file (vedi <see cref="NoteArchive"/>).</summary>
public sealed class Book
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

    /// <summary>Il file letto era di prima delle pagine, o portava margini vecchi: va riscritto.</summary>
    public bool NeedsRewrite { get; private set; }

    /// <summary>Le mappe della rete (mappa.json), se la nota ne ha: si sostituiscono intere, mai sul posto.</summary>
    public byte[]? Map { get; set; }

    /// <summary>I gruppi di scansione (gruppi.json), se la nota ne ha: si sostituiscono interi.</summary>
    public byte[]? Groups { get; set; }

    /// <summary>Il calendario (calendario.json), se la nota ne ha: si sostituisce intero.</summary>
    public byte[]? Calendar { get; set; }

    /// <summary>Il cestino della nota (vedi <see cref="NoteTrash"/>); null se e' vuoto.</summary>
    public byte[]? Trash { get; set; }

    /// <summary>Le voci del file scritte da una versione piu' nuova: si riscrivono tali e quali.</summary>
    public Dictionary<string, byte[]> Extras { get; } = new(StringComparer.Ordinal);

    public static Book Of(FlowDocument first)
    {
        Book book = new();
        NoteVolume volume = NoteVolume.Fresh();
        book.Volumes.Add(volume);
        book._sheets.Add(new Sheet(PageIds.Fresh(), first) { VolumeId = volume.Id });

        return book;
    }

    /// <summary>Una pagina nuova, in fondo al libro dato (o al primo).</summary>
    public Sheet Add(NoteVolume? volume = null)
    {
        FlowDocument document = Doc.Empty();
        document.Blocks.Add(Doc.Row());
        Sheet sheet = new(PageIds.Fresh(), document) { VolumeId = (volume ?? Volumes[0]).Id };
        int last = _sheets.FindLastIndex(other => other.VolumeId == sheet.VolumeId);
        _sheets.Insert(last < 0 ? _sheets.Count : last + 1, sheet);

        return sheet;
    }

    /// <summary>
    /// Un foglio gia' scritto (un intervento da modello), in fondo al libro col nome dato; il
    /// libro si fa, in fondo, se non c'e'.
    /// </summary>
    public Sheet Insert(string volumeName, FlowDocument document, string name)
    {
        NoteVolume volume = Volumes.FirstOrDefault(one => one.Title.Equals(volumeName, StringComparison.OrdinalIgnoreCase)) ?? Shelve(volumeName);
        Palette.Retint(document);
        Sheet sheet = new(PageIds.Fresh(), document, name) { VolumeId = volume.Id };
        int last = _sheets.FindLastIndex(other => other.VolumeId == volume.Id);
        _sheets.Insert(last < 0 ? _sheets.Count : last + 1, sheet);
        return sheet;
    }

    private NoteVolume Shelve(string name)
    {
        NoteVolume volume = NoteVolume.Fresh(name);
        Volumes.Add(volume);
        return volume;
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

    /// <summary>
    /// Toglie un libro e le sue pagine. L'ultimo libro non si toglie: la nota ne ha sempre uno.
    /// Torna le pagine tolte (per chi le mostrava).
    /// </summary>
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

    /// <summary>Sposta una pagina in fondo a un altro libro. L'ultima pagina di un libro resta: si toglie il libro.</summary>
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

    public static Book? Load(byte[]? bytes) => Load(NoteArchive.Load(bytes));

    /// <summary>
    /// La nota da uno zip o dalla cartella dei libri. Le pagine si mettono in ordine di libro; un
    /// libro senza pagine si salta. Una pagina che non si legge resta com'e' (vedi <see cref="_kept"/>).
    /// </summary>
    public static Book? Load(NoteArchive? archive)
    {
        if (archive is null)
        {
            return null;
        }

        archive.KeepInVolumes();
        Book book = new() { NeedsRewrite = archive.WasSingle };

        foreach (ArchivedVolume volume in archive.Volumes)
        {
            foreach (ArchivedPage page in archive.Pages.Where(page => page.VolumeId == volume.Id))
            {
                if (Doc.FromXaml(page.Xaml) is not { } document)
                {
                    book._kept.Add(page);
                    continue;
                }

                InsetRafts.Unfold(document, address => archive.Insets.GetValueOrDefault(address.Entry));
                book.NeedsRewrite |= Flatten(document);
                Palette.Retint(document);
                book._sheets.Add(new Sheet(page.Id, document, page.Name) { VolumeId = volume.Id });
            }

            if (book._sheets.Any(sheet => sheet.VolumeId == volume.Id) || book._kept.Any(page => page.VolumeId == volume.Id))
            {
                book.Volumes.Add(new NoteVolume(volume.Id, volume.Name));
            }
        }

        book.Map = archive.Map;
        book.Groups = archive.Groups;
        book.Calendar = archive.Calendar;
        book.Trash = archive.Trash;

        foreach ((string entry, byte[] value) in archive.Extras)
        {
            book.Extras[entry] = value;
        }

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

    /// <summary>La nota pronta da scrivere, tutta nel thread dell'interfaccia (solo a chiusura, blocco, cifratura).</summary>
    public byte[] Save() => Snapshot().Save();

    /// <summary>
    /// Fotografa la nota: i fogli diventano XAML qui, nel thread dell'interfaccia (un documento
    /// si legge solo da li'), ma solo quelli cambiati dall'ultima volta; gli altri riusano la
    /// fotografia che avevano. Comprimere (<see cref="NoteArchive.Save"/>), cifrare e scrivere
    /// si possono poi fare altrove.
    /// </summary>
    public NoteArchive Snapshot()
    {
        NoteArchive archive = new();

        archive.Volumes.AddRange(Volumes.Select(volume => volume.Archived()));
        archive.Pages.AddRange(_kept);

        foreach (Sheet sheet in _sheets)
        {
            (byte[] xaml, IReadOnlyList<Inset> insets) = sheet.Photograph();
            archive.Pages.Add(new ArchivedPage(sheet.Id, sheet.Name, xaml, sheet.VolumeId));

            foreach (Inset inset in insets)
            {
                archive.Insets[inset.Address.Entry] = inset.Bytes;
            }
        }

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

    /// <summary>Via la nota dalla memoria: i byte dei riquadri azzerati, i documenti svuotati.</summary>
    public void Forget()
    {
        foreach (Sheet sheet in _sheets)
        {
            foreach (InsetFrame frame in InsetRafts.Frames(sheet.Document))
            {
                CryptographicOperations.ZeroMemory(frame.Inset.Bytes);
            }

            sheet.Document.Blocks.Clear();
        }

        foreach (byte[] bytes in Extras.Values)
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

        Extras.Clear();
        _kept.Clear();
        Volumes.Clear();
        Map = null;
        Groups = null;
        Calendar = null;
        Trash = null;
        _sheets.Clear();
    }

    /// <summary>Le note vecchie avevano il margine automatico fra le righe: lo si toglie (non alle separazioni).</summary>
    private static bool Flatten(FlowDocument document)
    {
        bool changed = false;

        foreach (Paragraph row in Doc.Rows(document))
        {
            if (row.Margin != Doc.Flush && !Looks.Is(row, Look.Rule))
            {
                row.Margin = Doc.Flush;
                changed = true;
            }
        }

        return changed;
    }
}
