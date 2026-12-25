using System.Security.Cryptography;
using System.Windows.Documents;
using DuckNote.Notes.Code;
using DuckNote.Notes.Hosts;
using DuckNote.Notes.Notebook;
using DuckNote.Notes.Outline;
using DuckNote.Notes.Sheets;

namespace DuckNote.App.Editor;

/// <summary>
/// Una pagina della nota: il suo documento e il nome che le si e' dato a mano. Il documento WPF
/// si costruisce la prima volta che la pagina si guarda (<see cref="Document"/>): costa, e una
/// nota ha centinaia di pagine che in una giornata non si aprono. Fino ad allora la pagina e'
/// quella del file, byte per byte, e il testo, i titoli, gli indirizzi e i collegamenti li dice
/// <see cref="SheetGlance"/>.
/// </summary>
public sealed class Sheet
{
    private readonly byte[]? _source;
    private readonly IReadOnlyList<Inset> _stored = [];
    private readonly SheetGlance? _glance;
    private FlowDocument? _document;

    public Sheet(string id, FlowDocument document, string name = "")
    {
        Id = id;
        Name = PageIds.Clean(name);
        _document = document;
    }

    /// <summary>Una pagina letta dal file e non ancora aperta, coi suoi riquadri.</summary>
    public Sheet(string id, byte[] xaml, SheetGlance glance, IReadOnlyList<Inset> insets, string name)
    {
        Id = id;
        Name = PageIds.Clean(name);
        _source = xaml;
        _glance = glance;
        _stored = insets;
        _photo = (Version, xaml, insets);
    }

    public string Id { get; }

    /// <summary>La pagina com'e' nel file, se nessuno l'ha ancora aperta.</summary>
    internal SheetDoc? Stored() => _document is null && _source is { } file ? SheetXaml.Read(file) : null;

    /// <summary>Il documento c'e' gia': chi passa in rassegna tutte le pagine salta le altre.</summary>
    public bool IsOpen => _document is not null;

    /// <summary>La pagina dei fogli l'ha gia' preparata (indirizzi colorati, riquadri collegati).</summary>
    public bool IsDressed { get; set; }

    /// <summary>Il documento da mostrare e modificare; la prima volta si costruisce dal file.</summary>
    public FlowDocument Document => _document ??= Open(_source!, _stored);

    /// <summary>
    /// Il documento di un file. Se WPF non legge quello che <see cref="SheetGlance"/> ha letto
    /// (una misura scritta male, per esempio) si apre quello che si e' capito: il file resta
    /// com'era finche' non si scrive nella pagina.
    /// </summary>
    private static FlowDocument Open(byte[] xaml, IReadOnlyList<Inset> insets)
    {
        FlowDocument document = Doc.FromXaml(xaml) ?? Doc.FromXaml(SheetXaml.Write(SheetXaml.Read(xaml))) ?? Doc.Empty();
        Prepare(document, address => insets.FirstOrDefault(inset => inset.Address.Entry == address.Entry)?.Bytes);
        return document;
    }

    /// <summary>I riquadri al loro posto, le righe senza margini vecchi, i colori del tema. Vero se c'erano margini da togliere.</summary>
    internal static bool Prepare(FlowDocument document, Func<InsetAddress, byte[]?> bytesOf)
    {
        InsetRafts.Unfold(document, bytesOf);
        bool changed = Flatten(document);
        Palette.Retint(document);
        return changed;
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

    /// <summary>La pagina va via dalla memoria: i byte dei riquadri azzerati, il documento svuotato.</summary>
    public void Forget()
    {
        IEnumerable<Inset> live = _document is null ? [] : InsetRafts.Frames(_document).Select(frame => frame.Inset);

        foreach (Inset inset in _stored.Concat(live))
        {
            CryptographicOperations.ZeroMemory(inset.Bytes);
        }

        _document?.Blocks.Clear();
    }

    /// <summary>
    /// Il nome lo mette una persona, col tasto destro; il primo titolo del testo non lo
    /// rinomina: una pagina che si rinomina mentre si scrive non si ritrova piu'.
    /// </summary>
    public string Name { get; set; }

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
        _hosts = null;
        _links = null;
    }

    /// <summary>Nessuno l'ha toccata da quando e' stata letta: quello che ne dice il file vale ancora.</summary>
    private SheetGlance? Glance => Version == 0 ? _glance : null;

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

    public string Text => _text ??= Glance?.Text ?? Doc.PlainText(Document);

    public IReadOnlyList<Heading> Headings() => _headings ??= Glance?.Headings ?? ReadHeadings();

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

    private IReadOnlyList<(Paragraph? Row, HostToken Token)>? _hosts;

    /// <summary>
    /// Gli indirizzi scritti, non quelli dentro il codice, con la riga in cui stanno (null in una
    /// pagina che nessuno ha toccato: li' il cursore non sta scrivendo).
    /// </summary>
    public IReadOnlyList<(Paragraph? Row, HostToken Token)> Hosts => _hosts ??= Glance is { } glance
        ? [.. glance.Hosts.Select(token => ((Paragraph?)null, token))]
        : [.. Doc.Rows(Document).Where(row => !Looks.Is(row, Look.Code)).SelectMany(row => HostTokens.Find(Doc.LineOf(row)).Select(token => ((Paragraph?)row, token)))];

    private IReadOnlyList<string>? _links;

