using System.Globalization;
using DuckNote.Notes.Notebook;
using DuckNote.Notes.Sheets;

namespace DuckNote.Notes.Calendar;

/// <summary>La fascia sopra un foglio d'intervento (vedi <see cref="Intervention.Strip"/>).</summary>
public sealed record InterventionStrip(string Device, bool IsNode, string DeviceTip, string Item, string ItemTip, DateOnly? Pending, string Closed);

/// <summary>
/// Il diario degli interventi: «Apri intervento» (dalla mappa, da Rete, da una voce del
/// calendario) fa un foglio da un modello (data, motivo, procedura, esito, prossimo controllo)
/// nel libro «Interventi», e una voce «Da fare» del calendario lo tiene legato all'apparato o
/// all'host. Il legame e' tutto nella voce, per id: <see cref="AgendaItem.Link"/> (l'apparato,
/// per mappa e id) e <see cref="AgendaItem.Sheet"/> (il foglio). Rinominare l'apparato o il
/// foglio, o spostare il foglio, non lo rompe.
/// </summary>
public static class Intervention
{
    /// <summary>Il libro dove vanno i fogli degli interventi (si fa la prima volta).</summary>
    public static string VolumeName => L.T("Interventi");

    /// <summary>Il libro degli interventi, anche se e' nato quando la lingua era un'altra.</summary>
    public static bool IsVolume(string title) => L.Same(title, "Interventi");

    /// <summary>Di chi si parla: l'apparato o l'host della voce, se no il suo titolo.</summary>
    public static string Subject(AgendaLink? link, string title = "")
    {
        if (link?.Shown is { Length: > 0 } shown)
        {
            return shown;
        }

        return title.Trim() is { Length: > 0 } clean ? clean : L.T("intervento");
    }

    /// <summary>Il nome del foglio nella barra laterale: l'apparato e il giorno.</summary>
    public static string SheetName(string subject, DateOnly day) =>
        PageIds.Clean($"{subject} \u00b7 {day.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)}");

    /// <summary>Il titolo della voce che un intervento fa nel calendario, se non nasce da una voce.</summary>
    public static string ItemTitle(string subject) => L.F($"Intervento su {subject}");

    /// <summary>
    /// Il foglio da compilare: il titolo, di chi e quando, e le sezioni Motivo (il titolo e le
    /// note della voce, se nasce da una), Procedura (una spunta), Esito e Prossimo controllo.
    /// </summary>
    public static SheetDoc Template(string subject, AgendaLink? link, DateOnly day, string reason = "", string notes = "")
    {
        SheetDoc doc = new();
        doc.Blocks.Add(SheetLine.Of(LineKind.Heading1, L.F($"Intervento su {subject}")));
        doc.Blocks.Add(Field(L.T("Data"), day.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)));

        if (link is not null)
        {
            string where = link.Name.Length > 0 && link.Host.Length > 0 && link.Name != link.Host
                ? $"{link.Name} ({link.Host})"
                : link.Shown;
            doc.Blocks.Add(Field(link.Kind == AgendaLink.NodeKind ? L.T("Apparato") : "Host", where));
        }

        doc.Blocks.Add(SheetLine.Of(LineKind.Heading2, L.T("Motivo")));
        doc.Blocks.Add(SheetLine.Of(LineKind.Text, reason.Trim()));

        foreach (string line in notes.Split('\n').Select(line => line.TrimEnd()).Where(line => line.Length > 0).Take(20))
        {
            doc.Blocks.Add(SheetLine.Of(LineKind.Text, line));
        }

        doc.Blocks.Add(SheetLine.Of(LineKind.Heading2, L.T("Procedura")));
        doc.Blocks.Add(SheetLine.Empty(LineKind.Todo));
        doc.Blocks.Add(SheetLine.Of(LineKind.Heading2, L.T("Esito")));
        doc.Blocks.Add(SheetLine.Empty());
        doc.Blocks.Add(SheetLine.Of(LineKind.Heading2, L.T("Prossimo controllo")));
        doc.Blocks.Add(SheetLine.Empty());

