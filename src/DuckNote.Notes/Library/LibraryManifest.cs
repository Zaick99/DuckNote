using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using DuckNote.Notes.Notebook;

namespace DuckNote.Notes.Library;

/// <summary>
/// Una pagina nel manifesto: il suo id, il nome vero e il file (nella cartella del libro).
/// <paramref name="Awaited"/>: il giorno in cui un computer ha visto che il file non c'era (la
/// sincronizzazione porta prima l'elenco e poi i file); null quando il file c'e'.
/// </summary>
internal sealed record ManifestPage(string Id, string Name, string File, DateOnly? Awaited = null);

/// <summary>Un libro nel manifesto: id, nome vero, cartella, pagine in ordine e (cifrato) i file dei riquadri.</summary>
internal sealed class ManifestVolume(string id, string name, string folder)
{
    public string Id { get; } = id;

    public string Name { get; } = name;

    public string Folder { get; set; } = folder;

    public List<ManifestPage> Pages { get; } = [];

    /// <summary>Solo nei libri cifrati: voce del riquadro ("riquadri/x.disegno") e file che la tiene.</summary>
    public Dictionary<string, string> Insets { get; } = new(StringComparer.Ordinal);
}

/// <summary>
/// "libri.json" (o "libri.dn", cifrato) nella cartella .ducknote: l'ordine dei libri e delle
/// pagine, i loro id e i nomi veri, che il nome di un file non sa tenere tutti (i due punti, le
/// barre). Tiene anche il segno dell'ultima copia intera della nota (<see cref="Stamp"/>): se la
/// copia sul disco ha un altro segno l'ha scritta qualcun altro (una versione di prima) dopo, e
/// vale lei.
/// </summary>
internal sealed partial class LibraryManifest
{
    public const int Format = 1;

    public string Stamp { get; set; } = string.Empty;

    /// <summary>Quante volte ogni computer ha cambiato questa cartella.</summary>
    public LibraryHistory History { get; set; } = new();

    public List<ManifestVolume> Volumes { get; } = [];

    /// <summary>Solo cifrato: voce di dati ("mappa.json", "altro") e file in .ducknote che la tiene.</summary>
    public Dictionary<string, string> Data { get; } = new(StringComparer.Ordinal);

    public ManifestVolume? Volume(string id) => Volumes.FirstOrDefault(volume => volume.Id == id);

    public (ManifestVolume Volume, ManifestPage Page)? Page(string id)
    {
        foreach (ManifestVolume volume in Volumes)
        {
            if (volume.Pages.FirstOrDefault(page => page.Id == id) is { } page)
            {
                return (volume, page);
            }
        }

        return null;
    }

    public IEnumerable<string> Codes() =>
        Volumes.Select(volume => volume.Folder)
            .Concat(Volumes.SelectMany(volume => volume.Pages.Select(page => page.File).Concat(volume.Insets.Values)))
            .Concat(Data.Values);

    /// <summary>I libri e i dati com'erano, senza i segni di chi e quando: due manifesti uguali qui dicono la stessa nota.</summary>
    public byte[] Contents() => Write(marks: false);

    public byte[] Write() => Write(marks: true);

    private byte[] Write(bool marks)
    {
        JsonArray volumes = [];

        foreach (ManifestVolume volume in Volumes)
        {
            JsonArray pages = [];

            foreach (ManifestPage page in volume.Pages)
            {
                JsonObject listed = new() { ["id"] = page.Id, ["nome"] = page.Name, ["file"] = page.File };

                if (marks && page.Awaited is { } since)
                {
                    listed["attesa"] = since.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                }

                pages.Add(listed);
            }

            JsonObject written = new() { ["id"] = volume.Id, ["nome"] = volume.Name, ["cartella"] = volume.Folder, ["pagine"] = pages };

            if (volume.Insets.Count > 0)
            {
                written["riquadri"] = Map(volume.Insets);
            }

            volumes.Add(written);
        }

        JsonObject root = new() { ["formato"] = Format, ["copia"] = marks ? Stamp : string.Empty, ["libri"] = volumes };

        if (marks && !History.IsEmpty)
        {
            root["storia"] = History.Write();
        }

        if (Data.Count > 0)
        {
            root["dati"] = Map(Data);
        }

        return JsonSerializer.SerializeToUtf8Bytes(root, Indented);
    }

