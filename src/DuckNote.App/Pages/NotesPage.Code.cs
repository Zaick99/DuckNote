using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using DuckNote.App.Editor;
using DuckNote.Notes.Code;

namespace DuckNote.App.Pages;

/// <summary>
/// I blocchi di codice del foglio aperto e le loro barre (<see cref="CodeBar"/>): ogni blocco ne
/// ha una, posata nello spazio che il blocco lascia libero in cima. La barra chiede, la pagina fa:
/// chiudere e aprire, copiare, eliminare, dare il nome e la lingua dei colori. Sono modifiche del
/// documento come le altre: si salvano, e Ctrl+Z le toglie.
/// <para>
/// Un blocco chiuso tiene il suo codice (si salva, si copia, si cerca) ma il cursore non ci entra:
/// arrivandoci con le frecce passa oltre, e la ricerca che ci trova una parola lo apre. Copiando
/// testo che contiene blocchi, gli appunti portano anche nome e lingua (per DuckNote) e il codice
/// dei blocchi chiusi scritto normale (per gli altri programmi).
/// </para>
/// </summary>
public partial class NotesPage
{
    private readonly Dictionary<Paragraph, CodeBar> _bars = [];
    private bool _barsPending;

    private void WireCode()
    {
        CodeLayer.PreviewMouseWheel += OnCodeWheel;
        Editor.SizeChanged += (_, _) =>
        {
            StopRoll();
            SyncBarsLater();
        };
        Editor.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, _) => MoveBars()));
        DataObject.AddCopyingHandler(Editor, OnCopying);
    }

    // ------------------------------------------------------------------ le barre

    /// <summary>Le barre si rifanno appena il testo e' impaginato (piu' richieste diventano una).</summary>
    private void SyncBarsLater()
    {
        if (_barsPending)
        {
            return;
        }

        _barsPending = true;
        Dispatcher.BeginInvoke(() =>
        {
            _barsPending = false;
            SyncBars();
        }, DispatcherPriority.Loaded);
    }

    /// <summary>Una barra per blocco del foglio aperto, con quel che il blocco e' adesso.</summary>
    private void SyncBars()
    {
        FlowDocument? document = _sheet?.Document;
        Paragraph[] blocks = document is not null && ReferenceEquals(Editor.Document, document) ? CodeBlocks.In(document) : [];
        HashSet<Paragraph> alive = [.. blocks];

        foreach (Paragraph gone in _bars.Keys.Where(block => !alive.Contains(block)).ToList())
        {
            CodeLayer.Children.Remove(_bars[gone]);
            _bars.Remove(gone);
        }

        bool readOnly = Editor.IsReadOnly;

        foreach (Paragraph block in blocks)
        {
            if (!_bars.TryGetValue(block, out CodeBar? bar))
            {
                bar = NewBar(block);
            }

            bar.Show(CodeBlocks.HeadOf(block), CodeBlocks.FactsOf(block), readOnly);
        }

        MoveBars();
    }

    private CodeBar NewBar(Paragraph block)
    {
        CodeBar bar = new(block);
        bar.FoldWanted += OnFoldCode;
        bar.CopyWanted += OnCopyCode;
        bar.DropWanted += OnDropCode;
        bar.Renamed += OnRenameCode;
        bar.Relanguaged += OnRelanguageCode;
        bar.LeaveWanted += OnLeaveBar;
        _bars[block] = bar;
        CodeLayer.Children.Add(bar);

        return bar;
    }

    /// <summary>Ogni barra sopra al suo blocco, dov'e' adesso sullo schermo; quelle lontane dalla vista non si disegnano.</summary>
    private void MoveBars()
    {
        if (_bars.Count == 0)
        {
            return;
        }

        double zoom = ZoomScale;
        double? column = ColumnRight();

        foreach (CodeBar bar in _bars.Values)
        {
            Move(bar, zoom, column);
        }
    }

    private void Move(CodeBar bar, double zoom, double? column)
    {
        Paragraph block = bar.Block;
        Rect first = block.Parent is null || column is null ? Rect.Empty : block.ContentStart.GetCharacterRect(LogicalDirection.Forward);

        if (first.IsEmpty || !double.IsFinite(first.Left) || !double.IsFinite(first.Top))
        {
            Hide(bar);
            return;
        }

        // in punti dell'editor (prima dello zoom): il bordo sinistro e quello alto del blocco
        double left = first.Left - block.Padding.Left - block.TextIndent;
        double top = first.Top - block.Padding.Top + CodeBlocks.BarTop;
        double right = RightEdge(block, column!.Value);
        Point corner = Editor.TranslatePoint(new Point(left, top), CodeLayer);

        // lontana dalla vista non serve disegnarla (ma chi ci sta scrivendo il nome la tiene)
        double tall = CodeBar.Tall * zoom;

        if (!bar.IsEditing && (corner.Y + tall < -tall || corner.Y > CodeLayer.ActualHeight + tall))
        {
            Hide(bar);
            return;
        }

        if (bar.LayoutTransform is not ScaleTransform { ScaleX: var now } || Math.Abs(now - zoom) > 0.0001)
        {
            bar.LayoutTransform = new ScaleTransform(zoom, zoom);
        }

        bar.Width = Math.Max(140, right - left);
        Canvas.SetLeft(bar, Math.Round(corner.X));
        Canvas.SetTop(bar, Math.Round(corner.Y));
        bar.Visibility = Visibility.Visible;
    }

    private static void Hide(CodeBar bar)
    {
        if (!bar.IsEditing)
        {
            bar.Visibility = Visibility.Collapsed;
        }
    }

    /// <summary>Il bordo destro del testo del foglio, in punti dell'editor.</summary>
    private double? ColumnRight()
    {
        if (Scroller is not { ViewportWidth: > 0 } view || !view.IsDescendantOf(Editor))
        {
            return null;
        }

        Point origin = view.TranslatePoint(new Point(0, 0), Editor);
        return origin.X + view.ViewportWidth - Editor.Document.PagePadding.Right;
    }

    /// <summary>
    /// Il bordo destro del blocco. In una cella e' dove comincia la cella accanto (o il bordo
    /// della tabella, per l'ultima); fuori dalle tabelle e' il bordo del testo.
    /// </summary>
    private static double RightEdge(Paragraph block, double column)
    {
        if (block.Parent is not TableCell { Parent: TableRow row } cell)
        {
            return column - block.Margin.Right;
        }

        double inside = cell.BorderThickness.Right + cell.Padding.Right + block.Margin.Right;
        int at = row.Cells.IndexOf(cell);

        if (at >= 0 && at + 1 < row.Cells.Count && row.Cells[at + 1] is { Blocks.FirstBlock: Paragraph next } other)
        {
            Rect start = next.ContentStart.GetCharacterRect(LogicalDirection.Forward);

            if (!start.IsEmpty && double.IsFinite(start.Left))
            {
                double outer = start.Left - next.TextIndent - next.Padding.Left - next.BorderThickness.Left - next.Margin.Left
                    - other.Padding.Left - other.BorderThickness.Left;
                return outer - inside;
            }
        }

        Table? table = row.Parent is TableRowGroup { Parent: Table owner } ? owner : null;
        return column - (table is null ? 0 : table.Margin.Right + table.BorderThickness.Right + table.Padding.Right + table.CellSpacing) - inside;
    }

    /// <summary>Sopra a una barra la rotellina scorre il foglio (o, con Ctrl, ingrandisce): non si ferma sulla barra.</summary>
    private void OnCodeWheel(object sender, MouseWheelEventArgs e)
    {
        // l'elenco delle lingue aperto (un'altra finestra) scorre per conto suo
        if (e.OriginalSource is DependencyObject source
            && !ReferenceEquals(PresentationSource.FromDependencyObject(source), PresentationSource.FromVisual(CodeLayer)))
        {
            return;
        }

        OnHeaderWheel(sender, e);
    }

    // ------------------------------------------------------------------ quel che chiede la barra

    /// <summary>Il blocco e' ancora nel foglio aperto, e lo si puo' cambiare.</summary>
    private bool Changeable(Paragraph block) =>
        !Editor.IsReadOnly && block.Parent is not null && block.ContentStart.IsInSameDocument(Editor.Document.ContentStart);

    private void OnFoldCode(CodeBar bar)
    {
        Paragraph block = bar.Block;

        if (!Changeable(block))
        {
            return;
        }

        bool folding = !CodeBlocks.IsFolded(block);
        Roll(bar, folding, () => Fold(block, folding));
    }

    private void Fold(Paragraph block, bool folding)
    {
        TextPointer? land = null;

        _commands.Change(() =>
        {
            CodeBlocks.Fold(block, folding);

            if (!folding)
            {
                // aperto con un clic: il cursore all'inizio del codice, che resta in vista sotto la barra
                land = block.ContentStart;
            }
            else if (Touches(block, Editor.Selection.Start, Editor.Selection.End, edges: true))
            {
                // il cursore era nel codice: va sulla riga sotto (se non c'e', se ne fa una)
                land = After(block, make: true);
            }
        });

        if (land is not null)
        {
            Steer(() => Editor.Selection.Select(land, land));
        }

        // i colori della lingua: un blocco chiuso non ne ha, uno aperto li riprende subito
        _watcher.Paint(block);
        _ws.Touch();
        SyncBarsLater();
        Editor.Focus();
    }

    private void OnCopyCode(CodeBar bar)
    {
        Paragraph block = bar.Block;

        if (block.Parent is null)
        {
            return;
        }

        string text = CodeBlocks.Text(block);

        if (!Copy(text.Replace("\n", "\r\n", StringComparison.Ordinal)))
        {
            return;
        }

        bar.Copied();
        string label = CodeBlocks.Label(CodeBlocks.HeadOf(block), CodeBlocks.FactsOf(block).Guessed);
        int count = text.Split('\n').Length;
        string lines = text.Length == 0 ? L.T("vuoto") : CodeBlocks.Lines(count);
        _ws.Say(label == L.T("Codice") ? L.F($"Codice copiato ({lines}).") : L.F($"Codice copiato: {label} ({lines})."));
    }

    private void OnDropCode(CodeBar bar)
    {
        if (Changeable(bar.Block))
        {
            DropBlock(bar.Block, L.T("Il blocco di codice è stato eliminato. Ctrl+Z lo rimette."));
            Editor.Focus();
        }
    }

    private void OnRenameCode(CodeBar bar, string name)
    {
        Paragraph block = bar.Block;

        if (!Changeable(block) || CodeBlocks.HeadOf(block) is not { } head || head.Name == name)
        {
            return;
        }

        _commands.Change(() => CodeBlocks.SetHead(block, head with { Name = name }));
        _ws.Touch();
        SyncBarsLater();
    }

    private void OnRelanguageCode(CodeBar bar, string language)
    {
        Paragraph block = bar.Block;

        if (!Changeable(block) || CodeBlocks.HeadOf(block) is not { } head || head.Language == language)
        {
            return;
        }

        _commands.Change(() => CodeBlocks.SetHead(block, head with { Language = language }));
        _watcher.Paint(block);
        _ws.Touch();
        SyncBarsLater();
        Editor.Focus();
    }

    /// <summary>Invio, Esc o freccia giu' nel nome: si torna al codice, o sotto al blocco se e' chiuso.</summary>
    private void OnLeaveBar(CodeBar bar)
    {
        Paragraph block = bar.Block;
        Editor.Focus();

        if (block.Parent is null || Editor.IsReadOnly)
        {
            return;
        }

        TextPointer? land = CodeBlocks.IsFolded(block) ? After(block, make: false) ?? MakeRowAfter(block) : block.ContentStart;

        if (land is not null)
        {
            Steer(() => Editor.Selection.Select(land, land));
        }
    }

    /// <summary>
    /// Toglie un blocco (tabella, codice, separazione, citazione) con un passo di Annulla e lo dice.
    /// Dove resta vuoto (il foglio, una cella) rimette una riga per scrivere.
    /// </summary>
    private void DropBlock(Block target, string done)
    {
        if (Doc.Siblings(target) is not { } where)
        {
            return;
        }

        _commands.Change(() =>
        {
            Block? near = target.NextBlock ?? target.PreviousBlock;
            where.Remove(target);

            if (where.Count == 0)
            {
                Paragraph row = Doc.Row();
                where.Add(row);
                near = row;
            }

            Editor.CaretPosition = (near is { Parent: not null } ? near : Editor.Document.Blocks.FirstBlock).ContentStart;
        });

        _ws.Touch();
        _ws.Say(done);
        SyncBarsLater();

        // il blocco dopo poteva essere un codice chiuso: il cursore non ci resta
        Steer(KeepOutOfFolds);
    }

    // ------------------------------------------------------------------ il cursore e i blocchi chiusi

    private TextPointer? _seenStart;
    private TextPointer? _seenEnd;

    /// <summary>Fa una correzione del cursore senza che la correzione ne chiami un'altra.</summary>
    private void Steer(Action move)
    {
        bool was = _steering;
        _steering = true;

        try
        {
            move();
        }
        finally
        {
            _steering = was;
        }
    }

    /// <summary>
    /// Il cursore non entra in un blocco chiuso: si scrive solo nel codice che si vede. Se ci
    /// finisce (frecce, un clic sul bordo, Annulla) passa oltre, dalla parte verso cui andava; una
    /// selezione che ci arriva lo prende tutto. Se oltre non c'e' niente, il blocco si apre.
    /// </summary>
    private void KeepOutOfFolds()
    {
        TextSelection selection = Editor.Selection;
        TextPointer start = selection.Start;
        TextPointer end = selection.End;
        bool known = _seenStart is not null && _seenEnd is not null && _seenStart.IsInSameDocument(start);
        TextPointer? oldStart = known ? _seenStart : null;
        TextPointer? oldEnd = known ? _seenEnd : null;
        _seenStart = start;
        _seenEnd = end;

        Paragraph? startIn = FoldedAt(start);
        Paragraph? endIn = FoldedAt(end);

        if (startIn is null && endIn is null)
        {
            return;
        }

        if (selection.IsEmpty)
        {
            bool forward = oldStart is null || start.CompareTo(oldStart) >= 0;
            TextPointer? target = forward ? Out(startIn!, true) ?? Out(startIn!, false) : Out(startIn!, false) ?? Out(startIn!, true);

            if (target is null)
            {
                Paragraph lonely = startIn!;
                Dispatcher.BeginInvoke(() => Unfold(lonely), DispatcherPriority.Input);
                return;
            }

            selection.Select(target, target);
        }
        else
        {
            TextPointer from = startIn is null ? start : Out(startIn, false) ?? startIn.ContentStart;
            TextPointer to = endIn is null ? end : Out(endIn, true) ?? endIn.ContentEnd;

            if (from.CompareTo(start) == 0 && to.CompareTo(end) == 0)
            {
                return;
            }

            // la selezione cresce dalla parte che si muoveva: l'altra resta l'ancora
            bool backward = oldEnd is not null && oldStart is not null && end.CompareTo(oldEnd) == 0 && start.CompareTo(oldStart) != 0;

            if (backward)
            {
                selection.Select(to, from);
            }
            else
            {
                selection.Select(from, to);
            }
        }

        _seenStart = selection.Start;
        _seenEnd = selection.End;
    }

    /// <summary>
    /// Il blocco chiuso appena prima del cursore (a inizio riga, <paramref name="before"/>) o
    /// appena dopo (in fondo alla riga): quello in cui Backspace o Canc fonderebbero la riga.
    /// </summary>
    private Paragraph? FoldedNeighbour(bool before)
    {
        if (!Editor.Selection.IsEmpty || Editor.CaretPosition is not { Paragraph: { } row } caret)
        {
            return null;
        }

        if (before)
        {
            return Doc.OffsetOf(row, caret) == 0 ? FoldedAt(row.ElementStart.GetNextInsertionPosition(LogicalDirection.Backward)) : null;
        }

        return new TextRange(caret, row.ContentEnd).Text.Length == 0
            ? FoldedAt(row.ElementEnd.GetNextInsertionPosition(LogicalDirection.Forward))
            : null;
    }

    /// <summary>Il nome che si stava scrivendo in una barra va nel suo blocco: prima di cambiare foglio.</summary>
    private void CommitBars()
    {
        foreach (CodeBar bar in _bars.Values)
        {
            bar.Commit();
        }
    }

    private static Paragraph? FoldedAt(TextPointer? point) =>
        point?.Paragraph is { } row && CodeBlocks.IsFolded(row) ? row : null;

    /// <summary>Il primo posto per il cursore fuori dal blocco, avanti o indietro, saltando altri blocchi chiusi.</summary>
    private static TextPointer? Out(Paragraph block, bool forward)
    {
        TextPointer? at = forward
            ? block.ElementEnd.GetNextInsertionPosition(LogicalDirection.Forward)
            : block.ElementStart.GetNextInsertionPosition(LogicalDirection.Backward);

        for (int guard = 0; at is not null && guard < 10000; guard++)
        {
            if (FoldedAt(at) is not { } other)
            {
                return at;
            }

            at = forward
                ? other.ElementEnd.GetNextInsertionPosition(LogicalDirection.Forward)
                : other.ElementStart.GetNextInsertionPosition(LogicalDirection.Backward);
        }

        return null;
    }

    /// <summary>Il posto sotto al blocco; con <paramref name="make"/>, se non c'e', una riga nuova (dentro un blocco di modifica).</summary>
    private static TextPointer? After(Paragraph block, bool make)
    {
        if (Out(block, true) is { } next)
        {
            return next;
        }

        if (!make || Doc.Siblings(block) is not { } where)
        {
            return null;
        }

        Paragraph row = Doc.Row();
        where.InsertAfter(block, row);
        return row.ContentStart;
    }

    private TextPointer? MakeRowAfter(Paragraph block)
    {
        TextPointer? land = null;
        _commands.Change(() => land = After(block, make: true));
        return land;
    }

    /// <summary>Apre un blocco chiuso: dalla ricerca che ci trova una parola, o quando il cursore non ha altro posto.</summary>
    private void Unfold(Paragraph block)
    {
        if (!CodeBlocks.IsFolded(block) || !Changeable(block))
        {
            return;
        }

        _commands.Change(() => CodeBlocks.Fold(block, false));
        _watcher.Paint(block);
        _ws.Touch();
        SyncBarsLater();
    }

    /// <summary>Il tratto da <paramref name="start"/> a <paramref name="end"/> tocca il blocco (con i bordi, se si chiede).</summary>
    private static bool Touches(Paragraph block, TextPointer start, TextPointer end, bool edges) =>
        edges
            ? block.ContentEnd.CompareTo(start) >= 0 && block.ContentStart.CompareTo(end) <= 0
            : block.ContentEnd.CompareTo(start) > 0 && block.ContentStart.CompareTo(end) < 0;

    // ------------------------------------------------------------------ copiare testo con dei blocchi

    /// <summary>
    /// Il testo copiato (o trascinato) con dentro dei blocchi di codice: nel formato di DuckNote i
    /// blocchi portano nome e lingua (incollati, li ritrovano), e quelli chiusi sono scritti normali,
    /// come nel file; nell'RTF per gli altri programmi il codice chiuso non e' minuscolo e invisibile.
    /// </summary>
    private void OnCopying(object sender, DataObjectCopyingEventArgs e)
    {
        TextSelection selection = Editor.Selection;

        if (selection.IsEmpty || e.DataObject.GetData(DataFormats.Xaml) is not string xaml || xaml.Length == 0)
        {
            return;
        }

        Paragraph[] blocks = [.. CodeBlocks.In(Editor.Document).Where(block => Touches(block, selection.Start, selection.End, edges: false))];

        if (blocks.Length == 0)
        {
            return;
        }

        // un blocco preso a meta' non porta il nome: e' un pezzo di codice, non lo script
        CodeHead[] heads = [.. blocks.Select(block => block.ContentStart.CompareTo(selection.Start) >= 0 ? CodeBlocks.HeadOf(block) : CodeHead.Plain)];
        byte[] written = Encoding.UTF8.GetBytes(xaml);

        try
        {
            e.DataObject.SetData(DataFormats.Xaml, Encoding.UTF8.GetString(CodeXaml.Wrap(written, heads)));

            if (Rtf(CodeXaml.Wrap(written, null)) is { Length: > 0 } rtf)
            {
                e.DataObject.SetData(DataFormats.Rtf, rtf);
            }
        }
        catch (Exception problem) when (problem is ArgumentException or InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            // gli appunti tengono quello che WPF ci aveva gia' messo
        }
    }

    /// <summary>L'RTF di un pezzo di documento scritto in XAML (come lo copia l'editor), o null.</summary>
    private static string? Rtf(byte[] xaml)
    {
        try
        {
            FlowDocument scratch = new();
            TextRange all = new(scratch.ContentStart, scratch.ContentEnd);

            using (MemoryStream input = new(xaml))
            {
                all.Load(input, DataFormats.Xaml);
            }

            using MemoryStream output = new();
            all.Save(output, DataFormats.Rtf);

            return Encoding.Latin1.GetString(output.ToArray());
        }
        catch (Exception problem) when (problem is ArgumentException or InvalidOperationException or XamlParseException or IOException
            or System.Xml.XmlException or NotSupportedException or FormatException)
        {
            return null;
        }
    }
}
