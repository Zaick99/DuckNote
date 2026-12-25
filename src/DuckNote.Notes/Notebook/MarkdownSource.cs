using System.IO.Compression;
using System.Text;

namespace DuckNote.Notes.Notebook;

/// <summary>
/// I file da importare: uno zip, una cartella o dei file scelti. I testi si leggono subito, le
/// immagini solo se un foglio le mostra. Non si esce mai dalla cartella scelta, non si seguono i
/// collegamenti del disco, e ci sono dei limiti: uno zip fatto apposta non riempie la memoria.
/// </summary>
public sealed class MarkdownSource
{
    public const int MostPages = 3000;
    public const int MostFiles = 50_000;
    public const long MostText = 4L * 1024 * 1024;
    public const long MostPicture = 24L * 1024 * 1024;
    public const long MostTotal = 256L * 1024 * 1024;

    private static readonly HashSet<string> TextKinds = new(StringComparer.OrdinalIgnoreCase) { ".md", ".markdown", ".mdown", ".mkd", ".txt" };

    /// <summary>Per percorso com'e' scritto: README.md e readme.md, da Linux o da uno zip, sono due file.</summary>
    private readonly Dictionary<string, Func<long, byte[]?>> _files = new(StringComparer.Ordinal);

    /// <summary>Senza badare alle maiuscole, per un collegamento scritto in un altro modo: il primo che c'e'.</summary>
    private readonly Dictionary<string, string> _loose = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _byName = new(StringComparer.OrdinalIgnoreCase);
    private long _left = MostTotal;

    private MarkdownSource(string name) => Name = name;

    /// <summary>Come si chiama quello che si importa: la cartella, lo zip senza estensione.</summary>
    public string Name { get; private set; }

    /// <summary>I testi, col loro percorso (barre in avanti), nell'ordine in cui si leggono.</summary>
    public SortedDictionary<string, string> Pages { get; } = new(Natural);

    /// <summary>File lasciati fuori: troppo grandi, troppi.</summary>
    public int Skipped { get; private set; }

    public static bool IsText(string path) => TextKinds.Contains(Path.GetExtension(path));

    // ------------------------------------------------------------------ da dove

    /// <summary>I file scelti: uno zip, o dei testi della stessa cartella. Le immagini si cercano accanto a loro.</summary>
    /// <exception cref="InvalidDataException">Lo zip non si legge.</exception>
    public static MarkdownSource FromFiles(IReadOnlyList<string> paths)
    {
        ArgumentOutOfRangeException.ThrowIfZero(paths.Count);

        if (paths.FirstOrDefault(path => Path.GetExtension(path).Equals(".zip", StringComparison.OrdinalIgnoreCase)) is { } zip)
        {
            return FromZip(File.ReadAllBytes(zip), Path.GetFileNameWithoutExtension(zip));
        }

        string root = Path.GetDirectoryName(Path.GetFullPath(paths[0]))!;
        MarkdownSource source = new(paths.Count == 1 ? Path.GetFileNameWithoutExtension(paths[0]) : Path.GetFileName(root)) { _root = root };

        foreach (string path in paths.Where(path => IsText(path) && Path.GetDirectoryName(Path.GetFullPath(path)) == root))
        {
            source.Add(Path.GetFileName(path), limit => ReadFile(path, limit));
        }

        return source;
    }

    /// <summary>Una cartella con quello che contiene; le cartelle nascoste (.obsidian, .git) no.</summary>
    public static MarkdownSource FromFolder(string folder)
    {
        string root = Path.GetFullPath(folder);
        MarkdownSource source = new(Path.GetFileName(Path.TrimEndingDirectorySeparator(root))) { _root = root };
        EnumerationOptions options = new() { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint, MaxRecursionDepth = 20 };

        foreach (string path in Directory.EnumerateFiles(root, "*", options).Take(MostFiles))
        {
            source.Add(Path.GetRelativePath(root, path).Replace('\\', '/'), limit => ReadFile(path, limit));
        }

        return source;
    }

