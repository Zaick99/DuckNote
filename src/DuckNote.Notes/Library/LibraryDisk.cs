namespace DuckNote.Notes.Library;

/// <summary>Le scritture dei libri: tutto o niente, e i nomi delle cartelle che non sono pagine.</summary>
internal static class LibraryDisk
{
    /// <summary>
    /// Il contenuto va in un file accanto, forzato sul disco, e solo allora prende il posto del
    /// vecchio: un'interruzione lascia il file di prima intero. Un file aperto da un altro
    /// programma (antivirus, sincronizzazione) fa riprovare qualche volta; poi l'errore arriva.
    /// </summary>
    public static void WriteAtomically(string path, byte[] content)
    {
        string temporary = path + ".tmp";

        using (FileStream file = new(temporary, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
        {
            file.Write(content);
            file.Flush(flushToDisk: true);
        }

        for (int attempt = 1; ; attempt++)
        {
            try
            {
                File.Move(temporary, path, overwrite: true);
                return;
            }
            catch (Exception problem) when (problem is IOException or UnauthorizedAccessException && attempt < 4)
            {
                Thread.Sleep(120 * attempt);
            }
        }
    }

    /// <summary>I file che la lettura salta: nascosti, scritture a meta', quelli di Windows e del Finder.</summary>
    public static bool Ignored(string name) =>
        name.StartsWith('.')
        || name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)
        || IsJunk(name);

    /// <summary>I file che il sistema mette da se' in una cartella: non la tengono in vita.</summary>
    public static bool IsJunk(string name) =>
        name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)
        || name.Equals("Thumbs.db", StringComparison.OrdinalIgnoreCase)
        || name.Equals(".DS_Store", StringComparison.Ordinal);

    private const string AsideSuffix = ".rovinato";

    /// <summary>Un file che non si apriva e che DuckNote ha messo da parte.</summary>
    public static bool IsAside(string path) => path.EndsWith(AsideSuffix, StringComparison.OrdinalIgnoreCase);

    /// <summary>Il nome che aveva un file messo da parte.</summary>
    public static string BeforeAside(string path)
    {
        string name = path[..^AsideSuffix.Length];
        int dot = name.LastIndexOf('.');
        return dot > 0 && name[(dot + 1)..].All(char.IsAsciiDigit) && Path.HasExtension(name[..dot]) ? name[..dot] : name;
    }

    /// <summary>
    /// Un file che non si apre non si butta e non si copre: resta accanto, con un nome che la
    /// lettura salta e che non prende il posto di uno messo da parte prima.
    /// </summary>
    public static bool SetAside(string path)
    {
        try
        {
            string aside = path + AsideSuffix;

            for (int n = 2; File.Exists(aside); n++)
            {
                aside = $"{path}.{n}{AsideSuffix}";
            }

            File.Move(path, aside);
            return true;
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public static IEnumerable<string> Files(string folder)
    {
        try
        {
            return Directory.Exists(folder) ? [.. Directory.EnumerateFiles(folder)] : [];
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    public static IEnumerable<string> Folders(string folder)
    {
        try
        {
            return Directory.Exists(folder) ? [.. Directory.EnumerateDirectories(folder)] : [];
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>Toglie la cartella se dentro non c'e' niente (o solo i file del sistema).</summary>
    public static void RemoveIfEmpty(string folder)
    {
        try
        {
            if (!Directory.Exists(folder))
            {
                return;
            }

            string[] inside = [.. Directory.EnumerateFileSystemEntries(folder)];

            if (inside.Any(entry => Directory.Exists(entry) || !IsJunk(Path.GetFileName(entry))))
            {
                return;
            }

            foreach (string junk in inside)
            {
                File.Delete(junk);
            }

            Directory.Delete(folder);
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
            // resta: la prossima volta
        }
    }

    /// <summary>Su Windows la cartella .ducknote e' nascosta come lo e' altrove (il punto davanti).</summary>
    public static void Hide(string folder)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        try
        {
            DirectoryInfo info = new(folder);

            if (!info.Attributes.HasFlag(FileAttributes.Hidden))
            {
                info.Attributes |= FileAttributes.Hidden;
            }
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
        }
    }
}
