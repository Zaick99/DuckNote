using System.Buffers.Binary;
using System.Text;

namespace DuckNote.Notes.Notebook;

/// <summary>Che immagine c'e' in un file, letto dai primi byte (mai dal nome): il tipo e le misure in pixel.</summary>
public static class PictureFile
{
    /// <summary>Oltre, non e' una foto: un'intestazione che dichiara misure assurde non fa preparare memoria.</summary>
    public const int MostSide = 30_000;

    /// <summary>Larghezza e altezza di un png, jpg, gif o webp; null se non si leggono.</summary>
    public static (int Width, int Height)? Size(byte[] bytes)
    {
        (int Width, int Height)? size = BookMarkdown.PictureType(bytes) switch
        {
            "png" when bytes.Length >= 24 => (Big32(bytes, 16), Big32(bytes, 20)),
            "gif" when bytes.Length >= 10 => (Little16(bytes, 6), Little16(bytes, 8)),
            "jpg" => Jpeg(bytes),
            "webp" => Webp(bytes),
            _ => null
        };

        return size is { Width: > 0 and <= MostSide, Height: > 0 and <= MostSide } ? size : null;
    }

    private static int Big32(byte[] bytes, int at) => BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(at));

    private static int Big16(byte[] bytes, int at) => BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(at));

    private static int Little16(byte[] bytes, int at) => BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(at));

    /// <summary>Un segmento di un JPEG: il suo segno, dove comincia il contenuto e quanto e' lungo.</summary>
    internal static IEnumerable<(byte Mark, int At, int Length)> Segments(byte[] bytes)
    {
        int at = 2;

        while (at + 4 <= bytes.Length)
        {
            if (bytes[at] != 0xFF)
            {
                yield break;
            }

            byte mark = bytes[at + 1];

            if (mark == 0xFF)
            {
                at++;
                continue;
            }

            if (mark is 0x01 or (>= 0xD0 and <= 0xD8))
            {
                at += 2;
                continue;
            }

            int length = Big16(bytes, at + 2);

            if (mark is 0xD9 or 0xDA || length < 2 || at + 2 + length > bytes.Length)
            {
                yield break;
            }

            yield return (mark, at + 4, length - 2);
            at += 2 + length;
        }
    }

    /// <summary>L'inizio dell'immagine in un JPEG: SOF0…SOF15, tranne le tabelle (C4, C8, CC).</summary>
    internal static bool IsFrame(byte mark) => mark is >= 0xC0 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC;

    private static (int, int)? Jpeg(byte[] bytes)
    {
        foreach ((byte mark, int at, int length) in Segments(bytes))
        {
            if (IsFrame(mark) && length >= 5)
            {
                return Turned(bytes) ? (Big16(bytes, at + 1), Big16(bytes, at + 3)) : (Big16(bytes, at + 3), Big16(bytes, at + 1));
            }
        }

        return null;
    }

    private static bool Turned(byte[] bytes) => Orientation(bytes) >= 5;

    /// <summary>Come va girata una foto (EXIF, da 1 a 8); 1 se non lo dice.</summary>
    public static int Orientation(byte[] bytes)
    {
        foreach ((byte mark, int at, int length) in Segments(bytes))
        {
            if (mark != 0xE1 || length < 14 || Encoding.ASCII.GetString(bytes, at, 4) != "Exif")
            {
                continue;
            }

            ReadOnlySpan<byte> tiff = bytes.AsSpan(at + 6, length - 6);
            bool little = tiff[0] == 'I';
            uint first = little ? BinaryPrimitives.ReadUInt32LittleEndian(tiff[4..]) : BinaryPrimitives.ReadUInt32BigEndian(tiff[4..]);

            if (first + 2 > tiff.Length)
            {
                return 1;
            }

            int entries = Short(tiff, (int)first, little);

            for (int i = 0; i < entries && first + 2 + ((i + 1) * 12) <= tiff.Length; i++)
            {
                int entry = (int)first + 2 + (i * 12);

                if (Short(tiff, entry, little) == 0x0112)
                {
                    int turn = Short(tiff, entry + 8, little);
                    return turn is >= 1 and <= 8 ? turn : 1;
                }
            }
        }

        return 1;
    }

    private static int Short(ReadOnlySpan<byte> bytes, int at, bool little) =>
        little ? BinaryPrimitives.ReadUInt16LittleEndian(bytes[at..]) : BinaryPrimitives.ReadUInt16BigEndian(bytes[at..]);

    private static (int, int)? Webp(byte[] bytes)
    {
        if (bytes.Length < 30)
        {
            return null;
        }

        switch (Encoding.ASCII.GetString(bytes, 12, 4))
        {
            case "VP8 ":
                return (Little16(bytes, 26) & 0x3FFF, Little16(bytes, 28) & 0x3FFF);

            case "VP8L":
                uint packed = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(21));
                return ((int)(packed & 0x3FFF) + 1, (int)((packed >> 14) & 0x3FFF) + 1);

            case "VP8X":
                return ((bytes[24] | (bytes[25] << 8) | (bytes[26] << 16)) + 1, (bytes[27] | (bytes[28] << 8) | (bytes[29] << 16)) + 1);

            default:
                return null;
        }
    }
}
