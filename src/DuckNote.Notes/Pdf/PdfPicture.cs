using System.Buffers.Binary;
using System.IO.Compression;
using DuckNote.Notes.Notebook;

namespace DuckNote.Notes.Pdf;

/// <summary>
/// Un'immagine dentro il PDF. Un JPEG ci va com'e'; un PNG senza trasparenza anche, coi suoi dati
/// gia' compressi; un PNG trasparente si divide in colori e velo. Gli altri formati li converte in
/// PNG chi esporta (Windows e il Mac li sanno leggere).
/// </summary>
internal sealed record PdfPicture(int Id, int Width, int Height, int Turn)
{
    /// <summary>Quanti punti al massimo: oltre, preparare l'immagine prenderebbe troppa memoria.</summary>
    private const long MostPixels = 120_000_000;

    /// <summary>L'immagine come oggetto del PDF, o null se non si legge.</summary>
    public static PdfPicture? Add(PdfFile file, byte[] bytes)
    {
        if (PictureFile.Size(bytes) is not { } size || (long)size.Width * size.Height > MostPixels)
        {
            return null;
        }

        try
        {
            return BookMarkdown.PictureType(bytes) switch
            {
                "jpg" => Jpeg(file, bytes),
                "png" => Png(file, bytes),
                _ => null
            };
        }
        catch (Exception problem) when (problem is InvalidDataException or ArgumentException or IndexOutOfRangeException)
        {
            return null;
        }
    }

    private static PdfPicture? Jpeg(PdfFile file, byte[] bytes)
    {
        bool adobe = false;

        foreach ((byte mark, int at, int length) in PictureFile.Segments(bytes))
        {
            adobe |= mark == 0xEE && length >= 12 && bytes.AsSpan(at, 5).SequenceEqual("Adobe"u8);

            if (!PictureFile.IsFrame(mark) || length < 6)
            {
                continue;
            }

            // solo i tipi che un lettore PDF apre: base, esteso, progressivo
            if (mark > 0xC2 || bytes[at] != 8)
            {
                return null;
            }

            int height = BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(at + 1));
            int width = BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(at + 3));
            string? space = bytes[at + 5] switch { 1 => "/DeviceGray", 3 => "/DeviceRGB", 4 => "/DeviceCMYK", _ => null };

            if (space is null)
            {
                return null;
            }

