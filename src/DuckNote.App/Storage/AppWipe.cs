using System.IO;
using DuckNote.Core.Vault;
using DuckNote.Notes.Library;
using DuckNote.Notes.Settings;

namespace DuckNote.App.Storage;

/// <summary>La disinstallazione dei dati: ogni file della cartella sovrascritto, poi la cartella via.</summary>
public static class AppWipe
{
    public static void Remove()
    {
        RemoveEngine();
        RemoveLibrary();

        if (!Directory.Exists(AppPaths.Folder))
        {
            return;
        }

        try
        {
            foreach (string path in Directory.EnumerateFiles(AppPaths.Folder, "*", SearchOption.AllDirectories))
            {
                if (!path.Equals(AppPaths.Lock, StringComparison.OrdinalIgnoreCase))
                {
                    SecureFile.Shred(path);
                }
            }

            Directory.Delete(AppPaths.Folder, recursive: true);

            // la cartella duck e' condivisa con le altre app Duck: va via solo se resta vuota
            if (Path.GetDirectoryName(AppPaths.Folder) is { } duck
                && Path.GetFileName(duck).Equals("duck", StringComparison.OrdinalIgnoreCase)
                && !Directory.EnumerateFileSystemEntries(duck).Any())
            {
                Directory.Delete(duck);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // la cartella col file di blocco aperto resta: sparisce col prossimo avvio vuoto
        }
    }

    /// <summary>
    /// La cartella dei libri: pagine, riquadri e manifesto coperti e tolti, i file cifrati tolti
    /// (senza la cassaforte non si aprono piu'). I file che DuckNote non ha scritto restano.
    /// </summary>
    private static void RemoveLibrary()
    {
        try
        {
            LibraryFolder plain = new(AppPaths.Library);
            plain.Read();
            plain.Remove(SecureFile.Shred);
            LibraryFolder.RemoveSealed(AppPaths.Library);

            if (Directory.Exists(AppPaths.Library) && !Directory.EnumerateFileSystemEntries(AppPaths.Library).Any())
            {
                Directory.Delete(AppPaths.Library);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // quello che resta si toglie a mano
        }
    }

    /// <summary>La cartella del motore web della mappa (solo Windows): niente della nota, ma va via lo stesso.</summary>
    private static void RemoveEngine()
    {
        if (Path.GetDirectoryName(AppPaths.WebEngine) is not { } local || !Directory.Exists(local))
        {
            return;
        }

        try
        {
            Directory.Delete(local, recursive: true);

            if (Path.GetDirectoryName(local) is { } duck && !Directory.EnumerateFileSystemEntries(duck).Any())
            {
                Directory.Delete(duck);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // il motore e' ancora aperto: i suoi file si tolgono a mano o al prossimo "Cancella"
        }
    }
}