    /// <summary>Gli indirizzi dei collegamenti, ognuno una volta.</summary>
    public IReadOnlyList<string> Links => _links ??= Glance?.Links
        ?? [.. Doc.Rows(Document).SelectMany(row => Doc.LinksIn(row.Inlines)).Distinct(StringComparer.Ordinal)];

    public OutlinePage Outline() => new(Id, Title, Headings(), Text);
}

/// <summary>Le pagine della nota e il loro passaggio da e verso il file (vedi <see cref="NoteArchive"/>).</summary>
public sealed class Book
{
    private readonly List<Sheet> _sheets = [];

    /// <summary>Le pagine che questa versione non sa leggere: restano tali e quali, nel loro libro.</summary>
    private readonly List<ArchivedPage> _kept = [];

    public IReadOnlyList<ArchivedPage> Unreadable => _kept;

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

    public static Book Of(FlowDocument first, string name = "")
    {
        Book book = new();
        NoteVolume volume = NoteVolume.Fresh();
        book.Volumes.Add(volume);
        book._sheets.Add(new Sheet(PageIds.Fresh(), first, name) { VolumeId = volume.Id });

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
        NoteVolume volume = Volumes.FirstOrDefault(one => one.Title.Equals(volumeName, StringComparison.OrdinalIgnoreCase)
            || (DuckNote.Notes.Calendar.Intervention.IsVolume(volumeName) && DuckNote.Notes.Calendar.Intervention.IsVolume(one.Title))) ?? Shelve(volumeName);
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

    /// <summary>Toglie una pagina. Un libro ne ha sempre una: al posto dell'ultima ne arriva una bianca.</summary>
    public bool Remove(Sheet sheet)
    {
        int at = _sheets.IndexOf(sheet);

        if (at < 0)
        {
            return false;
        }

        Refill(sheet, at);
        return _sheets.Remove(sheet);
    }

    /// <summary>L'unica pagina di un libro se ne va: una bianca prende il suo posto.</summary>
    private void Refill(Sheet leaving, int at)
    {
        if (!_sheets.Any(other => other.VolumeId == leaving.VolumeId && !ReferenceEquals(other, leaving)))
        {
            FlowDocument blank = Doc.Empty();
            blank.Blocks.Add(Doc.Row());
            _sheets.Insert(at + 1, new Sheet(PageIds.Fresh(), blank) { VolumeId = leaving.VolumeId });
        }
    }

    /// <summary>
    /// La pagina di benvenuto mai toccata, scritta nell'altra lingua (la lingua si e' cambiata):
    /// si riscrive in quella dell'app, col nome che DuckNote aveva dato al libro. Vero se c'era.
    /// </summary>
    public bool Retell()
    {
        int at = _sheets.FindIndex(sheet => WelcomePage.IsForeign(sheet.Name, sheet.Stored));

        if (at < 0)
        {
            return false;
        }

        Sheet page = _sheets[at];
        _sheets[at] = new Sheet(page.Id, Welcome.Note(), Welcome.Title) { VolumeId = page.VolumeId };

        if (VolumeById(page.VolumeId) is { } home && NoteArchive.IsFirstVolumeName(home.Title))
        {
            home.Name = NoteArchive.FirstVolumeName;
        }

        return true;
    }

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

    /// <summary>Sposta una pagina in fondo a un altro libro. Se era l'unica del suo, li' ne resta una bianca.</summary>
    public bool MoveTo(Sheet sheet, NoteVolume volume)
    {
        if (sheet.VolumeId == volume.Id || !Volumes.Contains(volume) || !_sheets.Contains(sheet))
        {
            return false;
        }

        Refill(sheet, _sheets.IndexOf(sheet));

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
        List<Sheet> others = [.. _sheets.Where(other => other.VolumeId == volume.Id && !ReferenceEquals(other, sheet))];
        int to = Math.Clamp(index, 0, others.Count);

        if (!across && _sheets.Where(other => other.VolumeId == volume.Id).ToList().IndexOf(sheet) == to)
        {
            return false;
        }

        if (across)
        {
            Refill(sheet, _sheets.IndexOf(sheet));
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

        // le pagine sono indipendenti: su una nota grande si leggono tutte insieme
        (ArchivedPage Page, SheetGlance? Glance)[] read = [.. archive.Pages.AsParallel().AsOrdered()
            .Select(page => page with { Xaml = XmlText.Repair(page.Xaml) }).Select(page => (page, SheetGlance.Of(page.Xaml)))];

        foreach (ArchivedVolume volume in archive.Volumes)
        {
            foreach ((ArchivedPage page, SheetGlance? glance) in read.Where(one => one.Page.VolumeId == volume.Id))
            {
                if (glance is not null)
                {
                    Inset[] insets =
                    [
                        .. glance.Insets.DistinctBy(address => address.Entry)
                            .Where(address => archive.Insets.ContainsKey(address.Entry))
                            .Select(address => new Inset(address, archive.Insets[address.Entry]))
                    ];
                    book._sheets.Add(new Sheet(page.Id, page.Xaml, glance, insets, page.Name) { VolumeId = volume.Id });
                    continue;
                }

                // non e' fatto come i nostri fogli: se WPF lo legge si apre adesso, se no resta da parte
                if (Doc.FromXaml(page.Xaml) is not { } document)
                {
                    book._kept.Add(page);
                    continue;
                }

                book.NeedsRewrite |= Sheet.Prepare(document, address => archive.Insets.GetValueOrDefault(address.Entry));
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
            sheet.Forget();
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
}