        return doc;
    }

    private static SheetLine Field(string label, string value) =>
        new(LineKind.Text, [new TextPiece(label + ": ", TextMarks.Bold), new TextPiece(value)]);

    /// <summary>
    /// La volta che «Concludi» segna come fatta: per una voce che non si ripete la sua data (se
    /// non e' gia' fatta); per una che si ripete la prima non fatta fino a oggi, se no la prossima.
    /// Null se non resta niente da fare.
    /// </summary>
    public static DateOnly? Pending(AgendaItem item, DateOnly today)
    {
        if (item.Repeat.Length == 0)
        {
            return item.Done.Contains(item.Date) ? null : item.Date;
        }

        DateOnly from = item.Date > today.AddYears(-1) ? item.Date : today.AddYears(-1);

        foreach (DateOnly day in Agenda.Dates(item, from, today.AddYears(1)))
        {
            if (!item.Done.Contains(day))
            {
                return day;
            }
        }

        return null;
    }

    /// <summary>La voce di un foglio d'intervento, se ce n'e' una.</summary>
    public static AgendaItem? Of(Agenda agenda, string sheetId) =>
        sheetId.Length == 0 ? null : agenda.Items.FirstOrDefault(item => item.Sheet == sheetId && !item.Row);

    /// <summary>
    /// L'attivita' nata da una riga: «Da fare» nel giorno scelto, col testo della riga per titolo
    /// (senza il segno della spunta), legata al foglio. La riga la indichera' col collegamento.
    /// </summary>
    public static AgendaItem RowTask(string text, string sheetId, DateOnly day)
    {
        string title = string.Concat(text.Where(letter => !char.IsControl(letter))).Trim().TrimStart('\u2610', '\u2611', '\u25cf').Trim();

        if (title.Length > 200)
        {
            title = title[..200].TrimEnd();
        }

        return new AgendaItem
        {
            Id = Agenda.NewId(),
            Kind = AgendaKinds.Todo,
            Title = title.Length > 0 ? title : L.T("Attivit\u00e0"),
            Date = day,
            Sheet = sheetId,
            Row = true
        };
    }

    /// <summary>
    /// Il legame con il nome di adesso: un apparato rinominato sulla mappa si legge col nome
    /// nuovo (il legame e' per id); uno tolto dalla mappa resta col nome di quando fu scelto.
    /// </summary>
    public static AgendaLink? Current(AgendaLink? link, IReadOnlyList<Dictionary<string, string>> devices)
    {
        if (link is not { Kind: AgendaLink.NodeKind })
        {
            return link;
        }

        Dictionary<string, string>? device = devices.FirstOrDefault(one =>
            one.GetValueOrDefault("node") == link.Node && (link.Map.Length == 0 || one.GetValueOrDefault("map") == link.Map));

        if (device is null)
        {
            return link;
        }

        return link with
        {
            Name = device.GetValueOrDefault("name") is { Length: > 0 } name ? name : link.Name,
            Host = device.GetValueOrDefault("host") is { Length: > 0 } host ? host : link.Host
        };
    }

    /// <summary>
    /// Quello che dice la fascia sopra un foglio d'intervento: l'apparato (e se c'e' ancora), la
    /// voce del calendario col suo giorno, la volta da concludere o quando e' stata conclusa.
    /// </summary>
    public static InterventionStrip Strip(AgendaItem item, AgendaLink? link, bool gone, DateOnly today)
    {
        string day = item.Date.ToString("dd/MM", CultureInfo.InvariantCulture);
        DateOnly? pending = Pending(item, today);
        string closed = pending is null && item.Done.Count > 0
            ? L.T("Concluso il ") + item.Done.Max.ToString("dd/MM", CultureInfo.InvariantCulture)
            : L.T("Concluso");

        return new InterventionStrip(
            link?.Shown ?? string.Empty,
            link?.Kind == AgendaLink.NodeKind,
            gone
                ? L.T("Non c'\u00e8 pi\u00f9 sulla mappa: il legame resta col nome di quando fu scelto")
                : link?.Kind == AgendaLink.NodeKind ? L.T("Mostralo sulla mappa") : L.T("Mostralo nella pagina Rete"),
            $"{(item.Title.Length > 0 ? item.Title : L.T("Senza titolo"))} \u00b7 {day}",
            L.F($"{AgendaKinds.Label(item.Kind)} nel calendario: aprila"),
            pending,
            closed);
    }

    /// <summary>Se l'apparato di un legame c'e' ancora sulla mappa (un host c'e' sempre).</summary>
    public static bool Exists(AgendaLink link, IReadOnlyList<Dictionary<string, string>> devices) =>
        link.Kind != AgendaLink.NodeKind
        || devices.Any(one => one.GetValueOrDefault("node") == link.Node && (link.Map.Length == 0 || one.GetValueOrDefault("map") == link.Map));
}
