using System.Reflection;
using System.Text.RegularExpressions;

namespace DuckNote.Scan;

public sealed partial class OuiVendorLookup : IVendorLookup
{
    private const string BuiltInResource = "DuckNote.Scan.Resources.oui-builtin.txt";

    private static readonly int[] PrefixLengths = [9, 7, 6];

    private readonly Dictionary<string, string> _vendors;

    public OuiVendorLookup(string? ieeeRegistryPath = null)
    {
        _vendors = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        // prima l'elenco scritto a mano (nomi pensati per riconoscere gli apparati), poi tutto il
        // registro IEEE per i prefissi che mancano, poi quello scaricato dalle Impostazioni
        LoadBuiltIn();
        LoadRegistry();

        if (ieeeRegistryPath is not null && File.Exists(ieeeRegistryPath))
        {
            LoadIeeeRegistry(ieeeRegistryPath);
        }
    }

    public int Count => _vendors.Count;

    public string Describe(string mac)
    {
        if (string.IsNullOrEmpty(mac))
        {
            return string.Empty;
        }

        string digits = NonHex().Replace(mac, string.Empty).ToUpperInvariant();
        if (digits.Length < 6)
        {
            return string.Empty;
        }

        foreach (int length in PrefixLengths)
        {
            if (digits.Length >= length && _vendors.TryGetValue(digits[..length], out string? vendor))
            {
                return vendor;
            }
        }

        return DescribeUnassigned(digits);
    }

    /// <summary>
    /// Un produttore riletto dalla nota, nella lingua di oggi: i nomi restano come sono, «MAC locale /
    /// randomizzato» e «Indirizzo multicast» li scrive DuckNote e possono venire da un'altra lingua.
    /// </summary>
    public static string InTodaysLanguage(string vendor) =>
        L.Same(vendor, "MAC locale / randomizzato") ? L.T("MAC locale / randomizzato")
        : L.Same(vendor, "Indirizzo multicast") ? L.T("Indirizzo multicast")
        : vendor;

    private static string DescribeUnassigned(string digits)
    {
        if (!byte.TryParse(digits.AsSpan(0, 2), System.Globalization.NumberStyles.HexNumber, null, out byte first))
        {
            return string.Empty;
        }
        if ((first & 0x01) != 0)
        {
            return L.T("Indirizzo multicast");
        }
        if ((first & 0x02) != 0)
        {
            return L.T("MAC locale / randomizzato");
        }
        return string.Empty;
    }

    private void LoadBuiltIn()
    {
        using Stream? stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(BuiltInResource);
        if (stream is null)
        {
            return;
        }

        using StreamReader reader = new(stream);
        while (reader.ReadLine() is { } line)
        {
            foreach (string entry in line.Trim().Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                Remember(entry, overwrite: false);
            }
        }
    }

    private const string RegistryResource = "DuckNote.Scan.Resources.oui-ieee.txt.gz";

    /// <summary>Il registro IEEE completo, compresso dentro l'app (dal pacchetto oui-data, BSD-2-Clause).</summary>
    private void LoadRegistry()
    {
        using Stream? stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(RegistryResource);
        if (stream is null)
        {
            return;
        }

        using System.IO.Compression.GZipStream unzip = new(stream, System.IO.Compression.CompressionMode.Decompress);
        using StreamReader reader = new(unzip);
        while (reader.ReadLine() is { } line)
        {
            int equals = line.IndexOf('=');
            if (equals is 6 or 7 or 9)
            {
                _vendors.TryAdd(line[..equals], line[(equals + 1)..]);
            }
        }
    }

    private void Remember(string entry, bool overwrite)
    {
        string[] halves = entry.Split('=');
        if (halves.Length != 2)
        {
            return;
        }

        string prefix = NonHex().Replace(halves[0], string.Empty).ToUpperInvariant();
        if (prefix.Length is not (6 or 7 or 9))
        {
            return;
        }

        if (overwrite || !_vendors.ContainsKey(prefix))
        {
            _vendors[prefix] = halves[1].Trim();
        }
    }

    private void LoadIeeeRegistry(string path)
    {
        try
        {
            foreach (string line in File.ReadLines(path))
            {
                Match csv = IeeeCsvRow().Match(line);
                if (csv.Success)
                {
                    _vendors[csv.Groups[2].Value.ToUpperInvariant()] =
                        LegalSuffix().Replace(csv.Groups[3].Value.Trim(), string.Empty);
                    continue;
                }

                Match loose = LooseRow().Match(line);
                if (loose.Success)
                {
                    _vendors[loose.Groups[1].Value.ToUpperInvariant()] = loose.Groups[2].Value.Trim();
                }
            }
        }
        catch (IOException)
        {
        }
    }

    [GeneratedRegex("[^0-9A-Fa-f]")]
    private static partial Regex NonHex();

    [GeneratedRegex("""^\s*"?(MA-[LMS])"?\s*,\s*"?([0-9A-Fa-f]{6,9})"?\s*,\s*"?([^",]+)""")]
    private static partial Regex IeeeCsvRow();

    [GeneratedRegex(@"^\s*([0-9A-Fa-f]{6,9})[\s\t;,=|-]+(.+)$")]
    private static partial Regex LooseRow();

    [GeneratedRegex(@"\s*(,?\s*(Inc|Ltd|LLC|GmbH|Co|Corp|Corporation|Limited|S\.?A\.?|B\.?V\.?|Technologies|Technology|Electronics)\.?)+$")]
    private static partial Regex LegalSuffix();
}
