using System.IO;
using System.Security.Cryptography;
using DuckNote.App.Storage;
using DuckNote.Core.Vault;
using DuckNote.Notes.Library;
using DuckNote.Notes.Notebook;
using DuckNote.Notes.Settings;

namespace DuckNote.App.Vault;

/// <summary>
/// La nota su disco, la stessa per le due app. Due posti:
/// <list type="bullet">
/// <item>la cartella dei libri (<see cref="AppPaths.Library"/>): un libro per cartella, una pagina
/// per file; con la cassaforte tutto cifrato, nomi compresi, con chiavi che stanno solo nella
/// cassaforte (<see cref="LibraryKeys"/>). Si scrive a ogni salvataggio, solo quello che cambia;</item>
/// <item>la copia intera, lo zip di sempre (note.xaml, o la sezione Note della cassaforte): ogni
/// quarto d'ora, alla chiusura e al blocco. La leggono le versioni di prima, e da li' la cartella
/// si rifa' se sparisce. Se la cartella non si scrive (Documenti non accessibile, disco pieno) la
/// copia si scrive a ogni salvataggio, come prima dei libri: la nota non si perde.</item>
/// </list>
/// Si usa dal thread delle scritture (<see cref="Write"/>) e, a scritture finite, da quello
/// dell'interfaccia (apertura, cifratura, cambio password, blocco).
/// </summary>
public sealed class NoteStore(VaultSession vault, string? root = null) : IDisposable
{
    public static readonly TimeSpan CopyEvery = TimeSpan.FromMinutes(15);

    private LibraryFolder? _folder;

    private LibraryKeys? _keys;

    private DateTime _lastCopy = DateTime.UtcNow;

    private DateTime _lastBackup = DateTime.MinValue;

    public string Root { get; } = root ?? AppPaths.Library;

    /// <summary>Perche' la cartella dei libri non si e' scritta l'ultima volta (null: si scrive).</summary>
    public Exception? TreeProblem { get; private set; }

    public bool IsSealed => _folder?.IsSealed == true;

    /// <summary>
    /// Apre la nota: dalla cartella dei libri, dalla copia intera se e' piu' nuova o la cartella
    /// manca, la prima volta dalla nota di prima (che diventa la cartella). Con la cassaforte
    /// aperta la cartella e' cifrata; con la cassaforte chiusa o danneggiata non si apre niente.
    /// </summary>
    public LibraryOpened Open()
    {
        Close();
        TreeProblem = null;
        _lastCopy = DateTime.UtcNow;
        bool sealedNote = VaultSession.Exists;
        byte[]? snapshot;

        if (sealedNote)
        {
            if (!vault.IsOpen || vault.IsDamaged)
            {
                return new LibraryOpened(null, LibraryStart.Empty, 0, 0, null);
            }

            snapshot = vault.Note;
            _keys = Keys();

            if (_keys is null)
            {
                // le chiavi dei libri non sono andate nella cassaforte: niente cartella, solo la copia
                return new LibraryOpened(NoteArchive.Load(snapshot), LibraryStart.Restored, 0, 0, TreeProblem);
            }

            _folder = new LibraryFolder(Root, Lock(_keys));
        }
        else
        {
            snapshot = ReadPlain(AppPaths.Note);
            _folder = new LibraryFolder(Root);
        }

        LibraryOpened opened = LibraryStartup.Open(_folder, snapshot, SecureFile.Shred, dropSealed: !sealedNote && !File.Exists(VaultSession.Backup));
        TreeProblem = opened.WriteError;

        if (opened.Archive is { } archive && TreeProblem is null && _keys is { Count: > 1 })
        {
            FinishNewKey(archive);
        }

        return opened;
    }

    /// <summary>
    /// Scrive la nota: la cartella (solo quello che e' cambiato) e, ogni quarto d'ora o se
    /// <paramref name="full"/>, la copia intera. Un errore della copia arriva a chi salva; uno
    /// della cartella no, se la copia e' andata: la nota e' sul disco (<see cref="TreeProblem"/>).
    /// </summary>
    public void Write(NoteArchive photo, bool full = false)
    {
        bool copy = full || _folder is null || TreeProblem is not null || DateTime.UtcNow - _lastCopy >= CopyEvery;
        bool treeWritten = false;

        if (_folder is not null)
        {
            try
            {
                _folder.Write(photo);
                TreeProblem = null;
                treeWritten = true;
            }
            catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
            {
                TreeProblem = problem;
                copy = true;
            }
        }

        if (!copy)
        {
            return;
        }

        byte[] note = photo.Save();
        WriteCopy(note);
        _lastCopy = DateTime.UtcNow;

        if (treeWritten)
        {
            try
            {
                // la cartella sa che la copia sul disco e' questa: all'apertura vale la cartella
                _folder!.Write(photo, LibraryFolder.StampOf(note));
            }
            catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
            {
                TreeProblem = problem;
            }
        }
    }

