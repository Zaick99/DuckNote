using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using DuckNote.Notes.Notebook;

namespace DuckNote.Notes.Library;

/// <summary>Perche' una versione e' stata tenuta.</summary>
public enum VersionReason
{
    /// <summary>La pagina e' cambiata scrivendo.</summary>
    Edited,

    /// <summary>Un altro programma aveva cambiato il file mentre DuckNote era aperto.</summary>
    Outside,

    /// <summary>L'aveva cambiata anche un altro computer.</summary>
    OtherComputer,

    /// <summary>Com'era prima di tornare a una versione precedente.</summary>
    BeforeRestore
}

/// <summary>Una versione precedente di una pagina: quando era cosi', come si chiamava, perche' e' stata tenuta.</summary>
public sealed record PageVersion(string PageId, string Key, DateTime When, string Name, VersionReason Reason, int Size);

/// <summary>
/// Le versioni precedenti delle pagine, in ".ducknote/versioni" nella cartella dei libri: un file
/// (zip) per pagina, cifrato con la cassaforte come il resto. Prima di scrivere sopra a una pagina
/// si tiene com'era: una ogni dieci minuti mentre si scrive, sempre quando sparisce un pezzo
/// grosso o quando il file l'ha cambiato qualcun altro. Restano 30 giorni, sempre piu' rade.
/// <para>
/// I riquadri (foto, disegni) si tengono solo quando la nota non li ha piu' uguali; finche' li ha,
/// la versione dice quali erano e basta.
/// </para>
/// <para>
/// In chiaro ogni computer scrive il suo file ("pagina.computer.zip") e legge quelli di tutti: due
/// che cambiano la stessa pagina senza vedersi non si cancellano le versioni a vicenda. Cifrata, la
/// cartella e' di un computer solo e il file e' uno.
/// </para>
/// </summary>
internal sealed partial class LibraryVersions(string meta, LibrarySeal? seal, Func<string> computer)
{
    public const string FolderName = "versioni";

    public static readonly TimeSpan Every = TimeSpan.FromMinutes(10);

    public static readonly TimeSpan Keep = TimeSpan.FromDays(30);

    private const int Most = 80;

    private const long MostBytes = 32L * 1024 * 1024;

    private const long MostInset = 24L * 1024 * 1024;

    private const string Index = "indice.json";

    /// <summary>Quando si e' tenuta l'ultima versione di ogni pagina vista in questa sessione.</summary>
    private readonly Dictionary<string, DateTime> _last = new(StringComparer.Ordinal);

    private string Folder => Path.Combine(meta, FolderName);

    private sealed record Entry(DateTime When, DateTime Kept, string Name, VersionReason Reason, string Xaml, IReadOnlyDictionary<string, string> Insets)
    {
        public string Key => Kept.ToString("yyyyMMddHHmmssfff", CultureInfo.InvariantCulture) + Xaml[..8];
    }

    private sealed class Sheaf(string page)
    {
        public string Page { get; } = page;

        /// <summary>Dalla piu' recente.</summary>
        public List<Entry> Entries { get; } = [];

        public Dictionary<string, byte[]> Parts { get; } = new(StringComparer.Ordinal);
    }

    // ------------------------------------------------------------------ tenere