    /// <summary>Null se non e' un manifesto. Le voci che non vanno (id strani, nomi con percorsi) si saltano.</summary>
    public static LibraryManifest? Read(byte[] bytes)
    {
        JsonObject? root;

        try
        {
            root = JsonNode.Parse(bytes) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }

        if (root is null || root["libri"] is not JsonArray volumes)
        {
            return null;
        }

        LibraryManifest manifest = new() { Stamp = Text(root["copia"]), History = LibraryHistory.Read(root["storia"]) };
        HashSet<string> pagesSeen = new(StringComparer.Ordinal);
        HashSet<string> foldersSeen = new(StringComparer.OrdinalIgnoreCase);

        foreach (JsonObject volume in volumes.OfType<JsonObject>())
        {
            string id = Text(volume["id"]);
            string folder = Text(volume["cartella"]);

            if (!PageIds.IsValid(id) || manifest.Volume(id) is not null || !IsPlainName(folder) || !foldersSeen.Add(folder))
            {
                continue;
            }

            ManifestVolume read = new(id, PageIds.Clean(Text(volume["nome"])), folder);
            HashSet<string> filesSeen = new(StringComparer.OrdinalIgnoreCase);

            foreach (JsonObject page in (volume["pagine"] as JsonArray ?? []).OfType<JsonObject>())
            {
                string pageId = Text(page["id"]);
                string file = Text(page["file"]);

                if (PageIds.IsValid(pageId) && IsPlainName(file) && filesSeen.Add(file) && pagesSeen.Add(pageId))
                {
                    DateOnly? awaited = DateOnly.TryParseExact(Text(page["attesa"]), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly since) ? since : null;
                    read.Pages.Add(new ManifestPage(pageId, PageIds.Clean(Text(page["nome"])), file, awaited));
                }
            }

            foreach ((string entry, string file) in Pairs(volume["riquadri"]))
            {
                if (IsInsetEntry(entry) && IsPlainName(file) && filesSeen.Add(file))
                {
                    read.Insets[entry] = file;
                }
            }

            manifest.Volumes.Add(read);
        }

        foreach ((string entry, string file) in Pairs(root["dati"]))
        {
            if (IsPlainName(file))
            {
                manifest.Data[entry] = file;
            }
        }

        return manifest;
    }

    /// <summary>
    /// Un nome di file o di cartella e basta: niente percorsi, niente "..", niente nascosti. Un
    /// manifesto scritto a mano non fa scrivere ne' cancellare fuori dalla cartella dei libri.
    /// </summary>
    public static bool IsPlainName(string name) =>
        name.Length is > 0 and <= 255
        && name[0] != '.'
        && name.IndexOfAny(['/', '\\', ':', '\0']) < 0
        && Path.GetFileName(name) == name
        && !Path.IsPathRooted(name)
        && name.Trim().Length > 0;

    /// <summary>"riquadri/&lt;id&gt;.&lt;tipo&gt;", come <see cref="InsetAddress.Entry"/>.</summary>
    public static bool IsInsetEntry(string entry) =>
        entry.StartsWith("riquadri/", StringComparison.Ordinal) && IsInsetFile(entry["riquadri/".Length..]);

    public static bool IsInsetFile(string name) => InsetFile().IsMatch(name) && PageIds.IsValid(name[..name.IndexOf('.')]);

    [GeneratedRegex("^[A-Za-z0-9]{1,32}\\.[a-z]{1,16}$")]
    private static partial Regex InsetFile();

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    private static JsonObject Map(Dictionary<string, string> pairs)
    {
        JsonObject map = [];

        foreach ((string key, string value) in pairs.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            map[key] = value;
        }

        return map;
    }

    private static IEnumerable<(string, string)> Pairs(JsonNode? node) =>
        node is JsonObject map
            ? map.Where(pair => pair.Value is JsonValue).Select(pair => (pair.Key, Text(pair.Value)))
            : [];

    private static string Text(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue(out string? text) ? text : string.Empty;
}
