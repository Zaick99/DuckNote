using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;
using DuckNote.App.Editor;
using DuckNote.App.Theme;
using DuckNote.Notes.Hosts;
using DuckNote.Notes.Links;
using DuckNote.Notes.Notebook;
using Microsoft.Win32;

namespace DuckNote.App.Pages;

public partial class NotesPage
{
    private static readonly string PictureFilter = L.T("Immagini|*.png;*.jpg;*.jpeg;*.gif;*.bmp;*.webp|Tutti i file|*.*");

    private double _veil = 0.4;
    private string? _hostInSight;

    private void WireEditor()
    {
        _veil = Editor.SelectionOpacity;

        // La selezione resta visibile anche quando il fuoco e' altrove (la casella di ricerca):
        // e' cosi' che si vede la parola trovata. Il grigio di sistema sul foglio non si
        // distingue: si usa l'accento, lo stesso pennello vivo del tema.
        Editor.Resources[SystemColors.InactiveSelectionHighlightBrushKey] = FindResource("Accent");

        Editor.TextChanged += OnTextChanged;
        Editor.PreviewKeyDown += OnEditorKey;
        Editor.PreviewKeyDown += (_, _) => _placed = true;
        Editor.PreviewMouseDown += (_, _) => { _placed = true; _picked = false; };
        Editor.PreviewTextInput += (_, _) => _picked = false;
        Editor.PreviewMouseLeftButtonDown += OnEditorClick;
        Editor.PreviewMouseWheel += OnEditorWheel;
        Editor.PreviewTextInput += (_, _) => SketchPad.Leave();
        Editor.SelectionChanged += (_, _) =>
        {
            OnCaretMoved();
            MarkChosenInsets();
        };
        Editor.ContextMenuOpening += (_, _) => DressMenu();
        Editor.AddHandler(Hyperlink.RequestNavigateEvent, new RequestNavigateEventHandler(OnNavigate));
        DataObject.AddPastingHandler(Editor, OnPaste);

        _settle.Interval = TimeSpan.FromMilliseconds(Math.Clamp(_ws.Settings.HostDebounceMs, 500, 30000));
    }

    /// <summary>La prima volta che Invio chiude un elenco o un blocco di codice: come si continua, e dove si cambia.</summary>
    private void ExplainEnter()
    {
        if (_ws.Settings.EnterExplained || _ws.Settings.EnterContinues)
        {
            return;
        }

        _ws.Settings.EnterExplained = true;
        _ws.Settings.Save();
        _ws.Say(L.F($"Invio finisce l'elenco o il codice, {L.T("Maiusc+Invio")} lo continua. Si sceglie in Impostazioni › Scrittura."));
    }

    // ------------------------------------------------------------------ cronologia di Annulla

    /// <summary>
    /// Lo specchio della cronologia dell'editor: per ogni passo, se l'ha fatto chi scrive o la
    /// pittura degli indirizzi. Annulla e Ripeti saltano i passi di pittura, cosi' un Ctrl+Z
    /// toglie quello che si e' scritto e non "il colore dell'indirizzo".
    /// </summary>
    private readonly List<bool> _undoPaint = [];
    private readonly List<bool> _redoPaint = [];
    private bool _undoing;

    private void TrackUndo(UndoAction action)
    {
        switch (action)
        {
            case UndoAction.Create:
                _undoPaint.Add(_watcher.IsPainting);
                _redoPaint.Clear();

                if (_undoPaint.Count > 2000)
                {
                    _undoPaint.RemoveRange(0, 1000);
                }

                break;

            case UndoAction.Undo when _undoPaint.Count > 0:
                _redoPaint.Add(_undoPaint[^1]);
                _undoPaint.RemoveAt(_undoPaint.Count - 1);
                break;

            case UndoAction.Redo when _redoPaint.Count > 0:
                _undoPaint.Add(_redoPaint[^1]);
                _redoPaint.RemoveAt(_redoPaint.Count - 1);
                break;

            case UndoAction.Clear:
                _undoPaint.Clear();
                _redoPaint.Clear();
                break;
        }
    }

    /// <summary>Annulla l'ultima cosa fatta da chi scrive, con la pittura che le stava sopra.</summary>
    private void UndoStep()
    {
        // nel disegno su cui si sta lavorando, Annulla toglie il suo ultimo tratto
        if (SketchPad.Active is { } pad)
        {
            pad.Undo();
            return;
        }

        Typing.Flush(Editor);
        _undoing = true;

        try
        {
            while (Editor.CanUndo && _undoPaint.Count > 0 && _undoPaint[^1])
            {
                Editor.Undo();
            }

            Editor.Undo();
        }
        finally
        {
            _undoing = false;
        }

        if (!Editor.IsReadOnly)
        {
            Steer(KeepOutOfFolds);
        }
    }

