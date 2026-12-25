using System.Buffers.Binary;
using System.Text;

namespace DuckNote.Notes.Pdf;

/// <summary>
/// Un carattere TrueType letto quanto basta per metterlo in un PDF: quale segno disegna ogni
/// lettera, quanto e' largo, e una copia coi soli segni usati. Solo contorni TrueType (glyf): un
/// carattere CFF, a colori o rovinato non si apre, e chi lo cerca passa al prossimo.
/// </summary>
internal sealed class TrueTypeFont
{
    private readonly byte[] _data;
    private readonly Dictionary<string, (int At, int Length)> _tables = new(StringComparer.Ordinal);
    private readonly Dictionary<int, ushort> _known = [];
    private readonly int _cmap;
    private readonly int _cmapFormat;
    private readonly int _metrics;
    private readonly bool _longLoca;

    private TrueTypeFont(byte[] data, int directory)
    {
        _data = data;
        int count = U16(directory + 4);

        for (int i = 0; i < count; i++)
        {
            int entry = directory + 12 + (i * 16);
            _tables[Encoding.ASCII.GetString(data, entry, 4)] = (checked((int)U32(entry + 8)), checked((int)U32(entry + 12)));
        }

        int head = At("head");
        UnitsPerEm = Math.Max(16, (int)U16(head + 18));
        Box = [Scaled(S16(head + 36)), Scaled(S16(head + 38)), Scaled(S16(head + 40)), Scaled(S16(head + 42))];
        _longLoca = S16(head + 50) != 0;
        Glyphs = U16(At("maxp") + 4);
        int hhea = At("hhea");
        Ascent = Scaled(S16(hhea + 4));
        Descent = Scaled(S16(hhea + 6));
        _metrics = Math.Max(1, (int)U16(hhea + 34));
        _ = At("glyf") + At("loca") + At("hmtx");

        if (_tables.TryGetValue("post", out (int At, int Length) post))
        {
            ItalicAngle = S16(post.At + 4);
        }

        CapHeight = Ascent;

        if (_tables.TryGetValue("OS/2", out (int At, int Length) os2))
        {
            // «Restricted»: chi ha fatto il carattere non vuole che si metta nei documenti
            Restricted = (U16(os2.At + 8) & 0xF) == 2;

            if (U16(os2.At) >= 2 && os2.Length >= 90)
            {
                CapHeight = Scaled(S16(os2.At + 88));
            }
        }

        (_cmap, _cmapFormat) = Map();
        Name = new string([.. (Named(6) ?? "DuckNoteFont").Where(letter => letter is > ' ' and < (char)127 and not '/' and not '(' and not ')' and not '<' and not '>' and not '[' and not ']' and not '{' and not '}' and not '%' and not '#')]);
        Style = Named(17) ?? Named(2) ?? string.Empty;
    }

    /// <summary>Il nome PostScript, solo lettere che un PDF scrive senza segni.</summary>
    public string Name { get; }

    /// <summary>"Regular", "Bold"...: serve per scegliere dentro una raccolta .ttc.</summary>
    public string Style { get; }

    public int UnitsPerEm { get; }

    public int Glyphs { get; }

    /// <summary>Le misure in millesimi del corpo, come le vuole il PDF.</summary>
    public int Ascent { get; }

    public int Descent { get; }

    public int CapHeight { get; }

    public int ItalicAngle { get; }

    public IReadOnlyList<int> Box { get; }

    private bool Restricted { get; }

