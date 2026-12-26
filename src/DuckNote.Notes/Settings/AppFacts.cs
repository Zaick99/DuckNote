using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using DuckNote.Notes.Calendar;
using DuckNote.Notes.Groups;
using DuckNote.Notes.Maps;

namespace DuckNote.Notes.Settings;

/// <summary>
/// Le informazioni della scheda Sistema, nelle Impostazioni: il sistema operativo, il runtime,
/// quanto occupa la cartella dei dati e cosa c'e' nella nota. Tutto letto sul computer, niente
/// esce; il testo da copiare (per chiedere aiuto) non ha percorsi ne' nomi.
/// </summary>
public static class AppFacts
{
    /// <summary>La virgola dei decimali, anche dove il sistema non ha le culture (globalizzazione invariante).</summary>
    private static NumberFormatInfo Numbers => new() { NumberGroupSeparator = L.Thousands.ToString(), NumberDecimalSeparator = L.Comma.ToString() };

    /// <summary>Il sistema operativo col suo nome di tutti i giorni: «Windows 11 (build 22631) · x64», «macOS 14.5 · Apple Silicon».</summary>
    public static string System()
    {
        string machine = Machine(RuntimeInformation.OSArchitecture);
        Version version = Environment.OSVersion.Version;

        if (OperatingSystem.IsWindows())
        {
            return $"{WindowsName(version)} (build {version.Build}) · {machine}";
        }

        if (OperatingSystem.IsMacOS())
        {
            return $"macOS {version.Major}.{version.Minor}{(version.Build > 0 ? $".{version.Build}" : string.Empty)} · {machine}";
        }

        return $"{RuntimeInformation.OSDescription.Trim()} · {machine}";
    }

    /// <summary>Windows 10 e 11 hanno tutti e due 10.0: si distinguono dalla build (11 parte dalla 22000).</summary>
    public static string WindowsName(Version version) => version switch
    {
        { Major: 10, Build: >= 22000 } => "Windows 11",
        { Major: 10 } => "Windows 10",
        { Major: 6, Minor: 3 } => "Windows 8.1",
        _ => $"Windows {version.Major}.{version.Minor}",
    };

    /// <summary>Il runtime .NET e l'architettura per cui gira il programma: «.NET 8.0.11 · x64».</summary>
    public static string Runtime() => $"{RuntimeInformation.FrameworkDescription.Trim()} · {Machine(RuntimeInformation.ProcessArchitecture)}";

    /// <summary>Il nome dell'architettura come lo si dice: x64, ARM64 (Apple Silicon sul Mac), x86.</summary>
    public static string Machine(Architecture architecture) => architecture switch
    {
        Architecture.X64 => "x64",
        Architecture.Arm64 => OperatingSystem.IsMacOS() ? "Apple Silicon" : "ARM64",
        Architecture.X86 => "x86, 32 bit",
        _ => architecture.ToString(),
    };

    /// <summary>Una misura in byte come la si legge: «512 byte», «12,4 KB», «3,1 MB», «1,25 GB».</summary>
    public static string Size(long bytes) => bytes switch
    {
        < 1024 => L.F($"{Math.Max(0, bytes)} byte"),
        < 1024 * 1024 => $"{(bytes / 1024.0).ToString("0.#", Numbers)} KB",
        < 1024L * 1024 * 1024 => $"{(bytes / 1048576.0).ToString("0.#", Numbers)} MB",
        _ => $"{(bytes / 1073741824.0).ToString("0.##", Numbers)} GB",
    };

    private static readonly Dictionary<string, string> Sums = new(StringComparer.Ordinal);

    /// <summary>
    /// La somma SHA-256 di un file, in esadecimale. L'eseguibile pesa piu' di cento MB: si legge a
    /// pezzi e in secondo piano, e la stessa somma non si rifa' finche' DuckNote e' aperto (vale
    /// quella del programma in uso, anche se intanto un aggiornamento ne ha messo uno nuovo).
    /// </summary>
    public static async Task<string> Sum(string path)
    {
        lock (Sums)
        {
            if (Sums.TryGetValue(path, out string? known))
            {
                return known;
            }
        }

        string sum = await Task.Run(() =>
        {
            using FileStream file = new(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 1 << 20, FileOptions.SequentialScan);
            return Convert.ToHexString(SHA256.HashData(file));
        });

        lock (Sums)
        {
            Sums[path] = sum;
        }

        return sum;
    }

    /// <summary>
    /// Quanto occupa una cartella, sottocartelle comprese: byte e file. Quello che non si legge
    /// (permessi, un file sparito nel frattempo) non conta; i collegamenti non si seguono.
    /// </summary>
    public static (long Bytes, int Files) Folder(string folder)
    {
        long bytes = 0;
        int files = 0;

        if (!Directory.Exists(folder))
        {
            return (0, 0);
        }

        EnumerationOptions options = new()
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint,
        };

        try
        {
            foreach (FileInfo file in new DirectoryInfo(folder).EnumerateFiles("*", options))
            {
                bytes += file.Length;
                files++;
            }
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
            // si dice quanto si e' contato fin li'
        }

        return (bytes, files);
    }

    /// <summary>Quanto occupa la cartella dei dati, detto per intero: «Occupa 2,4 MB in 9 file.», «È ancora vuota.»</summary>
    public static string FolderText((long Bytes, int Files) folder) =>
        folder.Files == 0 ? L.T("È ancora vuota.") : L.F($"Occupa {Size(folder.Bytes)} in {folder.Files} file.");

    /// <summary>Cosa c'e' nella nota: fogli, mappe con apparati e cavi, voci del calendario, gruppi di scansione.</summary>
    public static NoteFacts Note(int sheets, byte[]? map, byte[]? calendar, byte[]? groups)
    {
        (int maps, int devices, int cables) = NetworkMap.Totals(map);
        return new NoteFacts(sheets, maps, devices, cables, Agenda.Read(calendar).Items.Count, ScanGroups.Read(groups).Count);
    }

    /// <summary>Un numero e la parola giusta: «1 foglio», «3 fogli».</summary>
    public static string Count(int count, string one, string many) => $"{count} {(count == 1 ? one : many)}";
}

/// <summary>Quanto c'e' nella nota: fogli, mappe, apparati e cavi, voci del calendario, gruppi di scansione.</summary>
public sealed record NoteFacts(int Sheets, int Maps, int Devices, int Cables, int Events, int Groups)
{
    /// <summary>I fogli: «3 fogli».</summary>
    public string SheetsText => AppFacts.Count(Sheets, L.T("pagina"), L.T("pagine"));

    /// <summary>Le mappe: «2 mappe, 14 apparati e 12 cavi», o «nessuna mappa».</summary>
    public string MapsText => Maps == 0 || Devices == 0 && Cables == 0
        ? L.T("nessuna mappa")
        : L.F($"{AppFacts.Count(Maps, L.T("mappa"), L.T("mappe"))}, {AppFacts.Count(Devices, L.T("apparato"), L.T("apparati"))} e {AppFacts.Count(Cables, L.T("cavo"), L.T("cavi"))}");

    /// <summary>Il calendario e i gruppi: «5 voci nel calendario · 2 gruppi di scansione».</summary>
    public string MoreText => L.F($"{AppFacts.Count(Events, L.T("voce"), L.T("voci"))} nel calendario · {AppFacts.Count(Groups, L.T("gruppo"), L.T("gruppi"))} di scansione");

    /// <summary>Tutto, su due righe: fogli e mappe, poi calendario e gruppi.</summary>
    public string Text => $"{SheetsText} · {MapsText}{Environment.NewLine}{MoreText}";
}