    /// <summary>Ripete l'ultima cosa annullata, e la pittura che la seguiva.</summary>
    private void RedoStep()
    {
        if (SketchPad.Active is { } pad)
        {
            pad.Redo();
            return;
        }

        Typing.Flush(Editor);
        _undoing = true;

        try
        {
            Editor.Redo();

            while (Editor.CanRedo && _redoPaint.Count > 0 && _redoPaint[^1])
            {
                Editor.Redo();
            }
        }
        finally
        {
            _undoing = false;
        }

        if (!Editor.IsReadOnly)
        {
            Steer(KeepOutOfFolds);
        }
    }

    // ------------------------------------------------------------------ testo che cambia

    private Paragraph? _caretRow;

    /// <summary>Al prossimo giro di pittura le righe si considerano finite (dopo un incolla).</summary>
    private bool _settleNext;

    private void OnTextChanged(object sender, TextChangedEventArgs e)
    {
        // le modifiche fuori cronologia (Unrecorded) non ci sono per l'editor: neanche per lo specchio
        if (ReferenceEquals(Editor.Document, _sheet?.Document) && !Unrecorded.Active)
        {
            TrackUndo(e.UndoAction);
        }

        if (_swapping || _watcher.IsPainting || _ws.IsSaving)
        {
            return;
        }

        // il testo e' cambiato: il riquadro della parola trovata non e' piu' al suo posto
        if (_found is not null)
        {
            Unmark();
        }

        _ws.Touch();
        _ws.Activity();

        if (Window.GetWindow(this) is MainWindow shell)
        {
            shell.RestDucks();
        }

        // Si segnano da dipingere le righe toccate da questa modifica: scritte, incollate,
        // spezzate. Annulla e Ripeti rimettono il documento com'era, pittura compresa: li' non
        // si ridipinge, o il nuovo passo cancellerebbe quello che si puo' ancora ripetere.
        if (!_undoing && e.UndoAction is not (UndoAction.Undo or UndoAction.Redo))
        {
            TextPointer start = Editor.Document.ContentStart;

            foreach (TextChange change in e.Changes)
            {
                _watcher.Touch(start.GetPositionAtOffset(change.Offset), start.GetPositionAtOffset(change.Offset + change.AddedLength));
            }
        }

        _format.Stop();
        _format.Start();
        _settle.Stop();
        _settle.Start();
        SyncBarsLater();
    }

    /// <summary>
    /// Il cursore ha cambiato riga: quella lasciata e' finita, il suo ultimo indirizzo non e'
    /// piu' "una parola che si sta scrivendo" e si colora subito.
    /// </summary>
    private bool _steering;

    private void OnCaretMoved()
    {
        // il cursore non entra nel segno di una voce d'elenco (vedi TextCommands.KeepOutOfMark)
        if (!_steering && !_swapping && !_undoing && !_watcher.IsPainting && !_watcher.Suspended && !Editor.IsReadOnly)
        {
            _steering = true;

            try
            {
                _commands.KeepOutOfMark();
                KeepOutOfFolds();
            }
            finally
            {
                _steering = false;
            }
        }

        AirLater();

        Paragraph? now = _watcher.CaretRow;

        if (ReferenceEquals(now, _caretRow))
        {
            return;
        }

        Paragraph? left = _caretRow;
        _caretRow = now;

        if (left?.Parent is null || _swapping || _undoing || Editor.IsReadOnly)
        {
            return;
        }

        _watcher.Touch(left);
        _format.Stop();
        _format.Start();
    }

    /// <summary>La pagina scelta nella barra laterale, finche' nessuno tocca il testo.</summary>
    private bool _picked;

    /// <summary>
    /// La pagina e' stata appena scelta nella barra laterale e nessuno ha ancora toccato il testo:
    /// Canc elimina lei (chiedendo), non la prima lettera, che sparirebbe senza che si noti.
    /// </summary>
    private bool DropsPicked(Key key, ModifierKeys mods)
    {
        if (key is Key.F2 or Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin or Key.CapsLock)
        {
            return false;
        }

        bool picked = _picked && !Editor.IsReadOnly;
        _picked = false;
        return picked && key == Key.Delete && mods == ModifierKeys.None;
    }

