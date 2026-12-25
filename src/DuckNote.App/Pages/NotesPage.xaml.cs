using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Threading;
using DuckNote.App.Editor;
using DuckNote.App.Theme;
using DuckNote.App.Ui;
using DuckNote.Notes.Outline;

namespace DuckNote.App.Pages;

/// <summary>
/// La nota: la pagina e' il foglio, a tutta finestra; l'indice dei fogli, il pulsante degli host
/// e la barra di formattazione li mette al loro posto la finestra. Qui si collegano il
/// RichTextBox e il motore dell'editor (pittura degli indirizzi e del codice, comandi della
/// barra, tabelle, riquadri, ricerca).
/// </summary>
public partial class NotesPage : UserControl, IDuckPage
{
    private readonly Workspace _ws;
    private readonly RowWatcher _watcher;
    private readonly TextCommands _commands;
    private readonly TableCommands _tables;
    private readonly Finder _finder;

    private readonly DispatcherTimer _format = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(120) };
    private readonly DispatcherTimer _settle = new();

    private Sheet? _sheet;

    /// <summary>Si sta cambiando documento o salvando: per WPF sono modifiche, per la nota no.</summary>
    private bool _swapping;

    public NotesPage(Workspace ws)
    {
        _ws = ws;
        InitializeComponent();

        // indice, comandi e barra vanno nella finestra (vedi il commento nel XAML)
        SideParts.Children.Clear();

        HostPainter hosts = new(ws.StateOf, ws.Session.IsHidden);
        _watcher = new RowWatcher(Editor, hosts, new CodePainter(Editor));
        Unrecorded.Editor = Editor;
        _commands = new TextCommands(Editor, _watcher) { AskForLink = AskForLink };
        _commands.Refused += ws.Say;
        _tables = new TableCommands(Editor, _commands);
        _tables.Refused += ws.Say;
        _finder = new Finder(Editor);

        OutlineTree.Restore(ws.Settings.ClosedOutline, _openBranches);
        ws.Caret = () => _watcher.CaretRow is { } row ? (row, Doc.OffsetOf(row, Editor.CaretPosition)) : (null, -1);
        ws.NoteReplaced += OnNoteReplaced;
        ws.WorkModeChanged += () =>
        {
            SayChecks();
            RefreshOutline();
        };
        // un preferito in piu' o in meno: cambiano le sezioni in cima e la stella sulla riga
        ws.ShelfChanged += () => Dispatcher.BeginInvoke(RefreshOutline);
        WireFill();
        WirePlate();
        // la voce del foglio d'intervento fatta, spostata o tolta (anche dal calendario): la fascia lo dice
        ws.CalendarChanged += () => Dispatcher.BeginInvoke(ShowIntervention);
        // un foglio tornato dal cestino: la nota si e' appena riaperta, si mostra lui
        ws.SheetsArrived += id =>
        {
            if (_ws.Book.ById(id) is { } back)
            {
                Wanted?.Invoke();
                Show(back);
                RefreshOutline();
                Arrive(id);
            }
        };
        ws.HostsChanged += OnHostsChanged;
        ws.Saved += ShowCounts;
        // chi cita il foglio, i riferimenti interrotti: cambiano coi salvataggi degli altri fogli
        ws.Saved += () => Dispatcher.BeginInvoke(ShowCited);
        ThemeManager.Changed += _ => Retint();

        _format.Tick += (_, _) =>
        {
            _format.Stop();
            Typing.Flush(Editor);
            bool settled = _settleNext;
            _settleNext = false;
            _watcher.Flush(settled);
            _ws.SyncHosts(settled);
            RefreshOutline();
            ShowCounts();
            SyncBarsLater();

            // una modifica fatta a blocchi (incolla, elimina) puo' aver lasciato il cursore in un codice chiuso
            if (!Editor.IsReadOnly)
            {
                Steer(KeepOutOfFolds);
            }
        };

        // si smette di scrivere: la parola a meta' e' un indirizzo finito
        _settle.Tick += (_, _) =>
        {
            _settle.Stop();
            _watcher.Settle();
            _ws.SyncHosts(settled: true);
        };

        WireEditor();
        WirePage();
        WireCode();
        BuildToolbar();
        Zoom(ws.Settings.EditorZoom);

        if (ws.Book.Sheets.Count > 0)
        {
            OnNoteReplaced();
        }
    }

    /// <summary>L'indice dei fogli con i loro titoli, da mettere al centro della sidebar.</summary>
    public FrameworkElement Navigator => NavigatorPanel;

    /// <summary>La barra di formattazione: sta nella fascia del titolo della finestra, sopra al foglio.</summary>
    public FrameworkElement Toolbar => ToolHost;

    /// <summary>Un clic nell'indice o un foglio nuovo: la finestra deve mostrare questa pagina.</summary>
    public event Action? Wanted;

    /// <summary>Serve l'indice dei fogli (la ricerca da tastiera): se la sidebar e' nascosta deve affacciarsi.</summary>
    public event Action? SidebarWanted;

    /// <summary>
    /// Un'altra pagina (Rete, Mappa, Impostazioni) e' in primo piano: nell'indice nessun foglio
    /// resta evidenziato, nemmeno col pallino, come se fosse aperto.
    /// </summary>
    public void OnHidden()
    {
        _front = false;
        OutlineList.SelectedItem = null;
        RefreshOutline();
    }

    /// <summary>La pagina della nota e' quella in primo piano.</summary>
    private bool _front;

    public void OnShown()
    {
        _front = true;
        _settle.Interval = TimeSpan.FromMilliseconds(Math.Clamp(_ws.Settings.HostDebounceMs, 500, 30000));
        SayChecks();
        RefreshOutline();
        ShowCounts();
        Dispatcher.BeginInvoke(() => Editor.Focus(), DispatcherPriority.Input);
    }

    /// <summary>Quello che la pagina bianca dice degli indirizzi: la verita', secondo le Impostazioni.</summary>
    private void SayChecks() =>
        EmptyText.Text = _ws.ChecksByItself
            ? L.T("Scrivi qui. Titoli, elenchi, spunte e tabelle sono nella barra; gli indirizzi che scrivi vengono controllati da soli.")
            : L.T("Scrivi qui. Titoli, elenchi, spunte e tabelle sono nella barra; gli indirizzi che scrivi si controllano quando lo chiedi tu.");

    // ------------------------------------------------------------------ pagine e documento

    private void OnNoteReplaced()
    {
        _hiddenSeen = string.Join('\n', _ws.Session.Hidden);
        OutlineTree.Restore(_ws.Settings.ClosedOutline, _openBranches);
        // la pagina che si guardava resta quella (la nota puo' essersi riaperta con quello che ha
        // scritto un altro computer), col cursore dov'era
        int caret = _sheet is null ? 0 : Editor.Document.ContentStart.GetOffsetToPosition(Editor.CaretPosition);
        Sheet? same = _ws.IsLocked ? null : _ws.Book.ById(_sheet?.Id ?? string.Empty);
        Show(same ?? _ws.LastSheet);

        if (same is not null && Editor.Document.ContentStart.GetPositionAtOffset(caret) is { } kept)
        {
            Editor.CaretPosition = kept;
            _placed = caret > 2;
        }

        Editor.IsReadOnly = _ws.IsDamaged || _ws.IsLocked;
        RefreshTools();
    }

    /// <summary>Il cursore l'ha messo chi scrive (un clic, un tasto), non l'apertura della pagina.</summary>
    private bool _placed;

    private void Show(Sheet? sheet)
    {
        SketchPad.Leave();

        if (sheet is null)
        {
            return;
        }

        // le ultime lettere e un nome di script scritti da meno di un attimo vanno nel foglio che si lascia
        Typing.Flush(Editor);
        CommitBars();

        _sheet = sheet;
        _ws.CurrentSheet = sheet;
        _ws.VisitSheet(sheet.Id);
        _swapping = true;
        StopRoll();

        try
        {
            Dress(sheet);

            // la cronologia di Annulla e' della pagina: resta con quella che si lascia, e quella di
            // questa torna (se e' gia' nell'editor non e' mai andata via)
            if (!ReferenceEquals(Editor.Document, sheet.Document))
            {
                PageHistory.Leave(Editor, _undoPaint, _redoPaint);
                Editor.Document = sheet.Document;
                _undoPaint.Clear();
                _redoPaint.Clear();

                if (PageHistory.Return(Editor) is { } history)
                {
                    _undoPaint.AddRange(history.Undo);
                    _redoPaint.AddRange(history.Redo);
                }
            }

            Editor.CaretPosition = sheet.Document.ContentStart;
            _placed = false;
            _caretRow = _watcher.CaretRow;
        }
        finally
        {
            _swapping = false;
        }

        // la barra «Cerca nella pagina» era per il foglio che si lascia
        _finder.Look(string.Empty, false);
        Unmark();

        if (_finding)
        {
            _finding = false;
            Fx.SlideVisible(FindBar, false, -14);
        }

        _anchor = null;
        ShowIntervention();
        PlacePage();

        // il foglio puo' cominciare con un blocco chiuso: si scrive sotto, non dentro
        if (!Editor.IsReadOnly)
        {
            Steer(KeepOutOfFolds);
        }
        RefreshOutline();
        ShowCounts();
    }

    /// <summary>
    /// La prima volta che un foglio si guarda: i suoi riquadri si collegano alla pagina, gli
    /// indirizzi e il codice prendono i colori.
    /// </summary>
    private void Dress(Sheet sheet)
    {
        if (sheet.IsDressed)
        {
            return;
        }

        sheet.IsDressed = true;
        Adopt(sheet.Document);
        _watcher.PaintAll(sheet.Document);
    }

    private string _hiddenSeen = string.Empty;

    /// <summary>
    /// Gli stati sono cambiati: ogni indirizzo prende il suo colore cambiando il pennello, senza
    /// toccare i documenti. Solo se e' cambiato l'elenco degli host messi da parte le righe si
    /// ridipingono (chi e' da parte torna testo normale, chi torna in lista si rivede).
    /// </summary>
    private void OnHostsChanged()
    {
        _watcher.Hosts.Refresh();

        string hidden = string.Join('\n', _ws.Session.Hidden);

        if (hidden != _hiddenSeen)
        {
            _hiddenSeen = hidden;
            RepaintSheets();
        }

        ShowCounts();
    }

    private void RepaintSheets()
    {
        _swapping = true;

        try
        {
            // un foglio mai aperto si dipinge aprendolo
            foreach (Sheet sheet in _ws.Book.Sheets.Where(sheet => sheet.IsDressed))
            {
                _watcher.PaintAll(sheet.Document);
            }
        }
        finally
        {
            _swapping = false;
        }
    }

    private void Retint()
    {
        _swapping = true;

        try
        {
            foreach (Sheet sheet in _ws.Book.Sheets.Where(sheet => sheet.IsOpen))
            {
                // i colori riallacciati al tema non sono un passo da annullare
                Unrecorded.Run(sheet.Document, () => Palette.Retint(sheet.Document));
            }
        }
        finally
        {
            _swapping = false;
        }

        // le tessere dell'indice hanno il colore del tema con cui sono nate: si rifanno
        foreach (OutlineItem item in _outline)
        {
            item.Repaint();
        }

        _watcher.Hosts.Refresh();
    }

    private void ShowCounts()
    {
        // Parole e indirizzi si contano rileggendo il foglio: mentre si sta scrivendo si
        // aspetta la pausa (il giro di _format richiama questo metodo), cosi' una nota lunga
        // con un'analisi in corso non rallenta la battitura.
        if (_sheet is null || _format.IsEnabled)
        {
            return;
        }

        if (!TitleBox.IsKeyboardFocusWithin)
        {
            TitleBox.Text = _sheet.Name;
        }

        string text = _sheet.Text;
        int words = DuckNote.Notes.Sheets.SheetDoc.Words(text);
        int place = _ws.Book.Sheets.ToList().IndexOf(_sheet) + 1;

        List<string> meta =
        [
            words == 1 ? L.T("1 parola") : L.F(CultureInfo.CurrentCulture, $"{words} parole"),
            L.F(CultureInfo.CurrentCulture, $"pagina {place} di {_ws.Book.Sheets.Count}")
        ];

        // salvataggio e cassaforte hanno i loro indicatori (in alto e nella barra laterale): qui
        // solo il foglio, cosi' «salvato», «cifrata» e «bloccata» non si confondono
        if (_ws.Settings.EditorZoom != 100)
        {
            meta.Add(string.Create(CultureInfo.CurrentCulture, $"zoom {_ws.Settings.EditorZoom}%"));
        }

        Meta.Text = string.Join("  ·  ", meta);

        bool blank = text.Trim().Length == 0 && !Doc.Deep(_sheet.Document.Blocks).Any(block => block is Table)
            && InsetRafts.Frames(_sheet.Document).Length == 0;
        Fx.Appear(EmptyHint, blank, 0, 240);
    }

    /// <summary>Il titolo si scrive sul foglio: Invio o un clic altrove lo salva, Esc lo lascia com'era.</summary>
    private void OnTitleKey(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Enter)
        {
            e.Handled = true;
            Editor.Focus();
        }
        else if (e.Key == System.Windows.Input.Key.Escape && _sheet is not null)
        {
            e.Handled = true;
            TitleBox.Text = _sheet.Name;
            Editor.Focus();
        }
    }

    private void OnTitleDone(object sender, System.Windows.Input.KeyboardFocusChangedEventArgs e)
    {
        if (_sheet is null)
        {
            return;
        }

        string wanted = Notes.Notebook.PageIds.Clean(TitleBox.Text);

        if (wanted == _sheet.Name)
        {
            return;
        }

        _sheet.Name = wanted;
        _ws.TouchBook();
        _ws.SaveNote();
        RefreshOutline();
        ShowCounts();
    }

    /// <summary>Una tabella di risultati portata nella pagina aperta, sotto la riga del cursore.</summary>
    public void InsertTable(IReadOnlyList<string> header, IReadOnlyList<IReadOnlyList<string>> rows)
    {
        if (_sheet is null || Editor.IsReadOnly)
        {
            return;
        }

        // nessuno ha messo il cursore in questa pagina: sta in cima perche' si e' appena aperta, e la
        // tabella finirebbe sopra a tutto. Va in fondo, dove si aggiunge
        Paragraph here = (_placed ? Editor.CaretPosition?.Paragraph : null) ?? Doc.Rows(Editor.Document).LastOrDefault() ?? Doc.Row();
        Table table = _tables.Build(header, rows);

        _commands.Change(() =>
        {
            if (here.Parent is null)
            {
                Editor.Document.Blocks.Add(here);
            }

            if (Doc.Siblings(here) is { } where)
            {
                where.InsertAfter(here, table);
                where.InsertAfter(table, Doc.Row());
            }
        });

        table.BringIntoView();
        _watcher.PaintAll();
        _ws.Touch();
        _ws.Say(L.F(CultureInfo.CurrentCulture, $"Tabella di {rows.Count} host aggiunta alla pagina «{_sheet.Title}»."));
    }


    private LinkChoice? AskForLink(string shown, string address) =>
        Views.LinkDialog.Ask(Window.GetWindow(this), shown, address);

}
