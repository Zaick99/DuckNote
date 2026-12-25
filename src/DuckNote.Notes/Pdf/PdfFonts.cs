namespace DuckNote.Notes.Pdf;

/// <summary>Come si scrive un pezzo di testo nel PDF.</summary>
[Flags]
internal enum PdfFace
{
    Regular = 0,
    Bold = 1,
    Italic = 2,
    Mono = 4
}

/// <summary>Un carattere messo nel PDF, coi segni che il documento ha usato davvero.</summary>
internal sealed class PdfFont(TrueTypeFont source, int number, bool leaning)
{
    public TrueTypeFont Source { get; } = source;

    public string Name { get; } = "F" + number;

    /// <summary>Il corsivo non c'e' fra i caratteri del sistema: si inclina quello dritto.</summary>
    public bool Leaning { get; } = leaning;

    /// <summary>I segni usati e la lettera di ognuno: il testo del PDF si cerca e si copia.</summary>
    public SortedDictionary<ushort, int> Used { get; } = [];

    public ushort Use(int letter)
    {
        ushort glyph = Source.Glyph(letter);
        // il quadratino vale per tutte le lettere che non ci sono: copiandolo non deve diventarne una
        Used.TryAdd(glyph, glyph == 0 ? 0xFFFD : letter);
        return glyph;
    }
}

/// <summary>
/// I caratteri di un'esportazione, presi da quelli del sistema: quelli della nota (Segoe UI e
/// Consolas su Windows, Arial e Menlo sul Mac) e, per le lettere che non hanno (simboli, altre
/// scritture), i ripieghi nell'ordine. Nel PDF entrano solo i segni usati.
/// </summary>
internal sealed class PdfFonts
{
    private readonly Dictionary<PdfFace, PdfFont> _faces = [];
    private readonly List<PdfFont> _all = [];
    private readonly Queue<Func<TrueTypeFont?>> _spares;
    private readonly List<PdfFont> _open = [];
    private readonly Dictionary<(PdfFace, int), (PdfFont, ushort)> _known = [];

    private PdfFonts(Func<PdfFace, TrueTypeFont?> find, IEnumerable<Func<TrueTypeFont?>> spares)
    {
        for (int i = 0; i < 8; i++)
        {
            PdfFace face = (PdfFace)i;

            if (find(face) is { } font)
            {
                _faces[face] = Add(font, leaning: false);
            }
            else if (_faces.TryGetValue(face & ~PdfFace.Italic, out PdfFont? straight))
            {
                _faces[face] = face.HasFlag(PdfFace.Italic) ? Add(straight.Source, leaning: true) : straight;
            }
            else if (_faces.TryGetValue(face & ~PdfFace.Mono, out PdfFont? plain) || _faces.TryGetValue(PdfFace.Regular, out plain))
            {
                _faces[face] = plain;
            }
            else
            {
                throw new IOException(L.T("Non si trovano i caratteri del sistema per scrivere il PDF."));
            }
        }

        _spares = new Queue<Func<TrueTypeFont?>>(spares);
    }

    /// <summary>Le lettere che nessun carattere di questo computer ha: nel PDF sono un quadratino, e lo si dice.</summary>
    public SortedSet<int> Missing { get; } = [];

    public IEnumerable<PdfFont> Used => _all.Where(font => font.Used.Count > 0);

    public PdfFont Of(PdfFace face) => _faces[face];

    /// <summary>Un carattere solo per tutto (le prove).</summary>
    public static PdfFonts Of(TrueTypeFont font) => new(face => face == PdfFace.Regular ? font : null, []);

