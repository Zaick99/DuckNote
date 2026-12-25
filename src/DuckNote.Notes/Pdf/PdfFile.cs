using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace DuckNote.Notes.Pdf;

/// <summary>Gli oggetti di un PDF e il file che ne viene: indici, dati compressi, intestazione.</summary>
internal sealed class PdfFile
{
    private readonly List<byte[]?> _objects = [];

    /// <summary>Un numero per un oggetto che si scrive dopo (le pagine si citano prima di esserci).</summary>
    public int Reserve()
    {
        _objects.Add(null);
        return _objects.Count;
    }

    public void Set(int id, string body) => _objects[id - 1] = Encoding.Latin1.GetBytes(body);

    public int Add(string body)
    {
        int id = Reserve();
        Set(id, body);
        return id;
    }

    /// <summary>Un flusso di dati: compresso qui, o gia' compresso col filtro che dice <paramref name="entries"/>.</summary>
    public int Stream(byte[] data, string entries = "", bool packed = false)
    {
        byte[] bytes = packed ? data : Pack(data);
        byte[] head = Encoding.Latin1.GetBytes($"<< {entries}{(packed ? "" : " /Filter /FlateDecode")} /Length {bytes.Length} >>\nstream\n");
        byte[] tail = "\nendstream"u8.ToArray();
        _objects.Add([.. head, .. bytes, .. tail]);
        return _objects.Count;
    }

    public static byte[] Pack(byte[] data)
    {
        using MemoryStream memory = new();

        using (ZLibStream zlib = new(memory, CompressionLevel.SmallestSize, leaveOpen: true))
        {
            zlib.Write(data);
        }

        return memory.ToArray();
    }

    public byte[] Save(int catalog, int info)
    {
        using MemoryStream file = new();

        void Write(string text) => file.Write(Encoding.Latin1.GetBytes(text));

        // i quattro byte alti dicono a chi lo trasporta che il file non e' testo
        Write("%PDF-1.7\n%\u00E2\u00E3\u00CF\u00D3\n");
        long[] places = new long[_objects.Count];

        for (int i = 0; i < _objects.Count; i++)
        {
            places[i] = file.Length;
            Write($"{i + 1} 0 obj\n");
            file.Write(_objects[i] ?? "null"u8.ToArray());
            Write("\nendobj\n");
        }

        long index = file.Length;
        Write($"xref\n0 {_objects.Count + 1}\n0000000000 65535 f \n");

        foreach (long place in places)
        {
            Write(place.ToString("0000000000", CultureInfo.InvariantCulture) + " 00000 n \n");
        }

        Write($"trailer\n<< /Size {_objects.Count + 1} /Root {catalog} 0 R /Info {info} 0 R >>\nstartxref\n{index}\n%%EOF\n");
        return file.ToArray();
    }

    /// <summary>Un testo per i titoli e i segnalibri: UTF-16, qualunque scrittura.</summary>
    public static string Text(string text) => "<FEFF" + Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(text)) + ">";

    /// <summary>Un indirizzo: ASCII, con i segni del PDF protetti.</summary>
    public static string Ascii(string text)
    {
        StringBuilder safe = new("(");

        foreach (char letter in text.Where(letter => letter is >= ' ' and < (char)127))
        {
            safe.Append(letter is '(' or ')' or '\\' ? "\\" : string.Empty).Append(letter);
        }

        return safe.Append(')').ToString();
    }

    public static string N(double value)
    {
        double rounded = Math.Round(value, 3);
        return (rounded == 0 ? 0 : rounded).ToString("0.###", CultureInfo.InvariantCulture);
    }
}