    /// <summary>
    /// Tiene una versione. Torna false se non serviva: l'ultima e' uguale, o e' di pochi minuti fa
    /// (<paramref name="force"/>: anche se e' di pochi minuti fa).
    /// </summary>
    /// <param name="page">La pagina.</param>
    /// <param name="name">Come si chiamava.</param>
    /// <param name="xaml">Com'era.</param>
    /// <param name="when">Quando era stata scritta cosi'.</param>
    /// <param name="insets">I riquadri che mostrava.</param>
    /// <param name="now">La nota di adesso: i riquadri che ha ancora uguali non si copiano.</param>
    /// <param name="reason">Perche' si tiene.</param>
    /// <param name="force">Anche se l'ultima e' di pochi minuti fa.</param>
    /// <param name="clock">Adesso (UTC).</param>
    public bool Record(string page, string name, byte[] xaml, DateTime when, IReadOnlyDictionary<string, byte[]> insets, NoteArchive now, VersionReason reason, bool force, DateTime clock)
    {
        if (!force && _last.TryGetValue(page, out DateTime last) && clock - last < Every)
        {
            return false;
        }

        if (Mine(page) is not { } sheaf)
        {
            return false;
        }

        _last[page] = sheaf.Entries.Count > 0 ? sheaf.Entries.Max(entry => entry.Kept) : DateTime.MinValue;

        if (!force && clock - _last[page] < Every)
        {
            return false;
        }

        string body = Hash(xaml);
        Dictionary<string, string> shown = insets.ToDictionary(pair => pair.Key, pair => Hash(pair.Value), StringComparer.Ordinal);

        if (sheaf.Entries.FirstOrDefault() is { } newest && newest.Xaml == body && SameInsets(newest.Insets, shown))
        {
            return false;
        }

        sheaf.Entries.Insert(0, new Entry(when, clock, name, reason, body, shown));
        sheaf.Parts[body] = xaml;

        foreach ((string entry, byte[] bytes) in insets)
        {
            bool still = now.Insets.TryGetValue(entry, out byte[]? current) && current.AsSpan().SequenceEqual(bytes);

            if (!still && bytes.Length <= MostInset)
            {
                sheaf.Parts[shown[entry]] = bytes;
            }
        }

        Thin(sheaf, clock);
        Save(sheaf);
        _last[page] = clock;
        return true;
    }

    /// <summary>
    /// Un riquadro sta per cambiare o sparire: le versioni che lo mostravano ne tengono i byte.
    /// </summary>
    public void KeepInset(string page, string entry, byte[] bytes)
    {
        if (bytes.Length > MostInset || Load(page) is not { } all)
        {
            return;
        }

        string hash = Hash(bytes);
        List<Entry> showing = [.. all.Entries.Where(one => one.Insets.GetValueOrDefault(entry) == hash)];

        if (showing.Count == 0 || all.Parts.ContainsKey(hash) || Mine(page) is not { } sheaf)
        {
            return;
        }

        if (!sheaf.Entries.Any(one => one.Insets.GetValueOrDefault(entry) == hash))
        {
            // la versione l'aveva tenuta un altro computer: la si tiene anche qui, coi byte che le mancavano
            Entry theirs = showing[0];

            if (!all.Parts.TryGetValue(theirs.Xaml, out byte[]? xaml))
            {
                return;
            }

            sheaf.Entries.Insert(sheaf.Entries.TakeWhile(one => one.Kept > theirs.Kept).Count(), theirs);
            sheaf.Parts[theirs.Xaml] = xaml;
        }

        sheaf.Parts[hash] = bytes;
        Save(sheaf);
    }

    /// <summary>
    /// Sempre piu' rade: tutte quelle dell'ultima ora, una all'ora per un giorno, una al giorno per
    /// 30 giorni. Quelle tenute perche' le aveva cambiate qualcun altro restano tutte.
    /// </summary>
    private static void Thin(Sheaf sheaf, DateTime clock)
    {
        HashSet<string> taken = [];

        sheaf.Entries.RemoveAll(entry =>
        {
            TimeSpan age = clock - entry.Kept;

            if (age > Keep)
            {
                return true;
            }

            if (entry.Reason != VersionReason.Edited || age <= TimeSpan.FromHours(1))
            {
                return false;
            }

            return !taken.Add(entry.Kept.ToString(age <= TimeSpan.FromDays(1) ? "yyyyMMddHH" : "yyyyMMdd", CultureInfo.InvariantCulture));
        });

        if (sheaf.Entries.Count > Most)
        {
            sheaf.Entries.RemoveRange(Most, sheaf.Entries.Count - Most);
        }

        while (true)
        {
            HashSet<string> used = [.. sheaf.Entries.SelectMany(entry => entry.Insets.Values.Append(entry.Xaml))];

            foreach (string part in sheaf.Parts.Keys.Where(part => !used.Contains(part)).ToList())
            {
                sheaf.Parts.Remove(part);
            }

            if (sheaf.Entries.Count <= 1 || sheaf.Parts.Values.Sum(bytes => (long)bytes.Length) <= MostBytes)
            {
                return;
            }

            sheaf.Entries.RemoveAt(sheaf.Entries.Count - 1);
        }
    }