    /// <summary>Il carattere di un file .ttf, o di una raccolta .ttc nello stile dato; null se non si puo' usare.</summary>
    public static TrueTypeFont? Open(string path, string style = "Regular")
    {
        try
        {
            return File.Exists(path) ? Read(File.ReadAllBytes(path), style) : null;
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static TrueTypeFont? Read(byte[] data, string style = "Regular")
    {
        try
        {
            TrueTypeFont? font;

            if (data.Length > 16 && data[0] == 't' && data[1] == 't' && data[2] == 'c' && data[3] == 'f')
            {
                List<TrueTypeFont> faces = [];
                int count = Math.Min(64, BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(8)));

                for (int i = 0; i < count; i++)
                {
                    faces.Add(new TrueTypeFont(data, BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(12 + (i * 4)))));
                }

                font = faces.FirstOrDefault(face => face.Style.Equals(style, StringComparison.OrdinalIgnoreCase)) ?? faces.FirstOrDefault();
            }
            else
            {
                font = new TrueTypeFont(data, 0);
            }

            return font is { Restricted: false } ? font : null;
        }
        catch (Exception problem) when (problem is ArgumentException or IndexOutOfRangeException or OverflowException or KeyNotFoundException)
        {
            return null;
        }
    }

    /// <summary>Il segno di una lettera; 0 se il carattere non l'ha.</summary>
    public ushort Glyph(int letter)
    {
        if (!_known.TryGetValue(letter, out ushort glyph))
        {
            glyph = Look(letter);
            _known[letter] = glyph < Glyphs ? glyph : (ushort)0;
        }

        return _known[letter];
    }

    /// <summary>La larghezza di un segno, in millesimi del corpo.</summary>
    public double Advance(ushort glyph) =>
        U16(At("hmtx") + (Math.Min(glyph, _metrics - 1) * 4)) * 1000.0 / UnitsPerEm;

    /// <summary>
    /// Il carattere coi soli segni dati (e quelli che ne fanno parte, come l'accento di «è»): gli
    /// altri restano vuoti, coi loro numeri, cosi' il testo del PDF usa gli stessi.
    /// </summary>
    public byte[] Subset(IEnumerable<ushort> used)
    {
        SortedSet<int> kept = [0];
        Queue<int> queue = new([0, .. used.Select(glyph => (int)glyph)]);

        while (queue.Count > 0)
        {
            int glyph = queue.Dequeue();

            if (glyph >= Glyphs || (!kept.Add(glyph) && glyph != 0))
            {
                continue;
            }

            foreach (int part in Parts(glyph))
            {
                if (!kept.Contains(part))
                {
                    queue.Enqueue(part);
                }
            }
        }

        int count = kept.Max + 1;
        int metrics = Math.Min(_metrics, count);
        int glyf = At("glyf");
        using MemoryStream shapes = new();
        byte[] loca = new byte[(count + 1) * 4];

        for (int glyph = 0; glyph < count; glyph++)
        {
            BinaryPrimitives.WriteUInt32BigEndian(loca.AsSpan(glyph * 4), (uint)shapes.Length);

            if (kept.Contains(glyph))
            {
                (int from, int to) = Shape(glyph);
                shapes.Write(_data.AsSpan(glyf + from, to - from));

                while (shapes.Length % 4 != 0)
                {
                    shapes.WriteByte(0);
                }
            }
        }

        BinaryPrimitives.WriteUInt32BigEndian(loca.AsSpan(count * 4), (uint)shapes.Length);

        byte[] head = Table("head");
        BinaryPrimitives.WriteUInt32BigEndian(head.AsSpan(8), 0);
        BinaryPrimitives.WriteInt16BigEndian(head.AsSpan(50), 1);
        byte[] maxp = Table("maxp");
        BinaryPrimitives.WriteUInt16BigEndian(maxp.AsSpan(4), (ushort)count);
        byte[] hhea = Table("hhea");
        BinaryPrimitives.WriteUInt16BigEndian(hhea.AsSpan(34), (ushort)metrics);
        byte[] hmtx = new byte[(metrics * 4) + ((count - metrics) * 2)];
        ReadOnlySpan<byte> widths = _data.AsSpan(At("hmtx"), _tables["hmtx"].Length);
        widths[..(metrics * 4)].CopyTo(hmtx);

        if (count > metrics)
        {
            ReadOnlySpan<byte> rest = widths[(metrics * 4)..];
            rest[..Math.Min(rest.Length, hmtx.Length - (metrics * 4))].CopyTo(hmtx.AsSpan(metrics * 4));
        }

        List<(string Tag, byte[] Bytes)> tables = [("glyf", shapes.ToArray()), ("head", head), ("hhea", hhea), ("hmtx", hmtx), ("loca", loca), ("maxp", maxp)];

        // le istruzioni per i contorni nitidi sullo schermo, se ci sono
        foreach (string tag in (string[])["cvt ", "fpgm", "prep"])
        {
            if (_tables.ContainsKey(tag))
            {
                tables.Add((tag, Table(tag)));
            }
        }

        return Assemble([.. tables.OrderBy(table => table.Tag, StringComparer.Ordinal)]);
    }

