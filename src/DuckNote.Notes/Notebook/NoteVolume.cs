using DuckNote.Notes.Library;

namespace DuckNote.Notes.Notebook;

/// <summary>
/// Un libro della nota, in memoria: un id, un nome (vuoto: "Libro") e, sui fogli, chi ci sta
/// dentro. Su disco e' una cartella (vedi <see cref="LibraryFolder"/>), nello zip una riga di
/// "libri.txt" (vedi <see cref="NoteArchive"/>).
/// </summary>
public sealed class NoteVolume(string id, string name)
{
    private string _name = PageIds.Clean(name);

    public string Id { get; } = id;

    public string Name
    {
        get => _name;
        set => _name = PageIds.Clean(value);
    }

    public string Title => _name.Length > 0 ? _name : LibraryNames.UntitledVolume;

    public static NoteVolume Fresh(string? name = null) => new(PageIds.Fresh(), name ?? NoteArchive.FirstVolumeName);

    public ArchivedVolume Archived() => new(Id, Name);

    /// <summary>Il nome per un libro nuovo: "Libro 2", "Libro 3"... il primo che non c'e' gia'.</summary>
    public static string NextName(IEnumerable<NoteVolume> shelf)
    {
        List<NoteVolume> books = [.. shelf];
        HashSet<string> taken = new(books.Select(book => book.Title), StringComparer.OrdinalIgnoreCase);

        for (int n = books.Count + 1; ; n++)
        {
            string name = $"{LibraryNames.UntitledVolume} {n}";

            if (!taken.Contains(name))
            {
                return name;
            }
        }
    }
}
