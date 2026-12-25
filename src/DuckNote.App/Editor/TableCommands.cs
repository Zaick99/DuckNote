using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

namespace DuckNote.App.Editor;

/// <summary>
/// Tabelle vere: intestazione con il suo sfondo, bordi di un pixel, celle che si attraversano
/// col tab. Righe di barre verticali scritte a mano (le tabelle di una volta) si recuperano:
/// cursore in quel blocco, Inserisci tabella, e diventano una tabella.
/// </summary>
public sealed class TableCommands(RichTextBox editor, TextCommands commands)
{
    private static readonly string Placeholder = L.T("Colonna");

    private static readonly Thickness CellBorder = new(0, 0, 1, 1);
    private static readonly Thickness TableEdge = new(1, 1, 0, 0);
    private static readonly Thickness CellPadding = new(8, 4, 8, 4);

    public event Action<string>? Refused;

    private sealed record Spot(Table Table, TableRowGroup Group, TableRow Row, TableCell Cell);

    /// <summary>
    /// La tabella va dov'e' il cursore: al posto di una riga vuota, sopra la riga se il cursore e'
    /// all'inizio, sotto se e' alla fine, e a meta' riga la riga si divide e la tabella va in
    /// mezzo. Righe di barre verticali sotto al cursore diventano la tabella.
    /// </summary>
    public void Insert()
    {
        TextPointer? caret = editor.Selection?.Start ?? editor.CaretPosition;

        if (caret?.Paragraph is not { } here || Doc.Siblings(here) is not { } where)
        {
            return;
        }

        if (Inside() is not null)
        {
            Refused?.Invoke(L.T("Il cursore è dentro una tabella: escine per crearne un'altra."));
            return;
        }

        List<Paragraph>? written = Written(here);
        Paragraph? landing = null;

        commands.Change(() =>
        {
            Table table = written is null ? Fresh() : Converted(written);

            if (written is not null)
            {
                where.InsertBefore(written[0], table);

                foreach (Paragraph row in written)
                {
                    where.Remove(row);
                }
            }
            else if (Nothing(here.ContentStart, here.ContentEnd))
            {
                where.InsertBefore(here, table);
                where.Remove(here);
            }
            else if (Nothing(here.ContentStart, caret))
            {
                where.InsertBefore(here, table);
            }
            else if (Nothing(caret, here.ContentEnd))
            {
                where.InsertAfter(here, table);
            }
            else
            {
                Split(here, caret, table);
            }

            if (table.NextBlock is null)
            {
                where.InsertAfter(table, Doc.Row());
            }

            landing = Opening(table);
        });

        Land(landing);
    }

    /// <summary>
    /// Tab nella tabella: la cella dopo (con Maiusc quella prima), a capo di riga in riga;
    /// dall'ultima si apre una riga nuova, cosi' una tabella si riempie senza lasciare la
    /// tastiera. False fuori dalle tabelle: Tab fa quello di sempre.
    /// </summary>
    public bool Hop(bool forward)
    {
        if (Inside() is not { } spot)
        {
            return false;
        }

        List<TableCell> cells = [.. spot.Group.Rows.SelectMany(row => row.Cells)];
        int next = cells.IndexOf(spot.Cell) + (forward ? 1 : -1);

        if (next == cells.Count)
        {
            AddRow();
            return true;
        }

        if (next >= 0 && cells[next].Blocks.LastBlock is Paragraph last)
        {
            editor.CaretPosition = last.ContentEnd;
            editor.Focus();
        }

        return true;
    }

    public void AddRow() => AddRow(below: true);

    /// <summary>Una riga sopra a quella del cursore. Non sopra l'intestazione: la prima riga resta lei.</summary>
    public void AddRowAbove() => AddRow(below: false);

    private void AddRow(bool below)
    {
        if (Inside() is not { } spot)
        {
            Refused?.Invoke(L.T("Metti il cursore dentro una tabella."));
            return;
        }

        int at = spot.Group.Rows.IndexOf(spot.Row);

        if (!below && at == 0 && IsHeader(spot))
        {
            Refused?.Invoke(L.T("L'intestazione resta la prima riga: sopra non si aggiunge."));
            return;
        }

        TableRow fresh = Row(Enumerable.Repeat(string.Empty, spot.Row.Cells.Count), header: false);
        commands.Change(() => spot.Group.Rows.Insert(below ? at + 1 : at, fresh));
        Land(Opening(fresh));
    }

    /// <summary>Dove sta un punto in una tabella: la riga (0 e' l'intestazione), quante righe e quante colonne.</summary>
    public sealed record Place(int Row, int Rows, int Columns, bool Header);

    /// <summary>La riga e la tabella del punto, o null fuori dalle tabelle.</summary>
    public static Place? At(TextPointer? point)
    {
        if (Spotted(point) is not { } spot)
        {
            return null;
        }

        int row = spot.Group.Rows.IndexOf(spot.Row);
        return new Place(row, spot.Group.Rows.Count, spot.Row.Cells.Count, row == 0 && IsHeader(spot));
    }