    private static bool SameInsets(IReadOnlyDictionary<string, string> one, IReadOnlyDictionary<string, string> other) =>
        one.Count == other.Count && one.All(pair => other.GetValueOrDefault(pair.Key) == pair.Value);

    // ------------------------------------------------------------------ riprendere

    /// <summary>Le versioni di una pagina, dalla piu' recente.</summary>
    public IReadOnlyList<PageVersion> List(string page) =>
        Load(page) is { } sheaf
            ? [.. sheaf.Entries.Where(entry => sheaf.Parts.ContainsKey(entry.Xaml))
                .Select(entry => new PageVersion(page, entry.Key, entry.When, entry.Name, entry.Reason, sheaf.Parts[entry.Xaml].Length))]
            : [];

    /// <summary>
    /// Una versione, da rimettere o da aprire: il testo e i riquadri (quelli tenuti, o quelli della
    /// nota di adesso se sono ancora gli stessi). Null se non c'e' piu'.
    /// </summary>
    public TrashedPage? Take(string page, string key, NoteArchive now)
    {
        if (Load(page) is not { } sheaf || sheaf.Entries.FirstOrDefault(entry => entry.Key == key) is not { } entry
            || !sheaf.Parts.TryGetValue(entry.Xaml, out byte[]? xaml))
        {
            return null;
        }

        Dictionary<string, byte[]> insets = new(StringComparer.Ordinal);

        foreach ((string name, string hash) in entry.Insets)
        {
            if (sheaf.Parts.TryGetValue(hash, out byte[]? bytes)
                || (now.Insets.TryGetValue(name, out bytes) && Hash(bytes) == hash))
            {
                insets[name] = bytes;
            }
        }

        return new TrashedPage(page, entry.Name, xaml, insets);
    }

    /// <summary>Questo testo e' gia' fra le versioni della pagina: chi l'ha scritto era indietro, non da un'altra parte.</summary>
    public bool Knows(string page, byte[] xaml)
    {
        string hash = Hash(xaml);
        return Load(page) is { } sheaf && sheaf.Entries.Any(entry => entry.Xaml == hash);
    }