    private void OnEditorKey(object sender, KeyEventArgs e)
    {
        ModifierKeys mods = Keyboard.Modifiers;
        Key pressed = e.Key == Key.System ? e.SystemKey : e.Key;

        // dopo un disegno, un tasto che non e' Annulla o Ripeti riporta al testo
        if (SketchPad.Active is not null && !(mods.HasFlag(ModifierKeys.Control) && pressed is Key.Z or Key.Y)
            && pressed is not (Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin))
        {
            SketchPad.Leave();
        }

        // Invio, Spazio e le scorciatoie lavorano sul documento: prima ci devono essere dentro
        // tutte le lettere gia' battute (vedi Typing), o l'a capo arriva a meta' parola
        if (e.Key is Key.Return or Key.Space or Key.Tab or Key.Back or Key.Delete or Key.Left or Key.Home
            || mods.HasFlag(ModifierKeys.Control) || mods.HasFlag(ModifierKeys.Alt))
        {
            Typing.Flush(Editor);
        }

        // la pagina e' appena stata scelta a sinistra: Canc e' per lei, non per la sua prima lettera
        if (DropsPicked(pressed, mods))
        {
            e.Handled = true;
            OnDropPage(sender, e);
            return;
        }

        // F2: il nome della pagina, scelto tutto, pronto da riscrivere
        if (e.Key == Key.F2 && mods == ModifierKeys.None && !TitleBox.IsReadOnly)
        {
            TitleBox.Focus();
            TitleBox.SelectAll();
            e.Handled = true;
            return;
        }

        if (RunShortcut(e) || AutoFormat(e) || Foreign(e.Key, mods))
        {
            e.Handled = true;
            return;
        }

        // Accanto a un blocco di codice chiuso, Backspace a inizio riga e Canc in fondo alla riga
        // lo aprono: fondere la riga col blocco la nasconderebbe dentro il codice (o rovescerebbe
        // il codice nella riga). Il tasto dopo, con il blocco aperto, fa quello di sempre.
        if (e.Key is Key.Back or Key.Delete && (mods == ModifierKeys.None || mods == ModifierKeys.Control)
            && !Editor.IsReadOnly && FoldedNeighbour(e.Key == Key.Back) is { } folded)
        {
            Unfold(folded);
            e.Handled = true;
            return;
        }

        // I bordi delle righe con un formato: vedi TextCommands (Backspace, DeleteForward, Left).
        if (e.Key == Key.Back && (mods == ModifierKeys.None || mods == ModifierKeys.Control) && _commands.Backspace())
        {
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Delete && mods == ModifierKeys.None)
        {
            _commands.DeleteForward();
        }

        if (e.Key == Key.Left && (mods & ~(ModifierKeys.Shift | ModifierKeys.Control)) == ModifierKeys.None
            && _commands.Left(extend: mods.HasFlag(ModifierKeys.Shift)))
        {
            e.Handled = true;
            return;
        }

        // Invio: riga nuova senza alcuna formattazione. Maiusc+Invio: riga nuova che la mantiene.
        if (e.Key == Key.Return && mods == ModifierKeys.None)
        {
            if (_commands.RuleFromDashes() || (_ws.Settings.EnterContinues && _commands.CarryOn()))
            {
                e.Handled = true;
                return;
            }

            bool ends = _commands.EndsByEnter();
            e.Handled = _commands.PlainEnter();

            if (ends && e.Handled)
            {
                ExplainEnter();
            }

            return;
        }

        // Tab nella tabella passa di cella in cella; fuori mette un rientro (AcceptsTab)
        if (e.Key == Key.Tab && mods is ModifierKeys.None or ModifierKeys.Shift && !Editor.IsReadOnly && _tables.Hop(forward: mods == ModifierKeys.None))
        {
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Return && mods == ModifierKeys.Shift)
        {
            e.Handled = _commands.KeepEnter();
            return;
        }

        if (mods == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.V)
        {
            PastePlain();
            e.Handled = true;
            return;
        }

        if (mods == ModifierKeys.Control && (e.Key == Key.OemPlus || e.Key == Key.Add))
        {
            Zoom(_ws.Settings.EditorZoom + 10);
            e.Handled = true;
            return;
        }

        if (mods == ModifierKeys.Control && (e.Key == Key.OemMinus || e.Key == Key.Subtract))
        {
            Zoom(_ws.Settings.EditorZoom - 10);
            e.Handled = true;
            return;
        }

        if (mods == ModifierKeys.Control && (e.Key == Key.D0 || e.Key == Key.NumPad0))
        {
            Zoom(100);
            e.Handled = true;
        }
    }