            // i JPEG in quadricromia di Photoshop hanno i colori al rovescio
            string decode = bytes[at + 5] == 4 && adobe ? " /Decode [1 0 1 0 1 0 1 0]" : string.Empty;
            int id = file.Stream(bytes, $"/Type /XObject /Subtype /Image /Width {width} /Height {height} /ColorSpace {space} /BitsPerComponent 8{decode} /Filter /DCTDecode", packed: true);
            return new PdfPicture(id, width, height, PictureFile.Orientation(bytes));
        }

        return null;
    }

    private static PdfPicture? Png(PdfFile file, byte[] bytes)
    {
        int width = 0, height = 0, depth = 0, kind = 0;
        bool woven = false;
        byte[] palette = [], clear = [];
        using MemoryStream packed = new();

        for (int at = 8; at + 12 <= bytes.Length;)
        {
            int length = BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(at));

            if (length < 0 || length > bytes.Length - at - 12)
            {
                break;
            }

            ReadOnlySpan<byte> type = bytes.AsSpan(at + 4, 4);
            ReadOnlySpan<byte> data = bytes.AsSpan(at + 8, length);

            if (type.SequenceEqual("IHDR"u8))
            {
                width = BinaryPrimitives.ReadInt32BigEndian(data);
                height = BinaryPrimitives.ReadInt32BigEndian(data[4..]);
                (depth, kind, woven) = (data[8], data[9], data[12] != 0);
            }
            else if (type.SequenceEqual("PLTE"u8))
            {
                palette = data.ToArray();
            }
            else if (type.SequenceEqual("tRNS"u8))
            {
                clear = data.ToArray();
            }
            else if (type.SequenceEqual("IDAT"u8))
            {
                packed.Write(data);
            }
            else if (type.SequenceEqual("IEND"u8))
            {
                break;
            }

            at += 12 + length;
        }

        int channels = kind switch { 0 or 3 => 1, 2 => 3, 4 => 2, 6 => 4, _ => 0 };

        if (channels == 0 || depth is not (1 or 2 or 4 or 8 or 16) || (depth < 8 && kind is not (0 or 3)) || (depth == 16 && kind == 3) || (kind == 3 && palette.Length < 3))
        {
            return null;
        }

        byte[] idat = packed.ToArray();
        long wanted = woven ? 0 : (long)height * (1 + Stride(width, channels * depth));

        if (!woven && kind is 0 or 2 or 3 && clear.Length == 0 && !woven)
        {
            // i dati passano come sono; prima si guarda che ci siano tutti
            if (Inflated(idat, wanted) < wanted)
            {
                return null;
            }

            string space = kind switch
            {
                0 => "/DeviceGray",
                2 => "/DeviceRGB",
                _ => $"[/Indexed /DeviceRGB {(palette.Length / 3) - 1} <{Convert.ToHexString(palette.AsSpan(0, palette.Length / 3 * 3))}>]"
            };
            int id = file.Stream(idat, $"/Type /XObject /Subtype /Image /Width {width} /Height {height} /ColorSpace {space} /BitsPerComponent {depth} /Filter /FlateDecode /DecodeParms << /Predictor 15 /Colors {channels} /BitsPerComponent {depth} /Columns {width} >>", packed: true);
            return new PdfPicture(id, width, height, 1);
        }

        return Split(file, idat, width, height, depth, kind, channels, palette, clear, woven);
    }

    /// <summary>Un PNG trasparente o a passate: si leggono i punti, coi colori da una parte e il velo dall'altra.</summary>
    private static PdfPicture? Split(PdfFile file, byte[] idat, int width, int height, int depth, int kind, int channels, byte[] palette, byte[] clear, bool woven)
    {
        int bits = channels * depth;
        int step = Math.Max(1, bits / 8);
        byte[] colours = new byte[checked(width * height * 3)];
        byte[] veil = new byte[width * height];
        bool sheer = false;
        using ZLibStream zlib = new(new MemoryStream(idat), CompressionMode.Decompress);

        // (da dove, ogni quanto): una passata sola, o le sette di Adam7
        (int X, int Y, int DX, int DY)[] passes = woven
            ? [(0, 0, 8, 8), (4, 0, 8, 8), (0, 4, 4, 8), (2, 0, 4, 4), (0, 2, 2, 4), (1, 0, 2, 2), (0, 1, 1, 2)]
            : [(0, 0, 1, 1)];

        foreach ((int fromX, int fromY, int dx, int dy) in passes)
        {
            int columns = (width - fromX + dx - 1) / dx, rows = (height - fromY + dy - 1) / dy;

            if (columns <= 0 || rows <= 0)
            {
                continue;
            }

            int stride = Stride(columns, bits);
            byte[] line = new byte[stride], above = new byte[stride];

            for (int row = 0; row < rows; row++)
            {
                int filter = zlib.ReadByte();

                if (filter is < 0 or > 4 || zlib.ReadAtLeast(line, stride, throwOnEndOfStream: false) < stride)
                {
                    return null;
                }

                Unfilter(filter, line, above, step);

                for (int column = 0; column < columns; column++)
                {
                    int place = ((fromY + (row * dy)) * width) + fromX + (column * dx);
                    (byte r, byte g, byte b, byte a) = Dot(line, column, depth, kind, channels, palette, clear);
                    colours[place * 3] = r;
                    colours[(place * 3) + 1] = g;
                    colours[(place * 3) + 2] = b;
                    veil[place] = a;
                    sheer |= a < 255;
                }

                (line, above) = (above, line);
            }
        }

        string mask = string.Empty;

        if (sheer)
        {
            int soft = file.Stream(veil, $"/Type /XObject /Subtype /Image /Width {width} /Height {height} /ColorSpace /DeviceGray /BitsPerComponent 8");
            mask = $" /SMask {soft} 0 R";
        }

        int id = file.Stream(colours, $"/Type /XObject /Subtype /Image /Width {width} /Height {height} /ColorSpace /DeviceRGB /BitsPerComponent 8{mask}");
        return new PdfPicture(id, width, height, 1);
    }

    private static (byte R, byte G, byte B, byte A) Dot(byte[] line, int column, int depth, int kind, int channels, byte[] palette, byte[] clear)
    {
        int Raw(int channel)
        {
            int at = (column * channels) + channel;
            return depth switch
            {
                8 => line[at],
                16 => (line[at * 2] << 8) | line[(at * 2) + 1],
                _ => (line[at * depth / 8] >> (8 - depth - (at * depth % 8))) & ((1 << depth) - 1)
            };
        }

        byte Full(int value) => depth switch { 8 => (byte)value, 16 => (byte)(value >> 8), _ => (byte)(value * 255 / ((1 << depth) - 1)) };
        int Key(int channel) => clear.Length >= (channel * 2) + 2 ? (clear[channel * 2] << 8) | clear[(channel * 2) + 1] : -1;

        switch (kind)
        {
            case 3:
                int index = Raw(0);
                return (index * 3) + 2 < palette.Length
                    ? (palette[index * 3], palette[(index * 3) + 1], palette[(index * 3) + 2], index < clear.Length ? clear[index] : (byte)255)
                    : ((byte)0, (byte)0, (byte)0, (byte)255);
            case 0 or 4:
                byte grey = Full(Raw(0));
                return (grey, grey, grey, kind == 4 ? Full(Raw(1)) : Raw(0) == Key(0) ? (byte)0 : (byte)255);
            default:
                int r = Raw(0), g = Raw(1), b = Raw(2);
                return (Full(r), Full(g), Full(b), kind == 6 ? Full(Raw(3)) : r == Key(0) && g == Key(1) && b == Key(2) ? (byte)0 : (byte)255);
        }
    }

    private static void Unfilter(int filter, byte[] line, byte[] above, int step)
    {
        for (int i = 0; filter > 0 && i < line.Length; i++)
        {
            int left = i >= step ? line[i - step] : 0, up = above[i], corner = i >= step ? above[i - step] : 0;
            line[i] += (byte)(filter switch { 1 => left, 2 => up, 3 => (left + up) / 2, _ => Paeth(left, up, corner) });
        }
    }

    private static int Paeth(int left, int up, int corner)
    {
        int guess = left + up - corner, l = Math.Abs(guess - left), u = Math.Abs(guess - up), c = Math.Abs(guess - corner);
        return l <= u && l <= c ? left : u <= c ? up : corner;
    }

    private static int Stride(int columns, int bits) => checked((int)((((long)columns * bits) + 7) / 8));

    private static long Inflated(byte[] idat, long enough)
    {
        using ZLibStream zlib = new(new MemoryStream(idat), CompressionMode.Decompress);
        byte[] buffer = new byte[81920];
        long total = 0;

        for (int read; total < enough && (read = zlib.Read(buffer)) > 0;)
        {
            total += read;
        }

        return total;
    }
}
