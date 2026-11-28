using System.Security.Cryptography;

namespace DuckNote.Core.Vault;

public static class SecureFile
{
    private static readonly DateTime Pinned = new(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private const int ChunkSize = 65536;

    public static void PinTimestamps(string path)
    {
        if (!File.Exists(path))
        {
            return;
        }

        try
        {
            File.SetCreationTimeUtc(path, Pinned);
            File.SetLastWriteTimeUtc(path, Pinned);
            File.SetLastAccessTimeUtc(path, Pinned);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    public static void Shred(string path)
    {
        if (!File.Exists(path))
        {
            return;
        }

        try
        {
            long length = new FileInfo(path).Length;
            if (length > 0)
            {
                Overwrite(path, length);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static void Overwrite(string path, long length)
    {
        using FileStream file = File.OpenWrite(path);
        byte[] noise = RandomNumberGenerator.GetBytes((int)Math.Min(length, ChunkSize));

        for (long written = 0; written < length;)
        {
            int take = (int)Math.Min(noise.Length, length - written);
            file.Write(noise, 0, take);
            written += take;
        }

        file.Flush();
    }

    /// <summary>
    /// Scrive tutto o niente: il contenuto va in un file accanto, si forza sul disco e solo
    /// allora prende il posto del vecchio. Un'interruzione lascia il file di prima intatto (al
    /// massimo resta il .tmp, che la scrittura dopo sovrascrive). Se il file e' aperto da un
    /// altro programma (antivirus, sincronizzazione) si riprova qualche volta; poi l'errore
    /// arriva a chi ha chiesto di scrivere.
    /// </summary>
    public static void WriteAtomically(string path, byte[] content)
    {
        ArgumentNullException.ThrowIfNull(content);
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
                break;
            }
            catch (Exception problem) when (problem is IOException or UnauthorizedAccessException && attempt < MoveAttempts)
            {
                Thread.Sleep(MoveWaitMs * attempt);
            }
        }

        PinTimestamps(path);
    }

    private const int MoveAttempts = 4;
    private const int MoveWaitMs = 120;
}