    /// <summary>
    /// Le scorciatoie che il RichTextBox ha di suo per formati che DuckNote non usa: apici e
    /// pedici, corpo del carattere, allineamenti, rientri, interlinea, e il tasto Ins che passa
    /// a sovrascrivere. Lasciate fare, mettono nel testo cose che la barra non sa mostrare ne'
    /// togliere, e la formattazione "si blocca". Qui diventano il comando di DuckNote che piu'
    /// somiglia, oppure non fanno niente. Torna true se il tasto e' stato consumato.
    /// </summary>
    private bool Foreign(Key key, ModifierKeys mods)
    {
        const ModifierKeys CtrlShift = ModifierKeys.Control | ModifierKeys.Shift;

        switch (key)
        {
            // Ctrl e "+" sulle tastiere dove il + sta con Maiusc: ingrandisce, come nei browser
            case Key.OemPlus or Key.Add when mods == CtrlShift:
                Zoom(_ws.Settings.EditorZoom + 10);
                return true;

            // come in Word: Ctrl+Maiusc+L elenco puntato, Ctrl+Maiusc+N testo normale
            case Key.L when mods == CtrlShift:
                if (!Editor.IsReadOnly)
                {
                    _commands.SetLook(Look.Bullet);
                    RefreshTools();
                }

                return true;

            case Key.N when mods == CtrlShift:
                if (!Editor.IsReadOnly)
                {
                    _commands.Plain();
                    RefreshTools();
                }

                return true;

            // sovrascrittura
            case Key.Insert when mods == ModifierKeys.None:
            // allineamento a destra e giustificato, rientro, interlinea
            case Key.R or Key.J or Key.T or Key.D1 or Key.D2 or Key.D5 when mods == ModifierKeys.Control:
            case Key.T when mods == CtrlShift:
            // corpo del carattere
            case Key.OemOpenBrackets or Key.OemCloseBrackets when mods == ModifierKeys.Control:
                return true;

            default:
                return false;
        }
    }

    /// <summary>Un clic sul quadratino di una spunta la segna fatta (o la riapre).</summary>
    private void OnEditorClick(object sender, MouseButtonEventArgs e)
    {
        // un clic nel testo (non in un disegno): Annulla e Ripeti tornano alla nota
        if (SketchPad.Owning(e.OriginalSource as DependencyObject) is null)
        {
            SketchPad.Leave();
        }

        if (EndOfNote(e))
        {
            return;
        }

        if (Editor.GetPositionFromPoint(e.GetPosition(Editor), snapToText: true) is not { Paragraph: { } row } point
            || !Looks.Is(row, Look.Todo) || !Looks.OnMark(row, point))
        {
            return;
        }

        bool done = !Looks.IsDone(row);
        _commands.Change(() => Styler.Check(row, done));
        _ws.Touch();
        e.Handled = true;

        if (done)
        {
            Tick(row);
        }
    }

    /// <summary>
    /// Lo scatto di una spunta appena messa: un cerchio verde che si allarga e svanisce sopra la
    /// casella, in uno strato che non prende i clic. Il documento non si tocca (ne' Annulla, ne'
    /// i colori del tema, ne' il file); con «riduci movimento» niente.
    /// </summary>
    private void Tick(Paragraph row)
    {
        if (Motion.Still)
        {
            return;
        }

        Rect mark = row.ContentStart.GetCharacterRect(LogicalDirection.Forward);

        if (mark.IsEmpty || double.IsInfinity(mark.Top))
        {
            return;
        }

        Point at = Editor.TranslatePoint(new Point(mark.Left + 6, mark.Top + mark.Height / 2), FindLayer);
        System.Windows.Shapes.Ellipse ring = new() { Width = 18, Height = 18, StrokeThickness = 2, IsHitTestVisible = false, RenderTransformOrigin = new Point(0.5, 0.5) };
        ring.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "Green");
        ScaleTransform scale = new(0.4, 0.4);
        ring.RenderTransform = scale;
        Canvas.SetLeft(ring, at.X - 9);
        Canvas.SetTop(ring, at.Y - 9);
        FindLayer.Children.Add(ring);