    /// <exception cref="InvalidDataException">Lo zip non si legge.</exception>
    public static MarkdownSource FromZip(byte[] bytes, string name)
    {
        MarkdownSource source = new(name);
        ZipArchive zip = new(new MemoryStream(bytes, writable: false), ZipArchiveMode.Read);

        foreach (ZipArchiveEntry entry in zip.Entries.Take(MostFiles))
        {
            if (!entry.FullName.EndsWith('/') && !entry.FullName.EndsWith('\\'))
            {
                source.Add(entry.FullName.Replace('\\', '/'), limit => ReadEntry(entry, limit));
            }
        }

        source.EnterRoot();
        return source;
    }

    private string? _root;

    /// <summary>Uno zip con tutto dentro una cartella: si parte da li', col suo nome.</summary>
    private void EnterRoot()
    {
        string[] tops = [.. _files.Keys.Select(path => path.Split('/')[0]).Distinct(StringComparer.OrdinalIgnoreCase)];

        if (tops.Length != 1 || _files.Keys.Any(path => !path.Contains('/')))
        {
            return;
        }

        int cut = tops[0].Length + 1;
        Name = tops[0];
        (string Path, Func<long, byte[]?> Read)[] files = [.. _files.Select(file => (file.Key[cut..], file.Value))];
        (string Path, string Text)[] pages = [.. Pages.Select(pair => (pair.Key[cut..], pair.Value))];
        _files.Clear();
        _loose.Clear();
        _byName.Clear();
        Pages.Clear();

        foreach ((string path, Func<long, byte[]?> read) in files)
        {
            Keep(path, read);
        }

        foreach ((string path, string text) in pages)
        {
            Pages[path] = text;
        }
    }

    private void Add(string written, Func<long, byte[]?> read)
    {
        if (Tidy(written) is not { } path || path.Split('/').Any(part => part.StartsWith('.') || part is "__MACOSX" or "node_modules"))
        {
            return;
        }

        if (IsText(path))
        {
            if (Pages.Count >= MostPages || read(Math.Min(MostText, _left)) is not { } bytes)
            {
                Skipped++;
                return;
            }

            _left -= bytes.Length;
            Pages[path] = Decode(bytes);
        }

        Keep(path, read);
    }

    private void Keep(string path, Func<long, byte[]?> read)
    {
        _files[path] = read;
        _loose.TryAdd(path, path);
        _byName.TryAdd(path[(path.LastIndexOf('/') + 1)..], path);
    }

    // ------------------------------------------------------------------ cercare e leggere

    /// <summary>Un percorso senza «.», «..» e barre doppie; null se esce dalla cartella o se non e' un percorso relativo.</summary>
    internal static string? Tidy(string path)
    {
        List<string> parts = [];

        foreach (string part in path.Split('/'))
        {
            switch (part)
            {
                case "" or ".":
                    break;

                case "..":
                    if (parts.Count == 0)
                    {
                        return null;
                    }

                    parts.RemoveAt(parts.Count - 1);
                    break;

                default:
                    if (part.Contains(':') || part.Contains('\0'))
                    {
                        return null;
                    }

                    parts.Add(part);
                    break;
            }
        }

        return parts.Count > 0 ? string.Join('/', parts) : null;
    }

    /// <summary>
    /// Il file che un foglio indica: un percorso dalla sua cartella (o dalla radice), oppure, per i
    /// [[nomi]] di Obsidian, un nome che puo' stare in qualunque cartella.
    /// </summary>
    public string? Find(string from, string target, bool byName)
    {
        string clean = target.Replace('\\', '/').Trim();

        if (clean.Length == 0 || clean.Contains("://", StringComparison.Ordinal))
        {
            return null;
        }

        string folder = from.Contains('/') ? from[..from.LastIndexOf('/')] + "/" : string.Empty;

        foreach (string candidate in (string[])[clean.StartsWith('/') ? clean : folder + clean, clean])
        {
            if (Tidy(candidate) is { } path && Known(path) is { } found)
            {
                return found;
            }
        }

        return byName && _byName.TryGetValue(clean[(clean.LastIndexOf('/') + 1)..], out string? named) ? named : null;
    }

