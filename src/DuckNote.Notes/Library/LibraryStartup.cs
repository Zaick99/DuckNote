using DuckNote.Notes.Notebook;

namespace DuckNote.Notes.Library;

/// <summary>Da dove viene la nota aperta.</summary>
public enum LibraryStart
{
    /// <summary>Dalla cartella dei libri, com'era.</summary>
    Tree,

    /// <summary>La prima volta: la nota di prima (un file solo) e' diventata la cartella dei libri.</summary>
    Migrated,

    /// <summary>La cartella non c'era o non si leggeva: rifatta dalla copia intera.</summary>
    Restored,

    /// <summary>La copia intera e' piu' nuova della cartella (l'ha scritta una versione di prima): vale lei.</summary>
    Newer,

    /// <summary>Niente da nessuna parte: una nota nuova.</summary>
    Empty
}

/// <summary>
/// La nota aperta, da dove viene, quante pagine sono arrivate dalla cartella senza essere nel
/// manifesto (<see cref="Adopted"/>) e quante del manifesto mancavano (<see cref="Lost"/>).
/// <see cref="WriteError"/>: la cartella non si e' potuta scrivere (Documenti non accessibile,
/// disco pieno): la nota c'e' lo stesso e intanto si salva solo la copia intera.
/// </summary>
public sealed record LibraryOpened(NoteArchive? Archive, LibraryStart Start, int Adopted, int Lost, Exception? WriteError);

/// <summary>
/// L'apertura della nota con i libri: la cartella (<see cref="LibraryFolder"/>) e la copia intera
/// (lo zip di <see cref="NoteArchive"/>, in note.xaml o nella cassaforte) che DuckNote scrive ogni
/// tanto e alla chiusura. Le versioni di prima leggono e scrivono solo la copia intera: il segno
/// nel manifesto dice se dopo l'ultima copia di DuckNote l'ha scritta qualcun altro.
/// </summary>
public static class LibraryStartup
{
    /// <summary>
    /// Apre la nota. Dalla cartella se c'e' e se la copia intera e' quella che sa; altrimenti
    /// dalla copia intera, e la cartella si riscrive da li' (con dentro anche le pagine messe a
    /// mano nella cartella). Una cartella cifrata con accanto i resti di una in chiaro (una
    /// cifratura interrotta) prende anche le pagine di quella, poi la toglie con
    /// <paramref name="shred"/>. Una cartella in chiaro con accanto i resti di una cifrata che non
    /// si potra' piu' aprire li toglie se <paramref name="dropSealed"/>.
    /// </summary>
    public static LibraryOpened Open(LibraryFolder folder, byte[]? snapshot, Action<string> shred, bool dropSealed = false)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(shred);

        LibraryRead read = folder.Read();
        string stamp = LibraryFolder.StampOf(snapshot);
        NoteArchive? copy = NoteArchive.Load(snapshot);
        bool usable = read.Archive is { Pages.Count: > 0 };

        NoteArchive archive;
        LibraryStart start;

        if (usable && (copy is null || read.Stamp == stamp))
        {
            archive = read.Archive!;
            start = LibraryStart.Tree;
        }
        else if (copy is not null)
        {
            archive = copy;
            start = !read.HadManifest ? LibraryStart.Migrated : usable ? LibraryStart.Newer : LibraryStart.Restored;

            if (read.Archive is { } found)
            {
                Merge(archive, found, read.Adopted);

                // i fogli che la cartella aveva e la copia no (una copia di una versione di prima,
                // o rimessa da un backup) lasciano la cartella, ma non si perdono: vanno nel cestino
                NoteTrash trash = NoteTrash.Read(archive.Trash);

                if (trash.Collect(found, archive, DateTime.UtcNow) > 0)
                {
                    archive.Trash = trash.Write();
                }
            }
        }
        else
        {
            if (!folder.IsSealed && dropSealed)
            {
                LibraryFolder.RemoveSealed(folder.Root);
            }

            return new LibraryOpened(null, LibraryStart.Empty, 0, read.Lost, null);
        }

        LibraryFolder? plainLeft = null;

        if (folder.IsSealed && LibraryFolder.HasPlain(folder.Root))
        {
            plainLeft = new LibraryFolder(folder.Root);

            if (plainLeft.Read().Archive is { } left)
            {
                Merge(archive, left, [.. left.Pages.Select(page => page.Id).Where(id => archive.Pages.All(page => page.Id != id))]);
            }
        }

        Exception? error = null;

        if (start != LibraryStart.Tree || read.Adopted.Count > 0 || read.Lost > 0 || plainLeft is not null)
        {
            try
            {
                folder.Write(archive, stamp);

                if (start is LibraryStart.Restored or LibraryStart.Newer)
                {
                    folder.Sweep();
                }

                if (start != LibraryStart.Tree || plainLeft is not null)
                {
                    if (!folder.Verify(archive))
                    {
                        throw new IOException("La cartella dei libri appena scritta non si rilegge uguale.");
                    }

                    plainLeft?.Remove(shred);
                }
            }
            catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
            {
                error = problem;
            }
        }

        if (!folder.IsSealed && dropSealed && LibraryFolder.HasSealed(folder.Root))
        {
            LibraryFolder.RemoveSealed(folder.Root);
        }

        return new LibraryOpened(archive, start, read.Adopted.Count, read.Lost, error);
    }

    /// <summary>
    /// Aggiunge a <paramref name="archive"/> le pagine <paramref name="ids"/> di
    /// <paramref name="found"/>, nel loro libro (che si aggiunge se la nota non ce l'ha) e con i
    /// riquadri che mostrano.
    /// </summary>
    public static void Merge(NoteArchive archive, NoteArchive found, IReadOnlyCollection<string> ids)
    {
        archive.KeepInVolumes();

        foreach (ArchivedPage page in found.Pages.Where(page => ids.Contains(page.Id) && archive.Pages.All(mine => mine.Id != page.Id)))
        {
            if (archive.Volumes.All(volume => volume.Id != page.VolumeId) && found.Volumes.FirstOrDefault(volume => volume.Id == page.VolumeId) is { } volume)
            {
                archive.Volumes.Add(volume);
            }

            archive.Pages.Add(page);
        }

        foreach ((string entry, byte[] bytes) in found.Insets)
        {
            archive.Insets.TryAdd(entry, bytes);
        }

        archive.KeepInVolumes();
    }
}