    /// <summary>Il cursore e' nell'intestazione (la prima riga, scritta in grassetto su fondo suo).</summary>
    public bool InHeader() => At(editor.CaretPosition) is { Header: true };

    public void RemoveRow()
    {
        if (Inside() is not { } spot)
        {
            Refused?.Invoke(L.T("Metti il cursore dentro una tabella."));
            return;
        }

        int at = spot.Group.Rows.IndexOf(spot.Row);

        if (at == 0)
        {
            Refused?.Invoke(L.T("L'intestazione non si toglie: per togliere tutto, seleziona la tabella e cancellala."));
            return;
        }

        int column = spot.Row.Cells.IndexOf(spot.Cell);
        commands.Change(() => spot.Group.Rows.Remove(spot.Row));

        // il cursore resta nella stessa colonna, nella riga che ha preso il posto (o in quella prima,
        // se era l'ultima): come sul Mac
        Land(CellAt(spot.Group.Rows[Math.Min(at, spot.Group.Rows.Count - 1)], column));
    }

    public void AddColumn() => AddColumn(right: true);

    /// <summary>Una colonna a sinistra di quella del cursore (che resta nella sua cella).</summary>
    public void AddColumnLeft() => AddColumn(right: false);

    private void AddColumn(bool right)
    {
        if (Inside() is not { } spot)
        {
            Refused?.Invoke(L.T("Metti il cursore dentro una tabella."));
            return;
        }

        int at = spot.Row.Cells.IndexOf(spot.Cell) + (right ? 1 : 0);
        TableRow header = spot.Group.Rows[0];

        commands.Change(() =>
        {
            spot.Table.Columns.Add(Column());

            foreach (TableRow row in spot.Group.Rows)
            {
                bool heading = ReferenceEquals(row, header);
                row.Cells.Insert(Math.Min(at, row.Cells.Count), Cell(heading ? Placeholder : string.Empty, heading));
            }
        });
    }

    public void RemoveColumn()
    {
        if (Inside() is not { } spot)
        {
            Refused?.Invoke(L.T("Metti il cursore dentro una tabella."));
            return;
        }

        if (spot.Row.Cells.Count <= 1)
        {
            Refused?.Invoke(L.T("Resta una colonna sola."));
            return;
        }

        int at = spot.Row.Cells.IndexOf(spot.Cell);

        commands.Change(() =>
        {
            foreach (TableRow row in spot.Group.Rows)
            {
                if (at < row.Cells.Count)
                {
                    row.Cells.RemoveAt(at);
                }
            }

            spot.Table.Columns.RemoveAt(spot.Table.Columns.Count - 1);
        });

        // il cursore era nella colonna tolta: resta nella stessa riga, nella cella che ha preso il posto
        // (o in quella prima, se era l'ultima)
        Land(CellAt(spot.Row, at));
    }

    /// <summary>La prima riga di testo della cella <paramref name="column"/> (tenuta dentro la riga).</summary>
    private static Paragraph? CellAt(TableRow row, int column) =>
        row.Cells.Count == 0 ? null : row.Cells[Math.Clamp(column, 0, row.Cells.Count - 1)].Blocks.FirstBlock as Paragraph;

    /// <summary>Una tabella costruita da righe di testo (per mandare in nota i risultati di una scansione).</summary>
    public Table Build(IReadOnlyList<string> header, IEnumerable<IReadOnlyList<string>> rows)
    {
        Table table = Shell(header.Count);
        table.RowGroups[0].Rows.Add(Row(header, header: true));

        foreach (IReadOnlyList<string> row in rows)
        {
            table.RowGroups[0].Rows.Add(Row(row, header: false));
        }

        return table;
    }

    private Table Fresh()
    {
        Table table = Shell(2);
        table.RowGroups[0].Rows.Add(Row([Placeholder, Placeholder], header: true));
        table.RowGroups[0].Rows.Add(Row([string.Empty, string.Empty], header: false));

        return table;
    }

    private Table Converted(List<Paragraph> written)
    {
        string[][] rows = [.. written.Select(line => Cells(Doc.LineOf(line))).Where(cells => !IsRuler(cells))];
        int columns = rows.Length == 0 ? 2 : rows.Max(row => row.Length);
        Table table = Shell(columns);

        for (int i = 0; i < rows.Length; i++)
        {
            table.RowGroups[0].Rows.Add(Row(rows[i].Concat(Enumerable.Repeat(string.Empty, columns - rows[i].Length)), header: i == 0));
        }

        if (rows.Length == 0)
        {
            table.RowGroups[0].Rows.Add(Row(Enumerable.Repeat(Placeholder, columns), header: true));
        }

        return table;
    }

