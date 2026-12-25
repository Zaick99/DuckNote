using System.Globalization;
using DuckNote.Notes.Sheets;

namespace DuckNote.Notes.Library;

/// <summary>Una riga di una versione precedente; <paramref name="Gone"/>: nella pagina di adesso non c'e' piu'.</summary>
public sealed record VersionLine(string Text, LineKind Kind, bool Done, bool Gone);

/// <summary>Una versione da guardare: le sue righe, quante mancano adesso e quante se ne sono scritte dopo.</summary>
public sealed record VersionView(IReadOnlyList<VersionLine> Lines, int Gone, int Later, bool Cut)
{
    public bool Same => Gone == 0 && Later == 0;

    /// <summary>In una riga, cosa cambia fra la versione e la pagina di adesso.</summary>
    public string Summary
    {
        get
        {
            string back = Gone switch
            {
                0 => string.Empty,
                1 => L.T("1 riga che adesso non c'è"),
                _ => L.F($"{Gone} righe che adesso non ci sono")
            };
            string later = Later switch
            {
                0 => string.Empty,
                1 => L.T("1 riga scritta dopo"),
                _ => L.F($"{Later} righe scritte dopo")
            };
            string both = string.Join("  ·  ", ((string[])[back, later]).Where(text => text.Length > 0));
            return both.Length > 0 ? both : L.T("Lo stesso testo di adesso");
        }
    }
}

/// <summary>Come si raccontano le versioni precedenti di una pagina, uguale nelle due app.</summary>
public static class VersionText
{
    /// <summary>Le righe che si mostrano: di piu' non servono a riconoscere una versione.</summary>
    public const int Most = 1200;

    public static VersionView Compare(SheetDoc old, SheetDoc? now)
    {
        ArgumentNullException.ThrowIfNull(old);

        // quante volte ogni riga c'e' adesso: una riga spostata non e' ne' persa ne' nuova
        Dictionary<string, int> present = new(StringComparer.Ordinal);

        foreach (VersionLine line in Rows(now).Where(line => line.Text.Length > 0))
        {
            present[line.Text] = present.GetValueOrDefault(line.Text) + 1;
        }

        List<VersionLine> lines = [];
        int gone = 0;
        int count = 0;

        foreach (VersionLine line in Rows(old))
        {
            bool lost = line.Text.Length > 0 && now is not null;

            if (lost && present.TryGetValue(line.Text, out int left) && left > 0)
            {
                present[line.Text] = left - 1;
                lost = false;
            }

            gone += lost ? 1 : 0;

            if (++count <= Most)
            {
                lines.Add(line with { Gone = lost });
            }
        }

        return new VersionView(lines, gone, now is null ? 0 : present.Values.Sum(), count > Most);
    }

    /// <summary>"Oggi, 14:32", "Ieri, 09:10", "lunedì 3 marzo, 14:32".</summary>
    public static string When(DateTime utc, DateTime now)
    {
        DateTime when = utc.ToLocalTime();
        string hour = L.Clock(when);

        return (now.Date - when.Date).Days switch
        {
            0 => L.F($"Oggi, {hour}"),
            1 => L.F($"Ieri, {hour}"),
            _ => string.Create(CultureInfo.CurrentCulture, $"{when.ToString("dddd d MMMM", CultureInfo.CurrentCulture)}, {hour}")
        };
    }

    public static string Why(VersionReason reason) => reason switch
    {
        VersionReason.Outside => L.T("Prima di una modifica fatta altrove"),
        VersionReason.OtherComputer => L.T("Scritta su un altro computer"),
        VersionReason.BeforeRestore => L.T("Prima di tornare indietro"),
        _ => L.T("Com'era prima di una modifica")
    };

    /// <summary>Una riga di testo per ogni riga del foglio; le righe di una tabella con le celle affiancate.</summary>
    private static IEnumerable<VersionLine> Rows(SheetDoc? doc)
    {
        if (doc is null)
        {
            yield break;
        }

        foreach (SheetBlock block in doc.Blocks)
        {
            switch (block)
            {
                case SheetTable table:
                    foreach (IReadOnlyList<IReadOnlyList<SheetLine>> row in table.Rows)
                    {
                        yield return new VersionLine(string.Join("   |   ", row.Select(cell => string.Join(' ', cell.Select(Words)))), LineKind.Text, false, false);
                    }

                    break;

                case SheetLine { Kind: LineKind.Code } code:
                    foreach (string line in code.Text.Split('\n'))
                    {
                        yield return new VersionLine(line, LineKind.Code, false, false);
                    }

                    break;

                case SheetLine line:
                    yield return new VersionLine(line.Kind == LineKind.Rule ? "———" : Words(line), line.Kind, line.Done, false);
                    break;
            }
        }
    }

    private static string Words(SheetLine line)
    {
        string text = line.Text.Replace('\n', ' ').Trim();
        int pictures = line.Pieces.Count(piece => piece is InsetPiece);
        return pictures == 0 ? text : (text + " " + string.Concat(Enumerable.Repeat(L.T("[immagine]"), pictures))).Trim();
    }
}