    /// <summary>I caratteri di questo computer.</summary>
    /// <exception cref="IOException">Non c'e' nessuno dei caratteri conosciuti.</exception>
    public static PdfFonts System()
    {
        if (OperatingSystem.IsWindows())
        {
            string dir = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
            return Build([dir],
                [["segoeui.ttf", "segoeuib.ttf", "segoeuii.ttf", "segoeuiz.ttf"], ["arial.ttf", "arialbd.ttf", "ariali.ttf", "arialbi.ttf"]],
                [["consola.ttf", "consolab.ttf", "consolai.ttf", "consolaz.ttf"], ["cour.ttf", "courbd.ttf", "couri.ttf", "courbi.ttf"]],
                ["seguisym.ttf", "seguiemj.ttf", "arial.ttf", "msyh.ttc", "msgothic.ttc", "malgun.ttf", "simsun.ttc"]);
        }

        if (OperatingSystem.IsMacOS())
        {
            return Build(["/System/Library/Fonts/Supplemental", "/System/Library/Fonts", "/Library/Fonts"],
                [["Arial.ttf", "Arial Bold.ttf", "Arial Italic.ttf", "Arial Bold Italic.ttf"], ["HelveticaNeue.ttc", "HelveticaNeue.ttc", "HelveticaNeue.ttc", "HelveticaNeue.ttc"], ["Verdana.ttf", "Verdana Bold.ttf", "Verdana Italic.ttf", "Verdana Bold Italic.ttf"]],
                [["Menlo.ttc", "Menlo.ttc", "Menlo.ttc", "Menlo.ttc"], ["Courier New.ttf", "Courier New Bold.ttf", "Courier New Italic.ttf", "Courier New Bold Italic.ttf"]],
                ["Apple Symbols.ttf", "Arial Unicode.ttf", "ZapfDingbats.ttf", "Menlo.ttc"]);
        }

        return Build([.. new[] { "liberation", "dejavu", "freefont", "droid", "wqy", "" }.Select(sub => Path.Combine("/usr/share/fonts/truetype", sub))],
            [["LiberationSans-Regular.ttf", "LiberationSans-Bold.ttf", "LiberationSans-Italic.ttf", "LiberationSans-BoldItalic.ttf"], ["DejaVuSans.ttf", "DejaVuSans-Bold.ttf", "", ""]],
            [["DejaVuSansMono.ttf", "DejaVuSansMono-Bold.ttf", "DejaVuSansMono-Oblique.ttf", "DejaVuSansMono-BoldOblique.ttf"], ["LiberationMono-Regular.ttf", "LiberationMono-Bold.ttf", "", ""]],
            ["DejaVuSans.ttf", "FreeSans.ttf", "DroidSansFallbackFull.ttf", "wqy-zenhei.ttc"]);
    }

    /// <summary>
    /// Il carattere e il segno di una lettera: quello chiesto, se l'ha, o il primo ripiego che
    /// l'ha. Se non l'ha nessuno, il quadratino del carattere chiesto.
    /// </summary>
    public (PdfFont Font, ushort Glyph) Pick(PdfFace face, int letter)
    {
        if (_known.TryGetValue((face, letter), out (PdfFont, ushort) known))
        {
            return known;
        }

        PdfFont wanted = _faces[face];
        PdfFont font = wanted.Source.Glyph(letter) != 0 ? wanted : Spare(letter) ?? wanted;

        if (font.Source.Glyph(letter) == 0)
        {
            Missing.Add(letter);
        }

        return _known[(face, letter)] = (font, font.Use(letter));
    }

    private PdfFont? Spare(int letter)
    {
        if (_open.FirstOrDefault(font => font.Source.Glyph(letter) != 0) is { } open)
        {
            return open;
        }

        while (_spares.TryDequeue(out Func<TrueTypeFont?>? next))
        {
            if (next() is { } font)
            {
                PdfFont spare = Add(font, leaning: false);
                _open.Add(spare);

                if (font.Glyph(letter) != 0)
                {
                    return spare;
                }
            }
        }

        return null;
    }

    private PdfFont Add(TrueTypeFont font, bool leaning)
    {
        PdfFont added = new(font, _all.Count + 1, leaning);
        _all.Add(added);
        return added;
    }

    private static PdfFonts Build(string[] dirs, string[][] text, string[][] mono, string[] spares)
    {
        string[] styles = ["Regular", "Bold", "Italic", "Bold Italic"];
        TrueTypeFont? Open(string name, string style) =>
            name.Length == 0 ? null : dirs.Select(dir => TrueTypeFont.Open(Path.Combine(dir, name), style)).FirstOrDefault(font => font is not null);

        // una famiglia vale se c'e' almeno il tondo
        string[] Family(string[][] families) => families.FirstOrDefault(family => Open(family[0], styles[0]) is not null) ?? ["", "", "", ""];

        string[] sans = Family(text), fixedWidth = Family(mono);
        return new PdfFonts(
            face =>
            {
                int style = (int)face & 3;
                TrueTypeFont? font = Open((face.HasFlag(PdfFace.Mono) ? fixedWidth : sans)[style], styles[style]);
                // in una raccolta senza quello stile non si prende un altro per lui
                return font is not null && style > 0 && font.Style.Equals(styles[0], StringComparison.OrdinalIgnoreCase) ? null : font;
            },
            spares.Select(name => (Func<TrueTypeFont?>)(() => Open(name, styles[0]))));
    }
}