    private static byte[] Assemble((string Tag, byte[] Bytes)[] tables)
    {
        int power = 1, log = 0;

        while (power * 2 <= tables.Length)
        {
            power *= 2;
            log++;
        }

        int at = 12 + (tables.Length * 16);
        byte[] file = new byte[at + tables.Sum(table => (table.Bytes.Length + 3) & ~3)];
        BinaryPrimitives.WriteUInt32BigEndian(file, 0x00010000);
        BinaryPrimitives.WriteUInt16BigEndian(file.AsSpan(4), (ushort)tables.Length);
        BinaryPrimitives.WriteUInt16BigEndian(file.AsSpan(6), (ushort)(power * 16));
        BinaryPrimitives.WriteUInt16BigEndian(file.AsSpan(8), (ushort)log);
        BinaryPrimitives.WriteUInt16BigEndian(file.AsSpan(10), (ushort)((tables.Length - power) * 16));
        int head = 0;

        for (int i = 0; i < tables.Length; i++)
        {
            (string tag, byte[] bytes) = tables[i];
            bytes.CopyTo(file, at);
            int entry = 12 + (i * 16);
            Encoding.ASCII.GetBytes(tag).CopyTo(file, entry);
            int padded = (bytes.Length + 3) & ~3;
            BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(entry + 4), Sum(file.AsSpan(at, padded)));
            BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(entry + 8), (uint)at);
            BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(entry + 12), (uint)bytes.Length);
            head = tag == "head" ? at : head;
            at += padded;
        }

        BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(head + 8), unchecked(0xB1B0AFBA - Sum(file)));
        return file;
    }

    private static uint Sum(ReadOnlySpan<byte> bytes)
    {
        uint sum = 0;

        for (int i = 0; i + 4 <= bytes.Length; i += 4)
        {
            sum = unchecked(sum + BinaryPrimitives.ReadUInt32BigEndian(bytes[i..]));
        }

        return sum;
    }

    /// <summary>I segni di cui e' fatto un segno composto.</summary>
    private IEnumerable<int> Parts(int glyph)
    {
        (int from, int to) = Shape(glyph);

        if (to - from < 10)
        {
            yield break;
        }

        int at = At("glyf") + from;

        if (S16(at) >= 0)
        {
            yield break;
        }

        at += 10;
        int flags;

        do
        {
            flags = U16(at);
            yield return U16(at + 2);
            at += 4 + ((flags & 0x1) != 0 ? 4 : 2) + ((flags & 0x8) != 0 ? 2 : (flags & 0x40) != 0 ? 4 : (flags & 0x80) != 0 ? 8 : 0);
        }
        while ((flags & 0x20) != 0);
    }

    private (int From, int To) Shape(int glyph)
    {
        int loca = At("loca");
        (long from, long to) = _longLoca
            ? (U32(loca + (glyph * 4)), U32(loca + (glyph * 4) + 4))
            : (U16(loca + (glyph * 2)) * 2L, U16(loca + (glyph * 2) + 2) * 2L);
        int length = _tables["glyf"].Length;
        return from >= to || to > length ? (0, 0) : ((int)from, (int)to);
    }

    /// <summary>La tabella lettera → segno: la piu' completa che c'e' (formato 12, poi 4).</summary>
    private (int At, int Format) Map()
    {
        int cmap = At("cmap");
        int count = U16(cmap + 2);
        (int At, int Format) best = (0, 0);

        for (int i = 0; i < count; i++)
        {
            int entry = cmap + 4 + (i * 8);
            int platform = U16(entry);
            int encoding = U16(entry + 2);
            int at = cmap + checked((int)U32(entry + 4));
            int format = U16(at);
            bool unicode = platform == 0 || (platform == 3 && encoding is 1 or 10);

            if (unicode && format is 4 or 12 && format > best.Format)
            {
                best = (at, format);
            }
        }

        return best.Format > 0 ? best : throw new ArgumentException("cmap");
    }

    private ushort Look(int letter)
    {
        if (_cmapFormat == 12)
        {
            int low = 0, high = checked((int)U32(_cmap + 12)) - 1;

            while (low <= high)
            {
                int middle = (low + high) / 2;
                int group = _cmap + 16 + (middle * 12);
                uint first = U32(group), last = U32(group + 4);

                if (letter < first)
                {
                    high = middle - 1;
                }
                else if (letter > last)
                {
                    low = middle + 1;
                }
                else
                {
                    return (ushort)(U32(group + 8) + (uint)letter - first);
                }
            }

            return 0;
        }

        if (letter > 0xFFFF)
        {
            return 0;
        }

        int segments = U16(_cmap + 6) / 2;
        int ends = _cmap + 14, starts = ends + (segments * 2) + 2, deltas = starts + (segments * 2), offsets = deltas + (segments * 2);

        for (int i = 0; i < segments; i++)
        {
            if (letter > U16(ends + (i * 2)))
            {
                continue;
            }

            int start = U16(starts + (i * 2));

            if (letter < start)
            {
                return 0;
            }

            int offset = U16(offsets + (i * 2));

            if (offset == 0)
            {
                return (ushort)(letter + U16(deltas + (i * 2)));
            }

            int glyph = U16(offsets + (i * 2) + offset + ((letter - start) * 2));
            return glyph == 0 ? (ushort)0 : (ushort)(glyph + U16(deltas + (i * 2)));
        }

        return 0;
    }

    private string? Named(int id)
    {
        if (!_tables.TryGetValue("name", out (int At, int Length) names))
        {
            return null;
        }

        int count = U16(names.At + 2);
        int texts = names.At + U16(names.At + 4);
        string? found = null;

        for (int i = 0; i < count; i++)
        {
            int entry = names.At + 6 + (i * 12);

            if (U16(entry + 6) != id)
            {
                continue;
            }

            int platform = U16(entry);
            ReadOnlySpan<byte> bytes = _data.AsSpan(texts + U16(entry + 10), U16(entry + 8));

            // il nome inglese di Windows vince sugli altri
            if (platform == 3 && U16(entry + 4) == 0x409)
            {
                return Encoding.BigEndianUnicode.GetString(bytes);
            }

            found ??= platform is 0 or 3 ? Encoding.BigEndianUnicode.GetString(bytes) : Encoding.ASCII.GetString(bytes);
        }

        return found;
    }

    private byte[] Table(string tag) => _data.AsSpan(_tables[tag].At, _tables[tag].Length).ToArray();

    private int At(string tag) => _tables[tag].At;

    private int Scaled(int value) => (int)Math.Round(value * 1000.0 / UnitsPerEm);

    private ushort U16(int at) => BinaryPrimitives.ReadUInt16BigEndian(_data.AsSpan(at));

    private short S16(int at) => BinaryPrimitives.ReadInt16BigEndian(_data.AsSpan(at));

    private uint U32(int at) => BinaryPrimitives.ReadUInt32BigEndian(_data.AsSpan(at));
}