    // ------------------------------------------------------------------ file

    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes))[..32];

    /// <summary>Il nome del file: l'id della pagina, o con la cassaforte un codice che non lo dice.</summary>
    private string NameOf(string page) => seal is null
        ? page + (computer() is { Length: > 0 } mine ? "." + mine : string.Empty) + ".zip"
        : Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("DuckNote/versioni/" + page)))[..16] + LibraryFolder.SealedSuffix;

    private static string Binding(string file) => "versioni/" + file;

    /// <summary>Le versioni tenute da questo computer, a cui aggiungerne una; null se il file c'e' e adesso non si tocca.</summary>
    private Sheaf? Mine(string page)
    {
        if (!PageIds.IsValid(page))
        {
            return null;
        }

        string path = Path.Combine(Folder, NameOf(page));

        if (Read(path) is { } sheaf)
        {
            return sheaf;
        }

        // un file rovinato (arrivato a meta') non si riscrive: resta accanto, e se ne comincia uno nuovo
        return !File.Exists(path) || LibraryDisk.SetAside(path) ? new Sheaf(page) : null;
    }

    /// <summary>Le versioni di una pagina tenute da tutti i computer, insieme.</summary>
    private Sheaf? Load(string page)
    {
        if (!PageIds.IsValid(page))
        {
            return null;
        }

        return seal is null
            ? Join(page, LibraryDisk.Files(Folder).Where(path => PageOf(path).Equals(page, StringComparison.OrdinalIgnoreCase) && Path.GetExtension(path) == ".zip").Select(Read).OfType<Sheaf>())
            : Read(Path.Combine(Folder, NameOf(page)));
    }

    private static Sheaf? Join(string page, IEnumerable<Sheaf> sheaves)
    {
        List<Sheaf> all = [.. sheaves];

        if (all.Count <= 1)
        {
            return all.FirstOrDefault();
        }

        Sheaf joined = new(page);

        foreach (Entry entry in all.SelectMany(sheaf => sheaf.Entries).OrderByDescending(entry => entry.Kept))
        {
            // lo stesso testo tenuto da due computer e' una versione sola
            if (joined.Entries.LastOrDefault() is not { } newer || newer.Xaml != entry.Xaml || !SameInsets(newer.Insets, entry.Insets))
            {
                joined.Entries.Add(entry);
            }
        }

        foreach ((string part, byte[] bytes) in all.SelectMany(sheaf => sheaf.Parts))
        {
            joined.Parts.TryAdd(part, bytes);
        }

        return joined;
    }

    /// <summary>In chiaro, la pagina di un file: il nome fino al primo punto.</summary>
    private static string PageOf(string path) => Path.GetFileName(path).Split('.')[0];

    private Sheaf? Read(string path)
    {
        byte[]? bytes;

        try
        {
            FileInfo info = new(path);
            bytes = info.Exists && info.Length <= NoteArchive.MaxEntryBytes * 2 ? File.ReadAllBytes(path) : null;
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        if (bytes is null || (seal is null ? bytes : seal.Open(Binding(Path.GetFileName(path)), bytes)) is not { } plain)
        {
            return null;
        }

        try
        {
            using MemoryStream stream = new(plain, writable: false);
            using ZipArchive zip = new(stream, ZipArchiveMode.Read);

            if (Content(zip, Index) is not { } index || JsonNode.Parse(index) is not JsonObject root
                || Text(root["pagina"]) is not { } page || !PageIds.IsValid(page)
                || (seal is null ? PageOf(path) != page : NameOf(page) != Path.GetFileName(path)))
            {
                return null;
            }

            Sheaf sheaf = new(page);

            foreach (JsonObject written in (root["versioni"] as JsonArray ?? []).OfType<JsonObject>().Take(Most * 2))
            {
                if (Text(written["testo"]) is { } xaml && HashName().IsMatch(xaml) && Time(written["quando"]) is { } when && Time(written["tenuta"]) is { } kept)
                {
                    Dictionary<string, string> insets = (written["riquadri"] as JsonObject ?? [])
                        .Where(pair => LibraryManifest.IsInsetEntry(pair.Key) && Text(pair.Value) is { } hash && HashName().IsMatch(hash))
                        .ToDictionary(pair => pair.Key, pair => Text(pair.Value)!, StringComparer.Ordinal);
                    VersionReason reason = Enum.TryParse(Text(written["perche"]), out VersionReason known) && Enum.IsDefined(known) ? known : VersionReason.Edited;
                    sheaf.Entries.Add(new Entry(when, kept, PageIds.Clean(Text(written["nome"])), reason, xaml, insets));
                }
            }

            foreach (string part in sheaf.Entries.SelectMany(entry => entry.Insets.Values.Append(entry.Xaml)).Distinct(StringComparer.Ordinal))
            {
                if (Content(zip, part) is { } content)
                {
                    sheaf.Parts[part] = content;
                }
            }

            return sheaf;
        }
        catch (Exception problem) when (problem is InvalidDataException or JsonException or IOException)
        {
            return null;
        }
    }

    private void Save(Sheaf sheaf)
    {
        using MemoryStream stream = new();

        using (ZipArchive zip = new(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            JsonArray versions = [];

            foreach (Entry entry in sheaf.Entries)
            {
                JsonObject insets = [];

                foreach ((string name, string hash) in entry.Insets)
                {
                    insets[name] = hash;
                }

                versions.Add(new JsonObject
                {
                    ["quando"] = entry.When.ToString("o", CultureInfo.InvariantCulture),
                    ["tenuta"] = entry.Kept.ToString("o", CultureInfo.InvariantCulture),
                    ["nome"] = entry.Name,
                    ["perche"] = entry.Reason.ToString(),
                    ["testo"] = entry.Xaml,
                    ["riquadri"] = insets
                });
            }

            Put(zip, Index, Encoding.UTF8.GetBytes(new JsonObject { ["v"] = 1, ["pagina"] = sheaf.Page, ["versioni"] = versions }.ToJsonString()));

            foreach ((string part, byte[] bytes) in sheaf.Parts)
            {
                Put(zip, part, bytes);
            }
        }

        string file = NameOf(sheaf.Page);
        Directory.CreateDirectory(Folder);
        LibraryDisk.WriteAtomically(Path.Combine(Folder, file), seal is null ? stream.ToArray() : seal.Close(Binding(file), stream.ToArray()));
    }

    private static void Put(ZipArchive zip, string name, byte[] bytes)
    {
        using Stream entry = zip.CreateEntry(name, CompressionLevel.Fastest).Open();
        entry.Write(bytes);
    }

    private static byte[]? Content(ZipArchive zip, string name)
    {
        if (zip.GetEntry(name) is not { } entry || entry.Length > NoteArchive.MaxEntryBytes)
        {
            return null;
        }

        using Stream content = entry.Open();
        byte[] bytes = new byte[entry.Length];
        content.ReadExactly(bytes);
        return bytes;
    }

    private static string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue(out string? text) ? text : null;

    private static DateTime? Time(JsonNode? node) =>
        DateTime.TryParse(Text(node), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTime time) ? time.ToUniversalTime() : null;

    [GeneratedRegex("^[0-9a-f]{32}$")]
    private static partial Regex HashName();

    // ------------------------------------------------------------------ pulizie

    private IEnumerable<string> Files() =>
        LibraryDisk.Files(Folder).Where(path => Path.GetExtension(path) == (seal is null ? ".zip" : LibraryFolder.SealedSuffix));

    /// <summary>Via le versioni delle pagine che non ci sono piu', ne' nella nota ne' nel cestino, da piu' di 30 giorni.</summary>
    public void Sweep(IEnumerable<string> pages, DateTime clock)
    {
        HashSet<string> live = new(seal is null ? pages : pages.Select(NameOf), StringComparer.OrdinalIgnoreCase);

        foreach (string path in Files().Concat(LibraryDisk.Files(Folder).Where(LibraryDisk.IsAside)))
        {
            try
            {
                if ((LibraryDisk.IsAside(path) || !live.Contains(seal is null ? PageOf(path) : Path.GetFileName(path))) && clock - File.GetLastWriteTimeUtc(path) > Keep)
                {
                    File.Delete(path);
                }
            }
            catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
            {
                // la prossima volta
            }
        }
    }

    /// <summary>Le versioni passano a un'altra cartella (cifrata, in chiaro, con un'altra chiave): le stesse, riscritte li'.</summary>
    public void CopyTo(LibraryVersions other)
    {
        // una pagina alla volta: di qua possono essere piu' file, di la' e' uno
        foreach (IGrouping<string, string> files in Files().GroupBy(path => seal is null ? PageOf(path) : path).ToList())
        {
            List<Sheaf> sheaves = [.. files.Select(Read).OfType<Sheaf>()];

            if (sheaves.Count > 0 && Join(sheaves[0].Page, sheaves) is { } sheaf)
            {
                other.Save(sheaf);
            }
        }
    }

    /// <summary>Toglie tutte le versioni di questo tipo (in chiaro, o cifrate).</summary>
    public void Remove(Action<string> remove)
    {
        foreach (string path in LibraryDisk.Files(Folder).Where(path => Path.GetFileName(path).Contains(seal is null ? ".zip" : LibraryFolder.SealedSuffix, StringComparison.Ordinal)))
        {
            remove(path);
        }

        LibraryDisk.RemoveIfEmpty(Folder);
        _last.Clear();
    }
}