    private static Table Shell(int columns)
    {
        Table table = new()
        {
            CellSpacing = 0,
            Margin = new Thickness(0, 6, 0, 8),
            BorderBrush = Palette.TableLine,
            BorderThickness = TableEdge
        };

        for (int i = 0; i < columns; i++)
        {
            table.Columns.Add(Column());
        }

        table.RowGroups.Add(new TableRowGroup());

        return table;
    }

    private static TableColumn Column() => new() { Width = new GridLength(1, GridUnitType.Star) };

    private static TableRow Row(IEnumerable<string> texts, bool header)
    {
        TableRow row = new();

        foreach (string text in texts)
        {
            row.Cells.Add(Cell(text, header));
        }

        return row;
    }

    private static TableCell Cell(string text, bool header) => new(Doc.Row(text))
    {
        Padding = CellPadding,
        BorderBrush = Palette.TableLine,
        BorderThickness = CellBorder,
        Background = header ? Palette.TableHead : null,
        FontWeight = header ? FontWeights.SemiBold : FontWeights.Normal
    };

    private Spot? Inside() => Spotted(editor.CaretPosition);

    private static Spot? Spotted(TextPointer? point) =>
        point?.Paragraph is { Parent: TableCell { Parent: TableRow { Parent: TableRowGroup { Parent: Table table } group } row } cell }
            ? new Spot(table, group, row, cell)
            : null;

    /// <summary>
    /// La prima riga del primo gruppo e' l'intestazione (cosi' la scrive anche il Mac, SheetJson.cs):
    /// lo e' sempre, anche se qualcuno le ha tolto il grassetto.
    /// </summary>
    private static bool IsHeader(Spot spot) =>
        ReferenceEquals(spot.Group, spot.Table.RowGroups.FirstOrDefault()) && spot.Group.Rows.IndexOf(spot.Row) == 0;

    /// <summary>A meta' riga: quel che sta dopo il cursore va in una riga sua, la tabella fra le due.</summary>
    private static void Split(Paragraph here, TextPointer caret, Table table)
    {
        try
        {
            if (caret.InsertParagraphBreak()?.Paragraph is { } rest && Doc.Siblings(rest) is { } around)
            {
                around.InsertBefore(rest, table);
                return;
            }
        }
        catch (InvalidOperationException)
        {
            // un punto che non si divide (dentro un collegamento): la tabella va sotto la riga
        }

        Doc.Siblings(here)?.InsertAfter(here, table);
    }

    /// <summary>Fra i due punti non c'e' niente: ne' testo (a parte gli spazi) ne' un riquadro.</summary>
    private static bool Nothing(TextPointer from, TextPointer to)
    {
        for (TextPointer? at = from; at is not null && at.CompareTo(to) < 0; at = at.GetNextContextPosition(LogicalDirection.Forward))
        {
            switch (at.GetPointerContext(LogicalDirection.Forward))
            {
                case TextPointerContext.EmbeddedElement:
                    return false;
                case TextPointerContext.Text:
                    string run = at.GetTextInRun(LogicalDirection.Forward);
                    int length = Math.Max(0, Math.Min(run.Length, at.GetOffsetToPosition(to)));

                    if (run[..length].Trim().Length > 0)
                    {
                        return false;
                    }

                    break;
            }
        }

        return true;
    }

    private static Paragraph? Opening(Table table)
    {
        TableRowGroup group = table.RowGroups[0];

        return group.Rows.Count > 1 ? Opening(group.Rows[1]) : group.Rows.Count > 0 ? Opening(group.Rows[0]) : null;
    }

    private static Paragraph? Opening(TableRow row) => row.Cells.FirstOrDefault()?.Blocks.FirstBlock as Paragraph;

    private void Land(Paragraph? landing)
    {
        if (landing?.Parent is not null)
        {
            editor.CaretPosition = landing.ContentStart;
            editor.Focus();
        }
    }

    private static List<Paragraph>? Written(Paragraph here)
    {
        if (!IsPiped(here))
        {
            return null;
        }

        List<Paragraph> rows = [here];

        for (Block? b = here.PreviousBlock; b is Paragraph p && IsPiped(p); b = b.PreviousBlock)
        {
            rows.Insert(0, p);
        }

        for (Block? b = here.NextBlock; b is Paragraph p && IsPiped(p); b = b.NextBlock)
        {
            rows.Add(p);
        }

        return rows;
    }

    private static bool IsPiped(Paragraph row) => Doc.LineOf(row).TrimStart().StartsWith('|');

    private static string[] Cells(string line)
    {
        string inner = line.Trim().Trim('|');

        return inner.Length == 0 ? [string.Empty] : [.. inner.Split('|').Select(cell => cell.Trim())];
    }

    private static bool IsRuler(string[] cells) =>
        cells.Length > 0 && cells.All(cell => cell.Length > 0 && cell.All(c => c is '-' or ':'));
}