        Duration time = new(TimeSpan.FromMilliseconds(420));
        IEasingFunction ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        DoubleAnimation grow = new(0.4, 1.7, time) { EasingFunction = ease };
        DoubleAnimation fade = new(0.9, 0, time) { EasingFunction = ease };
        fade.Completed += (_, _) => FindLayer.Children.Remove(ring);
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
        ring.BeginAnimation(OpacityProperty, fade);
    }

    /// <summary>
    /// Un clic nello spazio vuoto sotto l'ultima riga porta il cursore in fondo alla nota, come su
    /// un foglio di carta (WPF lo metterebbe sull'ultima riga alla stessa altezza orizzontale del
    /// clic); con Maiusc la selezione arriva fin li'. Non sopra un riquadro o la barra di
    /// scorrimento, e non col doppio clic.
    /// </summary>
    private bool EndOfNote(MouseButtonEventArgs e)
    {
        if (e.ClickCount > 1 || Editor.IsReadOnly || e.OriginalSource is not DependencyObject source
            || Inside<InsetFrame>(source) || Inside<System.Windows.Controls.Primitives.ScrollBar>(source))
        {
            return false;
        }

        TextPointer end = Editor.Document.ContentEnd.GetInsertionPosition(LogicalDirection.Backward);
        Rect last = end.GetCharacterRect(LogicalDirection.Backward);

        if (last.IsEmpty || double.IsInfinity(last.Bottom) || e.GetPosition(Editor).Y <= last.Bottom)
        {
            return false;
        }

        Editor.Focus();

        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        {
            Editor.Selection.Select(Editor.Selection.Start, end);
        }
        else
        {
            Editor.CaretPosition = end;
        }

        e.Handled = true;
        return true;
    }

    private static bool Inside<T>(DependencyObject? element) where T : DependencyObject
    {
        for (DependencyObject? at = element; at is not null; at = at is System.Windows.Media.Visual or System.Windows.Media.Media3D.Visual3D ? System.Windows.Media.VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at))
        {
            if (at is T)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Ctrl+rotellina ingrandisce il testo.</summary>
    private void OnEditorWheel(object sender, MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control)
        {
            return;
        }

        Zoom(_ws.Settings.EditorZoom + (e.Delta > 0 ? 10 : -10));
        e.Handled = true;
    }

    private void Zoom(int percent)
    {
        int zoom = Math.Clamp(percent, 50, 300);
        _ws.Settings.EditorZoom = zoom;
        Editor.LayoutTransform = new System.Windows.Media.ScaleTransform(zoom / 100.0, zoom / 100.0);
        PlacePage();
        ShowCounts();
        _ = _ws.Settings.SaveAside();
    }

    /// <summary>Un collegamento si apre con Ctrl+clic, e solo se e' http, https o mailto.</summary>
    private void OnNavigate(object sender, RequestNavigateEventArgs e)
    {
        e.Handled = true;

        if (InsetAddress.Parse(e.Uri) is not null || !Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            return;
        }

        // i collegamenti interni (un foglio, un'attivita'): si aprono nella nota
        if (OpenInternal(e.Uri.OriginalString))
        {
            return;
        }

        if (!WebAddress.Safe(e.Uri))
        {
            _ws.Say(L.F($"Collegamento non aperto: lo schema {e.Uri.Scheme} non è fra quelli ammessi."));
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(e.Uri.ToString()) { UseShellExecute = true });
        }
        catch (Exception problem) when (problem is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            _ws.Say(L.T("Nessun programma risponde per questo collegamento."));
        }
    }

    // ------------------------------------------------------------------ menu sul testo

    /// <summary>Il destro sa cosa sta guardando: su un indirizzo offre analizzarlo, metterlo da parte, copiarlo.</summary>
    private void DressMenu()
    {
        _hostInSight = HostUnderMouse();
        Visibility shown = _hostInSight is null ? Visibility.Collapsed : Visibility.Visible;

        foreach (FrameworkElement item in (FrameworkElement[])[MenuAnalyse, MenuDetails, MenuHide, MenuCopyHost])
        {
            item.Visibility = shown;
        }

        // gli host messi da parte si riprendono sempre da qui, anche senza puntarne uno
        DressHiddenList();
        MenuHostSep.Visibility = _hostInSight is not null || MenuHiddenList.Visibility == Visibility.Visible
            ? Visibility.Visible
            : Visibility.Collapsed;

        // nella tabella sotto il mouse: aggiungi o togli righe e colonne
        DressTableMenu();

        // la riga: farne un'attivita', ricollegarla, collegare un foglio
        DressLinkMenu();

        // tabella, separazione, blocco di codice o citazione sotto il mouse: si possono eliminare
        _blockInSight = BlockUnderMouse();
        MenuDropBlock.Visibility = MenuBlockSep.Visibility = _blockInSight is null ? Visibility.Collapsed : Visibility.Visible;

        if (_blockInSight is { } block)
        {
            MenuDropBlock.Header = L.F($"Elimina {block.What}");
        }

        if (_hostInSight is not { } host)
        {
            return;
        }

        bool hidden = _ws.Session.IsHidden(host);
        MenuAnalyse.Header = L.F($"Analizza adesso {host}");
        MenuAnalyse.Visibility = MenuDetails.Visibility = hidden ? Visibility.Collapsed : Visibility.Visible;
        MenuDetails.Header = L.F($"Mostra la scheda di {host}");
        MenuHide.Header = hidden ? L.F($"Rimetti in lista {host}") : L.F($"Non analizzare più {host}");
        MenuCopyHost.Header = L.F($"Copia {host}");
    }

    private void DressHiddenList()
    {
        MenuHiddenList.Items.Clear();

        foreach (string hidden in _ws.Session.Hidden.Where(other => !string.Equals(other, _hostInSight, StringComparison.OrdinalIgnoreCase)).ToList())
        {
            MenuItem item = new() { Header = L.F($"Rimetti in lista {hidden}") };
            item.Click += (_, _) =>
            {
                _ws.Show(hidden);
                _watcher.PaintAll();
            };
            MenuHiddenList.Items.Add(item);
        }

        MenuHiddenList.Visibility = MenuHiddenList.Items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // ------------------------------------------------------------------ tabella sotto il mouse

    /// <summary>Il punto della cella dove si e' aperto il menu: i comandi della tabella lavorano li'.</summary>
    private TextPointer? _cellInSight;

    private void DressTableMenu()
    {
        TextPointer? point = Editor.IsReadOnly ? null : Editor.GetPositionFromPoint(Mouse.GetPosition(Editor), snapToText: true);
        TableCommands.Place? place = TableCommands.At(point);
        _cellInSight = place is null ? null : point;

        Visibility shown = place is null ? Visibility.Collapsed : Visibility.Visible;

        foreach (FrameworkElement item in (FrameworkElement[])
                 [MenuRowAbove, MenuRowBelow, MenuColumnLeft, MenuColumnRight, MenuTableSep, MenuRemoveRow, MenuRemoveColumn, MenuTableEnd])
        {
            item.Visibility = shown;
        }

        if (place is null)
        {
            return;
        }

        // come i comandi stessi: l'intestazione resta la prima riga, e resta almeno una colonna
        MenuRowAbove.IsEnabled = !place.Header;
        MenuRemoveRow.IsEnabled = place.Row > 0;
        MenuRemoveColumn.IsEnabled = place.Columns > 1;
    }

    private void OnMenuRowAbove(object sender, RoutedEventArgs e) => InCellInSight(_tables.AddRowAbove);

    private void OnMenuRowBelow(object sender, RoutedEventArgs e) => InCellInSight(_tables.AddRow);

    private void OnMenuColumnLeft(object sender, RoutedEventArgs e) => InCellInSight(_tables.AddColumnLeft);

    private void OnMenuColumnRight(object sender, RoutedEventArgs e) => InCellInSight(_tables.AddColumn);

    private void OnMenuRemoveRow(object sender, RoutedEventArgs e) => InCellInSight(_tables.RemoveRow);

    private void OnMenuRemoveColumn(object sender, RoutedEventArgs e) => InCellInSight(_tables.RemoveColumn);

    /// <summary>
    /// Il comando vale per la cella cliccata col destro, non per quella dove era rimasto il cursore:
    /// se sono diverse, prima il cursore va nella cella cliccata.
    /// </summary>
    private void InCellInSight(Action work)
    {
        TextPointer? point = _cellInSight;
        _cellInSight = null;

        if (Editor.IsReadOnly)
        {
            return;
        }

        if (point is not null
            && point.IsInSameDocument(Editor.Document.ContentStart)
            && point.Paragraph?.Parent is TableCell cell
            && !ReferenceEquals(Editor.CaretPosition?.Paragraph?.Parent, cell))
        {
            Editor.Selection.Select(point, point);
        }

        work();
        Editor.Focus();
    }

    // ------------------------------------------------------------------ blocchi da eliminare

    /// <summary>Il blocco sotto al mouse, come si chiama nel menu e cosa si dice dopo averlo tolto.</summary>
    private sealed record BlockInSight(Block Block, string What, string Done);

    private BlockInSight? _blockInSight;

    private BlockInSight? BlockUnderMouse()
    {
        if (Editor.IsReadOnly
            || Editor.GetPositionFromPoint(Mouse.GetPosition(Editor), snapToText: true) is not { Paragraph: { } row })
        {
            return null;
        }

        for (DependencyObject? up = row.Parent; up is not null; up = (up as FrameworkContentElement)?.Parent)
        {
            if (up is Table table)
            {
                return new BlockInSight(table, L.T("la tabella"), L.T("La tabella è stata eliminata. Ctrl+Z la rimette."));
            }
        }

        return Looks.Of(row) switch
        {
            Look.Rule => new BlockInSight(row, L.T("la separazione"), L.T("La separazione è stata eliminata. Ctrl+Z la rimette.")),
            Look.Code => new BlockInSight(row, L.T("il blocco di codice"), L.T("Il blocco di codice è stato eliminato. Ctrl+Z lo rimette.")),
            Look.Quote => new BlockInSight(row, L.T("la citazione"), L.T("La citazione è stata eliminata. Ctrl+Z la rimette.")),
            _ => null
        };
    }

    private void OnMenuDropBlock(object sender, RoutedEventArgs e)
    {
        if (_blockInSight is not { } target)
        {
            return;
        }

        _blockInSight = null;
        DropBlock(target.Block, target.Done);
    }

    private string? HostUnderMouse()
    {
        if (!Editor.Selection.IsEmpty && HostTokens.Only(Editor.Selection.Text) is { } picked)
        {
            return picked;
        }

        if (Editor.GetPositionFromPoint(Mouse.GetPosition(Editor), snapToText: true) is not { Paragraph: { } row } point)
        {
            return null;
        }

        try
        {
            return HostTokens.At(Doc.LineOf(row), new TextRange(row.ContentStart, point).Text.Length);
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private async void OnMenuAnalyse(object sender, RoutedEventArgs e)
    {
        if (_hostInSight is { } host)
        {
            await _ws.Analyse(host);
        }
    }

    private void OnMenuDetails(object sender, RoutedEventArgs e)
    {
        if (_hostInSight is not { } host)
        {
            return;
        }

        if (_ws.Session.IsHidden(host))
        {
            _ws.Say(L.F($"{host} è fra gli host messi da parte: riprendilo per vederne la scheda."));
            return;
        }

        _ws.Session.EnsurePending([host]);
        _ws.RequestHost(host);
    }

    private void OnMenuHide(object sender, RoutedEventArgs e)
    {
        if (_hostInSight is not { } host)
        {
            return;
        }

        if (_ws.Session.IsHidden(host))
        {
            _ws.Show(host);
        }
        else
        {
            _ws.Hide(host);
        }

        _watcher.PaintAll();
    }

    private void OnMenuCopyHost(object sender, RoutedEventArgs e)
    {
        if (_hostInSight is { } host && Copy(host))
        {
            _ws.Say(L.F($"{host} copiato."));
        }
    }

    private void OnPastePlain(object sender, RoutedEventArgs e) => PastePlain();

    private void PastePlain()
    {
        try
        {
            if (Clipboard.GetText() is { Length: > 0 } text)
            {
                _settleNext = true;

                if (_commands.PasteIntoCode(text))
                {
                    return;
                }

                Editor.Selection.Text = text;
                Editor.CaretPosition = Editor.Selection.End;
            }
        }
        catch (ExternalException)
        {
            _ws.Say(L.T("Gli appunti sono occupati da un altro programma: riprova."));
        }
    }

    private bool Copy(string text)
    {
        try
        {
            Clipboard.SetText(text);
            return true;
        }
        catch (ExternalException)
        {
            _ws.Say(L.T("Gli appunti sono occupati da un altro programma: riprova."));
            return false;
        }
    }

    // ------------------------------------------------------------------ riquadri

    private void Adopt(FlowDocument document)
    {
        foreach (InsetFrame frame in InsetRafts.Frames(document))
        {
            Adopt(frame);
        }
    }

    private void Adopt(InsetFrame frame)
    {
        frame.AskForChart = text => Views.ChartDialog.Ask(Window.GetWindow(this), text);
        frame.Changed += _ws.Touch;
        frame.Removed += Discard;
    }

    private void OnDrawing(object sender, RoutedEventArgs e) => Insert(Inset.Fresh(InsetKind.Drawing));

    private void OnChart(object sender, RoutedEventArgs e)
    {
        if (Views.ChartDialog.Ask(Window.GetWindow(this), null) is { } written)
        {
            Insert(Inset.Fresh(InsetKind.Chart, System.Text.Encoding.UTF8.GetBytes(written)));
        }
    }

    private void OnPicture(object sender, RoutedEventArgs e)
    {
        OpenFileDialog pick = new() { Title = L.T("Scegli un'immagine"), Filter = PictureFilter, CheckFileExists = true };

        if (pick.ShowDialog(Window.GetWindow(this)) != true)
        {
            return;
        }

        try
        {
            Insert(Inset.Fresh(InsetKind.Picture, File.ReadAllBytes(pick.FileName)));
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
            _ws.Say(L.T("Immagine non letta: il file non è accessibile."));
        }
    }

    /// <summary>
    /// Un riquadro va in testa a una riga sua: in una riga che ha gia' del testo la zattera non
    /// farebbe girare le parole attorno. Da li' in poi tutto quel che segue le gira attorno, e
    /// torna a larghezza piena quando il riquadro finisce. Una riga che ha gia' un riquadro
    /// resta la riga dei riquadri: il secondo va in fila col primo.
    /// </summary>
    private void Insert(Inset inset)
    {
        if (Editor.IsReadOnly || Editor.CaretPosition?.Paragraph is not { } caret)
        {
            _ws.Say(L.T("Metti prima il cursore nel testo."));
            return;
        }

        InsetFrame frame = new(inset);
        Adopt(frame);

        Paragraph here = caret;

        _commands.Change(() =>
        {
            if (!caret.Inlines.OfType<Floater>().Any() && Doc.LineOf(caret).Trim().Length > 0 && Doc.Siblings(caret) is { } where)
            {
                here = Doc.Row();
                where.InsertAfter(caret, here);
            }

            Floater raft = InsetRafts.Raft(frame);

            if (here.Inlines.OfType<Floater>().LastOrDefault() is { } last)
            {
                here.Inlines.InsertAfter(last, raft);
            }
            else if (here.Inlines.FirstInline is { } first)
            {
                here.Inlines.InsertBefore(first, raft);
            }
            else
            {
                here.Inlines.Add(raft);
            }

            InsetRafts.Share(here, InsetFrame.Room(Editor));
        });

        Editor.CaretPosition = here.ContentEnd;
        _ws.Touch();
        _ws.Say(L.F($"{inset.Title} aggiunto: scrivi di fianco, e trascina i bordi per la misura."));
    }

    private void Discard(InsetFrame frame)
    {
        if (frame.Raft is not { Parent: Paragraph row } raft)
        {
            return;
        }

        _commands.Change(() =>
        {
            row.Inlines.Remove(raft);
            InsetRafts.Share(row, InsetFrame.Room(Editor));
        });

        _ws.Touch();
        _ws.Say(L.F($"{frame.Inset.Title} tolto dalla nota."));
    }

    /// <summary>
    /// Un riquadro preso nella selezione si mostra con un anello, e il velo della selezione si
    /// spegne: starebbe sopra al disegno proprio mentre lo si guarda.
    /// </summary>
    private void MarkChosenInsets()
    {
        // Succede a ogni movimento del cursore, quindi a ogni lettera: senza selezione e senza
        // riquadri segnati non c'e' nulla da fare, e non si cercano nemmeno i riquadri.
        if (Editor.Selection.IsEmpty && !_anyChosen)
        {
            return;
        }

        InsetFrame[] frames = _sheet?.Frames ?? [];

        if (frames.Length == 0)
        {
            return;
        }

        bool any = false;

        foreach (InsetFrame frame in frames)
        {
            frame.Chosen = !Editor.Selection.IsEmpty && frame.Raft is { } raft
                && Editor.Selection.Start.CompareTo(raft.ElementEnd) <= 0
                && Editor.Selection.End.CompareTo(raft.ElementStart) >= 0;
            any |= frame.Chosen;
        }

        _anyChosen = any;
        Editor.SelectionOpacity = any ? 0 : _veil;
    }

    private bool _anyChosen;

    /// <summary>Un'immagine incollata diventa un riquadro: incollata cosi' com'e' sparirebbe alla riapertura.</summary>
    private void OnPaste(object sender, DataObjectPastingEventArgs e)
    {
        // quello che si incolla e' finito: i suoi indirizzi si colorano subito, anche l'ultimo
        _settleNext = true;

        // dentro un blocco di codice si incolla il testo, e le sue righe restano righe del blocco
        if (e.SourceDataObject.GetDataPresent(DataFormats.UnicodeText, autoConvert: true)
            && e.SourceDataObject.GetData(DataFormats.UnicodeText, autoConvert: true) is string code
            && _commands.PasteIntoCode(code))
        {
            e.CancelCommand();
            return;
        }

        if (!e.SourceDataObject.GetDataPresent(DataFormats.Bitmap, autoConvert: true) || ClipboardPng() is not { } bytes)
        {
            // Testo che arriva da fuori (browser, Word, Excel) porta caratteri, colori e misure
            // suoi: nella nota entra come testo, con lo stile della nota. Quello copiato da
            // DuckNote (ha il formato XAML) tiene titoli, elenchi e segni.
            if (!e.SourceDataObject.GetDataPresent(DataFormats.Xaml) && e.SourceDataObject.GetDataPresent(DataFormats.UnicodeText, autoConvert: true))
            {
                e.FormatToApply = DataFormats.UnicodeText;
            }

            return;
        }

        e.CancelCommand();
        Insert(Inset.Fresh(InsetKind.Picture, bytes));
    }

    private static byte[]? ClipboardPng()
    {
        try
        {
            if (!Clipboard.ContainsImage() || Clipboard.GetImage() is not { } picture)
            {
                return null;
            }

            PngBitmapEncoder encoder = new();
            encoder.Frames.Add(BitmapFrame.Create(picture));

            using MemoryStream stream = new();
            encoder.Save(stream);

            return stream.ToArray();
        }
        catch (Exception problem) when (problem is COMException or NotSupportedException or ExternalException)
        {
            return null;
        }
    }
}