    private string? Known(string path)
    {
        if (_files.ContainsKey(path))
        {
            return path;
        }

        if (_loose.TryGetValue(path, out string? known))
        {
            return known;
        }

        // i file scelti uno a uno: quello che mostrano sta accanto, sul disco
        if (_root is not null && !IsText(path) && !path.Split('/').Any(part => part.StartsWith('.')))
        {
            string full = Path.GetFullPath(Path.Combine(_root, path));

            if (full.StartsWith(Path.TrimEndingDirectorySeparator(_root) + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                && File.Exists(full) && new FileInfo(full).LinkTarget is null)
            {
                _files[path] = limit => ReadFile(full, limit);
                return path;
            }
        }

        return null;
    }

    /// <summary>I byte di un'immagine; null se non c'e', se e' troppo grande o se il totale e' finito.</summary>
    public byte[]? Picture(string path)
    {
        if (!_files.TryGetValue(path, out Func<long, byte[]?>? read) || read(Math.Min(MostPicture, _left)) is not { } bytes)
        {
            return null;
        }

        _left -= bytes.Length;
        return bytes;
    }

    private static byte[]? ReadFile(string path, long limit)
    {
        try
        {
            using FileStream file = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            return file.Length <= limit ? ReadAll(file, limit) : null;
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static byte[]? ReadEntry(ZipArchiveEntry entry, long limit)
    {
        try
        {
            using Stream stream = entry.Open();
            return ReadAll(stream, limit);
        }
        catch (Exception problem) when (problem is IOException or InvalidDataException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>Legge fino al limite, qualunque misura dichiari il file.</summary>
    private static byte[]? ReadAll(Stream stream, long limit)
    {
        using MemoryStream memory = new();
        byte[] buffer = new byte[81920];

        for (int read; (read = stream.Read(buffer)) > 0;)
        {
            if (memory.Length + read > limit)
            {
                return null;
            }

            memory.Write(buffer, 0, read);
        }

        return memory.ToArray();
    }

    /// <summary>UTF-8 (o UTF-16 se lo dice il segno in testa); un file di prima, in Latin-1.</summary>
    private static string Decode(byte[] bytes)
    {
        if (bytes.Length >= 2 && ((bytes[0] == 0xFF && bytes[1] == 0xFE) || (bytes[0] == 0xFE && bytes[1] == 0xFF)))
        {
            return (bytes[0] == 0xFF ? Encoding.Unicode : Encoding.BigEndianUnicode).GetString(bytes, 2, bytes.Length - 2);
        }

        try
        {
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes).TrimStart('\uFEFF');
        }
        catch (DecoderFallbackException)
        {
            return Encoding.Latin1.GetString(bytes);
        }
    }

    // ------------------------------------------------------------------ ordine

    /// <summary>L'ordine di un elenco di file: cartella per cartella, «Piano 2» prima di «Piano 10».</summary>
    internal static readonly IComparer<string> Natural = Comparer<string>.Create(CompareNatural);

    private static int CompareNatural(string a, string b)
    {
        int i = 0, j = 0;

        while (i < a.Length && j < b.Length)
        {
            if (char.IsAsciiDigit(a[i]) && char.IsAsciiDigit(b[j]))
            {
                int from = i, other = j;

                while (i < a.Length && char.IsAsciiDigit(a[i])) { i++; }
                while (j < b.Length && char.IsAsciiDigit(b[j])) { j++; }

                string left = a[from..i].TrimStart('0'), right = b[other..j].TrimStart('0');
                int byNumber = left.Length != right.Length ? left.Length.CompareTo(right.Length) : string.CompareOrdinal(left, right);

                if (byNumber != 0)
                {
                    return byNumber;
                }

                continue;
            }

            int order = string.Compare(a, i, b, j, 1, StringComparison.CurrentCultureIgnoreCase);

            if (order != 0)
            {
                return order;
            }

            i++;
            j++;
        }

        int rest = (a.Length - i).CompareTo(b.Length - j);
        return rest != 0 ? rest : string.CompareOrdinal(a, b);
    }
}