    private void WriteCopy(byte[] note)
    {
        if (VaultSession.Exists)
        {
            vault.WriteNote(note);
            return;
        }

        AppPaths.Ensure();

        // la copia di prima, rinfrescata al massimo ogni quarto d'ora
        if (DateTime.UtcNow - _lastBackup >= CopyEvery && File.Exists(AppPaths.Note))
        {
            File.Copy(AppPaths.Note, AppPaths.NoteBackup, overwrite: true);
            _lastBackup = DateTime.UtcNow;
        }

        DiskFile.WriteAtomically(AppPaths.Note, note);
    }

    /// <summary>
    /// Attiva la cifratura. Prima la cartella cifrata accanto a quella in chiaro (scritta e
    /// riletta), poi la cassaforte con dentro la copia intera e le chiavi (<paramref name="create"/>:
    /// la nota, le chiavi), poi via la cartella in chiaro, coperta file per file. Se qualcosa non
    /// va prima della cassaforte, la cartella cifrata si toglie e resta tutto in chiaro com'era.
    /// </summary>
    public void Seal(NoteArchive photo, Action<byte[], byte[]> create)
    {
        byte[] note = photo.Save();
        LibraryKeys keys = LibraryKeys.Fresh();
        LibraryFolder sealedFolder = new(Root, Lock(keys));
        Exception? treeProblem = null;

        try
        {
            sealedFolder.Write(photo, LibraryFolder.StampOf(note));

            if (!sealedFolder.Verify(photo))
            {
                throw new IOException("La cartella dei libri cifrata non si rilegge uguale.");
            }
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
            sealedFolder.Remove(File.Delete);
            treeProblem = problem;

            if (LibraryFolder.HasPlain(Root))
            {
                keys.Dispose();
                throw new IOException("La cartella dei libri non si cifra: la cifratura non si attiva e resta tutto com'era.", problem);
            }
        }

        byte[] library = keys.Serialise();

        try
        {
            create(note, library);
        }
        catch
        {
            sealedFolder.Remove(File.Delete);
            keys.Dispose();
            throw;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(library);
        }

        LibraryFolder plain = _folder is { IsSealed: false } known ? known : Read(new LibraryFolder(Root));
        plain.Remove(SecureFile.Shred);
        _keys?.Dispose();
        _keys = keys;
        _folder = sealedFolder;
        TreeProblem = treeProblem;
        _lastCopy = DateTime.UtcNow;
    }

    /// <summary>
    /// Toglie la cifratura. Prima la cartella in chiaro (scritta e riletta), poi la cassaforte
    /// toglie se stessa lasciando la copia intera in chiaro (<see cref="VaultSession.Disable"/>),
    /// poi via la cartella cifrata. False se la cassaforte resta: la cartella in chiaro appena
    /// scritta si copre e si toglie.
    /// </summary>
    public bool Unseal(NoteArchive photo)
    {
        byte[] note = photo.Save();
        LibraryFolder plain = new(Root);
        Exception? treeProblem = null;

        try
        {
            plain.Write(photo, LibraryFolder.StampOf(note));

            if (!plain.Verify(photo))
            {
                throw new IOException("La cartella dei libri in chiaro non si rilegge uguale.");
            }
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
            // si va avanti lo stesso: la copia intera in chiaro c'e', la cartella si rifa' da li'
            plain.Remove(SecureFile.Shred);
            treeProblem = problem;
        }

        if (!vault.Disable(note))
        {
            plain.Remove(SecureFile.Shred);
            return false;
        }

        if (_folder is { IsSealed: true } sealedFolder)
        {
            sealedFolder.Remove(File.Delete);
        }

        LibraryFolder.RemoveSealed(Root);
        _keys?.Dispose();
        _keys = null;
        _folder = plain;
        TreeProblem = treeProblem;
        _lastCopy = DateTime.UtcNow;
        return true;
    }

    /// <summary>
    /// Il cambio di password cambia anche la chiave dei libri: chi aveva la vecchia password e una
    /// copia vecchia della cassaforte non apre la cartella di adesso. La chiave nuova va prima nella
    /// cassaforte accanto alla vecchia; poi ogni file passa alla nuova; poi la vecchia si toglie e
    /// <paramref name="change"/> cambia la password. Un'interruzione a meta' lascia una cartella
    /// che si apre lo stesso, e il passaggio finisce alla prossima apertura.
    /// </summary>
    public void ChangePassword(NoteArchive photo, Action change)
    {
        if (_keys is null || _folder is not { IsSealed: true } folder || TreeProblem is not null)
        {
            change();
            return;
        }

        _keys.AddFresh();

        try
        {
            SaveKeys();
        }
        catch
        {
            _keys.DropNewest();
            vault.Library = KeysSection();
            throw;
        }

        folder.Rewrite(photo);
        _keys.KeepOnlyCurrent();
        vault.Library = KeysSection();
        change();
    }

    /// <summary>Al blocco: le chiavi dei libri escono dalla memoria con la cassaforte.</summary>
    public void Close()
    {
        _keys?.Dispose();
        _keys = null;
        _folder = null;
    }

    public void Dispose() => Close();

    /// <summary>Cosa dire all'apertura, se c'e' qualcosa da dire oltre a "nota aperta".</summary>
    public string Describe(LibraryOpened opened)
    {
        string where = Shown(Root);
        List<string> said = [];

        said.Add(opened.Start switch
        {
            LibraryStart.Migrated => IsSealed
                ? $"La nota ora è divisa in libri e pagine, cifrati nomi compresi, in {where}."
                : $"La nota ora è divisa in libri e pagine: un libro per cartella, una pagina per file, in {where}.",
            LibraryStart.Restored => $"La cartella dei libri ({where}) non c'era o non si leggeva: rifatta dalla copia della nota.",
            LibraryStart.Newer => "La copia della nota scritta da una versione precedente di DuckNote era più nuova: la cartella dei libri ora è come lei.",
            _ => string.Empty
        });

        if (opened.Adopted > 0)
        {
            said.Add(opened.Adopted == 1 ? "1 pagina nuova dalla cartella dei libri." : $"{opened.Adopted} pagine nuove dalla cartella dei libri.");
        }

        if (opened.Lost > 0 && opened.Start == LibraryStart.Tree)
        {
            said.Add(opened.Lost == 1 ? "1 pagina non c'era più nella cartella dei libri." : $"{opened.Lost} pagine non c'erano più nella cartella dei libri.");
        }

        if (TreeProblem is not null)
        {
            said.Add($"La cartella dei libri ({where}) non si scrive: la nota si salva intera, come prima dei libri.");
        }

        return string.Join(" ", said.Where(text => text.Length > 0));
    }

    /// <summary>Il percorso come lo si dice: la cartella home abbreviata con ~ fuori da Windows.</summary>
    public static string Shown(string path)
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return !OperatingSystem.IsWindows() && home.Length > 0 && path.StartsWith(home + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            ? "~" + path[home.Length..]
            : path;
    }

    /// <summary>Le chiavi dei libri della cassaforte; se non ci sono ancora (cassaforte di prima dei libri) se ne fa una e si scrive.</summary>
    private LibraryKeys? Keys()
    {
        byte[]? section = vault.Library;

        try
        {
            if (LibraryKeys.Read(section) is { } known)
            {
                return known;
            }
        }
        finally
        {
            if (section is not null)
            {
                CryptographicOperations.ZeroMemory(section);
            }
        }

        LibraryKeys fresh = LibraryKeys.Fresh();
        _keys = fresh;

        try
        {
            SaveKeys();
            return fresh;
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            TreeProblem = problem;
            vault.Library = null;
            fresh.Dispose();
            return null;
        }
        finally
        {
            _keys = null;
        }
    }

    /// <summary>Un cambio di chiave interrotto: i file con la chiave vecchia passano alla nuova, poi la vecchia si toglie.</summary>
    private void FinishNewKey(NoteArchive archive)
    {
        try
        {
            _folder!.Rewrite(archive);
            _keys!.KeepOnlyCurrent();
            SaveKeys();
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
            // resta a meta': la cartella si apre lo stesso, si riprova alla prossima apertura
        }
    }

    private void SaveKeys()
    {
        vault.Library = KeysSection();
        vault.Save();
    }

    private byte[]? KeysSection()
    {
        if (_keys is null)
        {
            return null;
        }

        byte[] section = _keys.Serialise();

        try
        {
            return [.. section];
        }
        finally
        {
            CryptographicOperations.ZeroMemory(section);
        }
    }

    private static LibrarySeal Lock(LibraryKeys keys) => new(keys.Seal, keys.Open);

    private static LibraryFolder Read(LibraryFolder folder)
    {
        folder.Read();
        return folder;
    }

    private static byte[]? ReadPlain(string path)
    {
        try
        {
            return File.Exists(path) ? File.ReadAllBytes(path) : null;
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
