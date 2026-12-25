using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using DuckNote.App.Editor;

namespace DuckNote.App.Pages;

/// <summary>
/// La barra del foglio, descritta in una tabella sola (<see cref="Tools"/>): per aggiungere,
/// togliere o spostare un comando basta toccare una riga. Dalla stessa riga nascono il pulsante
/// (o la voce di un menu a tendina), il tooltip con la scorciatoia, la scorciatoia vera e la voce
/// nel menu "Altro".
///
/// I criteri seguiti, comando per comando:
/// - l'ordine segue quanto spesso si usa e dove si e': Cerca nel foglio (e, a barra laterale
///   nascosta, Nuovo foglio e Cerca in tutti i fogli), Annulla e Ripeti, «Stile» (un menu col
///   nome dello stile della riga: testo, titoli 1-3, citazione, codice, togli la formattazione),
///   segni ed elenchi diretti, «Inserisci» (tabella, immagine, disegno, grafico, separazione) e il
///   collegamento; in una tabella al posto di «Stile» c'e' «Tabella» (righe e colonne);
/// - chi si accende e spegne (grassetto, titoli, elenchi...) e' un interruttore che resta
///   premuto finche' vale dove sta il cursore, con un aspetto diverso dal passaggio del mouse;
/// - ogni pulsante a sola icona ha un tooltip con il nome e la scorciatoia, e ogni comando
///   frequente ha una scorciatoia (quelle di Word e Docs, dove esistono);
/// - quello che non si puo' fare e' spento, non nascosto (Annulla senza nulla da annullare,
///   le righe di una tabella fuori dalla tabella, tutto a nota chiusa);
/// - la barra sta nella fascia del titolo della finestra, per lasciare al foglio tutta
///   l'altezza, e non va mai a capo: quello che non ci sta finisce nel menu "Altro" (⋯);
/// - da tastiera: Alt+F10 porta sulla barra, le frecce si spostano, Invio/Spazio eseguono,
///   Esc torna al testo.
/// </summary>
public partial class NotesPage
{
    /// <summary>Una riga della tabella della barra.</summary>
    private sealed record Tool(string Group, string Name, Func<FrameworkElement> Face, Action Run)
    {
        public KeyGesture? Keys { get; init; }

        /// <summary>Una riga in piu' nel tooltip, per i comandi che non si spiegano col nome.</summary>
        public string? Hint { get; init; }

        /// <summary>Interruttore: acceso dove sta il cursore? (null = comando semplice)</summary>
        public Func<bool>? IsOn { get; init; }

        public Func<bool>? CanRun { get; init; }

        /// <summary>Comando con sottomenu (il colore): le voci, ognuna con la sua condizione.</summary>
        public IReadOnlyList<(string Name, Action Run, Func<bool> CanRun, Func<FrameworkElement>? Icon)>? Menu { get; init; }

        /// <summary>Sta in un menu a tendina della barra («Stile», «Inserisci», «Tabella») invece che da solo.</summary>
        public string? Under { get; init; }

        /// <summary>Compare solo quando serve (la tabella col cursore dentro, Nuovo foglio a barra laterale nascosta).</summary>
        public Func<bool>? Shown { get; init; }

        /// <summary>Vale anche a foglio in sola lettura (cercare).</summary>
        public bool Always { get; init; }
    }

    /// <summary>Un menu a tendina della barra: il pulsante, la sua etichetta, le voci.</summary>
    private sealed record Folder(string Name, Button Button, TextBlock Label, List<Tool> Members);

    private const ModifierKeys Ctrl = ModifierKeys.Control;
    private const ModifierKeys Shift = ModifierKeys.Shift;
    private const ModifierKeys Alt = ModifierKeys.Alt;

    private readonly List<(Tool Tool, ButtonBase Button)> _tools = [];
    private readonly List<Folder> _folders = [];
    private IReadOnlyList<Tool> _table = [];
    private bool _sidebarShown = true;

    /// <summary>La barra laterale e' aperta: Nuovo foglio e Cerca nei fogli stanno li', non nella barra.</summary>
    public bool SidebarShown
    {
        get => _sidebarShown;
        set
        {
            _sidebarShown = value;
            RefreshTools();
            FitToolbar();
        }
    }
    private readonly List<(StackPanel Panel, Tool[] Tools)> _groups = [];
    private bool _toolsDirty;

    private IReadOnlyList<Tool> Tools() =>
    [
        // con la barra laterale aperta, Nuovo foglio e la ricerca nei fogli stanno gia' li' (+ e lente)
        new("pagina", L.T("Nuova pagina"), () => Glyph("\uE710"), () => OnAddPage(this, new RoutedEventArgs()))
        {
            Keys = new(Key.N, Ctrl), Shown = () => !SidebarShown, CanRun = () => !_ws.IsLocked && !_ws.IsDamaged,
            Hint = L.T("Una pagina vuota in fondo alla nota.")
        },
        new("pagina", L.T("Cerca nella pagina"), () => Glyph("\uE721"), () => OnFindToggle(this, new RoutedEventArgs()))
        {
            Keys = new(Key.F, Ctrl), IsOn = () => _finding, Always = true,
            Hint = L.T("Cerca e sostituisci nella pagina aperta. F3 va alla successiva.")
        },
        new("pagina", L.T("Cerca in tutte le pagine"), () => Drawn("M5.5,1.5 A4,4 0 1 1 5.49,1.5 Z M8.5,8.5 L11,11 M10,13.5 H15 M12,10.5 H15", 1.4), () => ShowFilter(true))
        {
            Keys = new(Key.F, Ctrl | Shift), Shown = () => !SidebarShown, Always = true,
            Hint = L.T("Mostra nella barra laterale solo le pagine che contengono le parole cercate.")
        },

        new("storia", L.In("undo", "Annulla"), () => Glyph("\uE7A7"), Do(UndoStep)) { Keys = new(Key.Z, Ctrl), CanRun = () => SketchPad.Active is { } pad ? pad.CanUndo : Editor.CanUndo },
        new("storia", L.T("Ripeti"), () => Glyph("\uE7A6"), Do(RedoStep)) { Keys = new(Key.Y, Ctrl), CanRun = () => SketchPad.Active is { } pad ? pad.CanRedo : Editor.CanRedo },

        LookTool(L.T("Testo normale"), () => Letters("T", 13), Look.Text, new(Key.D0, Ctrl | Alt), L.T("Toglie titolo, citazione o codice dalla riga."), plain: true),
        LookTool(L.T("Titolo 1"), () => Letters("H1", 13.5), Look.Heading1, new(Key.D1, Ctrl | Alt), L.T("Oppure scrivi # e uno spazio a inizio riga. Va nell'indice delle pagine.")),
        LookTool(L.T("Titolo 2"), () => Letters("H2", 12), Look.Heading2, new(Key.D2, Ctrl | Alt), L.T("Oppure scrivi ## e uno spazio a inizio riga. Va nell'indice delle pagine.")),
        LookTool(L.T("Titolo 3"), () => Letters("H3", 10.5), Look.Heading3, new(Key.D3, Ctrl | Alt), L.T("Oppure scrivi ### e uno spazio a inizio riga.")),
        LookTool(L.T("Citazione"), () => Drawn("M2,1 V13 M6,3 H14 M6,7 H14 M6,11 H11"), Look.Quote, new(Key.Q, Ctrl | Shift),
            L.T("Oppure scrivi > e uno spazio a inizio riga.")),
        new("stile", L.T("Blocco di codice"), () => Glyph("\uE943"), Do(() => _commands.ToggleCode()))
        {
            Under = L.T("Stile"), Shown = () => !InTable(), Keys = new(Key.C, Ctrl | Alt), IsOn = () => _commands.CurrentLook() == Look.Code,
            Hint = L.T("Maiusc+Invio aggiunge una riga al blocco, Invio torna al testo normale. Oppure scrivi ``` e uno spazio (```powershell e uno spazio sceglie anche la lingua dei colori).")
        },
        new("stile", L.T("Togli la formattazione"), () => Drawn("M3,13 H13 M4,9 L10,2 L14,6 L9,12 M4,9 L7,12 L9,12"), Do(_commands.ClearFormatting))
        {
            Under = L.T("Stile"), Shown = () => !InTable(), Keys = new(Key.Space, Ctrl), Hint = L.T("Toglie segni e tipo di riga dalla selezione.")
        },
        // nelle celle ci sono solo righe di testo: li' al posto di «Stile» c'e' «Tabella»
        TableTool(L.T("Aggiungi riga sopra"), _tables.AddRowAbove, outsideHeader: true),
        TableTool(L.T("Aggiungi riga sotto"), _tables.AddRow),
        TableTool(L.T("Aggiungi colonna a sinistra"), _tables.AddColumnLeft),
        TableTool(L.T("Aggiungi colonna a destra"), _tables.AddColumn),
        TableTool(L.T("Togli riga"), _tables.RemoveRow, outsideHeader: true),
        TableTool(L.T("Togli colonna"), _tables.RemoveColumn),

        MarkTool(L.T("Grassetto"), () => Glyph("\uE8DD"), Mark.Bold, new(Key.B, Ctrl)),
        MarkTool(L.T("Corsivo"), () => Glyph("\uE8DB"), Mark.Italic, new(Key.I, Ctrl)),
        MarkTool(L.T("Sottolineato"), () => Glyph("\uE8DC"), Mark.Underline, new(Key.U, Ctrl)),
        MarkTool(L.T("Barrato"), () => Struck(), Mark.Strike, new(Key.X, Ctrl | Shift)),
        MarkTool(L.T("Evidenziato"), () => Marker(), Mark.Highlight, new(Key.H, Ctrl | Alt)),
        new("segni", L.T("Colore del testo"), () => Coloured(), () => { })
        {
            Hint = L.T("Sulla selezione, sulla parola sotto il cursore o su quel che scrivi dopo. Segue il tema chiaro o scuro."),
            Menu = [.. Palette.TextColours.Select(colour =>
                (colour.Name, Do(() => _commands.Colour(colour.Token)), (Func<bool>)(() => true), (Func<FrameworkElement>?)(() => Swatch(colour.Token))))]
        },
        MarkTool(L.T("Codice nel testo"), () => Letters("</>", 10.5, mono: true), Mark.Code, new(Key.E, Ctrl)),

        LookTool(L.T("Elenco puntato"), () => Glyph("\uE8FD"), Look.Bullet, new(Key.D8, Ctrl | Shift), L.T("Maiusc+Invio aggiunge una voce, Invio torna al testo normale. Oppure scrivi - e uno spazio a inizio riga.")),
        LookTool(L.T("Elenco numerato"), () => Drawn("M1,1 H2 V5 M1,5 H3 M1,8 H3 L1,11 H3 M6,2.5 H14 M6,6.5 H14 M6,10.5 H14"), Look.Number,
            new(Key.D7, Ctrl | Shift), L.T("Maiusc+Invio aggiunge una voce, Invio torna al testo normale. Oppure scrivi 1. e uno spazio.")),
        LookTool(L.T("Spunte"), () => Glyph("\uE73A"), Look.Todo, new(Key.D9, Ctrl | Shift),
            L.T("Clic sul quadratino per segnarla fatta. Maiusc+Invio aggiunge una spunta. Oppure scrivi [] e uno spazio.")),

        new("inserisci", L.T("Tabella"), () => Drawn("M1,1 H15 V13 H1 Z M1,5 H15 M1,9 H15 M6,1 V13 M11,1 V13"), Do(_tables.Insert))
        {
            Under = L.T("Inserisci"), CanRun = () => !InTable()
        },
        new("inserisci", L.T("Immagine"), () => Glyph("\uE91B"), Do(() => OnPicture(this, new RoutedEventArgs()))) { Under = L.T("Inserisci"), Hint = L.T("Anche incollando con Ctrl+V.") },
        new("inserisci", L.T("Disegno a mano libera"), () => Drawn("M1,12 C4,4 6,14 9,7 C11,3 13,6 15,3"), Do(() => OnDrawing(this, new RoutedEventArgs()))) { Under = L.T("Inserisci") },
        new("inserisci", L.T("Grafico"), () => Drawn("M1,14 H15 M3,14 V9 M7,14 V4 M11,14 V7 M15,14 V2", 2), Do(() => OnChart(this, new RoutedEventArgs())))
        {
            Under = L.T("Inserisci"), Hint = L.T("Una procedura guidata: tipo, dati, aspetto.")
        },
        new("inserisci", L.T("Separazione"), () => Drawn("M1,7 H15", 1.8), Do(_commands.InsertRule)) { Under = L.T("Inserisci"), Keys = new(Key.OemMinus, Ctrl | Shift) },
        new("inserisci", L.T("Collegamento"), () => Glyph("\uE71B"), Do(_commands.Link))
        {
            Keys = new(Key.K, Ctrl), IsOn = () => TextCommands.LinkAt(Editor.Selection.Start) is not null,
            Hint = L.T("Sul testo selezionato, o sul collegamento dove sta il cursore per cambiarlo.")
        }
    ];

    /// <summary>
    /// Una voce del menu «Tabella». <paramref name="outsideHeader"/>: non nell'intestazione (la
    /// prima riga resta la prima: sopra non si aggiunge, e non si toglie).
    /// </summary>
    private Tool TableTool(string name, Action work, bool outsideHeader = false) =>
        new("stile", name, () => Drawn("M1,1 H15 V13 H1 Z M1,5 H15 M1,9 H15 M6,1 V13 M11,1 V13"), Do(work))
        {
            Under = L.T("Tabella"), Shown = InTable, CanRun = () => InTable() && !(outsideHeader && _tables.InHeader())
        };

    /// <summary>Il nome breve dello stile della riga, sul pulsante «Stile».</summary>
    private string StyleName() => _commands.CurrentLook() switch
    {
        Look.Heading1 => L.T("Titolo 1"),
        Look.Heading2 => L.T("Titolo 2"),
        Look.Heading3 => L.T("Titolo 3"),
        Look.Quote => L.T("Citazione"),
        Look.Code => L.T("Codice"),
        _ => L.T("Testo")
    };

    private Tool LookTool(string name, Func<FrameworkElement> face, Look look, KeyGesture keys, string? hint = null, bool plain = false) =>
        new(Group(look), name, face, Do(plain ? _commands.Plain : () => _commands.SetLook(look)))
        {
            Keys = keys, Hint = hint, IsOn = () => _commands.CurrentLook() == look,
            Under = Group(look) == "stile" ? L.T("Stile") : null,
            Shown = Group(look) == "stile" ? () => !InTable() : null
        };

    private Tool MarkTool(string name, Func<FrameworkElement> face, Mark mark, KeyGesture keys) =>
        new("segni", name, face, Do(() => _commands.Toggle(mark)))
        {
            Keys = keys, IsOn = () => _commands.Has(mark),
            Hint = L.T("Senza selezione vale per la parola sotto il cursore, o per quel che scrivi dopo.")
        };

    private static string Group(Look look) => look switch
    {
        Look.Bullet or Look.Number or Look.Todo => "elenchi",
        _ => "stile"
    };

    /// <summary>Ogni comando lavora sul testo: il fuoco torna sempre nel foglio.</summary>
    private Action Do(Action work) => () =>
    {
        work();
        Editor.Focus();
    };

    private bool InTable() => Editor.CaretPosition?.Paragraph?.Parent is TableCell;

    // ------------------------------------------------------------------ costruzione

    private void BuildToolbar()
    {
        string? group = null;
        StackPanel? panel = null;
        List<Tool> members = [];
        _table = Tools();

        foreach (Tool tool in _table)
        {
            if (tool.Group != group)
            {
                if (panel is not null)
                {
                    _groups.Add((panel, [.. members]));
                }

                panel = new StackPanel { Orientation = Orientation.Horizontal };

                if (group is not null)
                {
                    panel.Children.Add(new Rectangle { Style = (Style)FindResource("ToolSep") });
                }

                ToolStrip.Children.Add(panel);
                group = tool.Group;
                members = [];
            }

            members.Add(tool);

            if (tool.Under is { } under)
            {
                // le voci di un menu a tendina: il pulsante nasce con la prima
                if (_folders.FirstOrDefault(folder => folder.Name == under) is { } known)
                {
                    known.Members.Add(tool);
                    continue;
                }

                Folder folder = MakeFolder(under, tool);
                _folders.Add(folder);
                panel!.Children.Add(folder.Button);
                continue;
            }

            ButtonBase button = tool.IsOn is null
                ? new Button { Style = (Style)FindResource("FmtBtn") }
                : new ToggleButton { Style = (Style)FindResource("FmtToggle") };
            button.Content = tool.Face();
            button.ToolTip = Tip(tool);
            AutomationName(button, tool);
            button.Click += (_, _) => Fire(tool, button);
            panel!.Children.Add(button);
            _tools.Add((tool, button));
        }

        if (panel is not null)
        {
            _groups.Add((panel, [.. members]));
        }

        ToolHost.SizeChanged += (_, _) => FitToolbar();
        Editor.SelectionChanged += (_, _) => ToolsLater();
        Editor.TextChanged += (_, _) => ToolsLater();
        ToolStrip.PreviewKeyDown += OnToolKey;
        RefreshTools();
    }

    /// <summary>Un menu a tendina: etichetta (lo stile della riga, o il nome) e la freccetta.</summary>
    private Folder MakeFolder(string name, Tool first)
    {
        TextBlock label = new() { Text = name == L.T("Stile") ? L.T("Testo") : name, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
        StackPanel face = new() { Orientation = Orientation.Horizontal };

        if (name != L.T("Stile"))
        {
            FrameworkElement icon = name == L.T("Tabella") ? Drawn("M1,1 H15 V13 H1 Z M1,5 H15 M1,9 H15 M6,1 V13 M11,1 V13") : Glyph("\uE710");
            icon.Margin = new Thickness(0, 0, 6, 0);
            face.Children.Add(icon);
        }

        face.Children.Add(label);
        face.Children.Add(new TextBlock { Text = "\uE70D", Style = (Style)FindResource("FmtGlyph"), FontSize = 8, Margin = new Thickness(6, 1, 0, 0), Opacity = 0.7 });

        // «Stile» e «Tabella» hanno la stessa larghezza fissa: cambiando riga il pulsante non salta
        Button button = new()
        {
            Style = (Style)FindResource("Toolbtn"),
            Content = face,
            MinWidth = name == L.T("Stile") || name == L.T("Tabella") ? 88 : 0,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            FocusVisualStyle = (Style)FindResource("FmtFocus")
        };
        Folder folder = new(name, button, label, [first]);
        button.Click += (_, _) => OpenFolder(folder);

        string tip = name switch
        {
            _ when name == L.T("Stile") => L.T("Stile della riga: testo, titoli, citazione, codice"),
            _ when name == L.T("Inserisci") => L.T("Inserisci tabella, immagine, disegno, grafico o separazione"),
            _ => L.T("Tabella: aggiungi o togli righe e colonne")
        };
        button.ToolTip = tip;
        System.Windows.Automation.AutomationProperties.SetName(button, name);
        System.Windows.Automation.AutomationProperties.SetHelpText(button, tip);
        return folder;
    }

    private void OpenFolder(Folder folder)
    {
        ContextMenu menu = new() { PlacementTarget = folder.Button, Placement = PlacementMode.Bottom };
        bool writable = !Editor.IsReadOnly;

        foreach (Tool tool in folder.Members)
        {
            MenuItem item = new()
            {
                Header = tool.Name,
                Icon = tool.Face(),
                InputGestureText = tool.Keys is { } keys ? Shortcut(keys) : string.Empty,
                IsEnabled = (writable || tool.Always) && (tool.CanRun?.Invoke() ?? true),
                IsChecked = writable && (tool.IsOn?.Invoke() ?? false)
            };
            item.Click += (_, _) =>
            {
                tool.Run();
                RefreshTools();
            };
            menu.Items.Add(item);

            // nel menu «Stile» il togliere la formattazione sta da solo, in fondo
            if (folder.Name == L.T("Stile") && tool.Name == L.T("Blocco di codice"))
            {
                menu.Items.Add(new Separator());
            }
        }

        menu.IsOpen = true;
    }

    private void Fire(Tool tool, ButtonBase button)
    {
        if (tool.Menu is { } items)
        {
            ContextMenu menu = new() { PlacementTarget = button, Placement = PlacementMode.Bottom };

            foreach ((string name, Action run, Func<bool> canRun, Func<FrameworkElement>? icon) in items)
            {
                MenuItem item = new() { Header = name, IsEnabled = !Editor.IsReadOnly && canRun(), Icon = icon?.Invoke() };
                item.Click += (_, _) => Do(run)();
                menu.Items.Add(item);
            }

            menu.IsOpen = true;
            return;
        }

        tool.Run();
        RefreshTools();
    }

    private static object Tip(Tool tool)
    {
        StackPanel tip = new() { MaxWidth = 280 };
        tip.Children.Add(new TextBlock { Text = tool.Name, FontWeight = FontWeights.SemiBold });

        if (tool.Keys is { } keys)
        {
            tip.Children.Add(new TextBlock { Text = Shortcut(keys), Opacity = 0.75, Margin = new Thickness(0, 1, 0, 0) });
        }

        if (tool.Hint is { } hint)
        {
            tip.Children.Add(new TextBlock { Text = hint, TextWrapping = TextWrapping.Wrap, Opacity = 0.75, Margin = new Thickness(0, 4, 0, 0) });
        }

        return tip;
    }

    private static void AutomationName(ButtonBase button, Tool tool) =>
        System.Windows.Automation.AutomationProperties.SetName(button, tool.Keys is { } keys ? $"{tool.Name} ({Shortcut(keys)})" : tool.Name);

    /// <summary>La scorciatoia come la si legge su una tastiera italiana: Ctrl+Maiusc+8.</summary>
    private static string Shortcut(KeyGesture keys)
    {
        List<string> parts = [];

        if (keys.Modifiers.HasFlag(Ctrl))
        {
            parts.Add("Ctrl");
        }

        if (keys.Modifiers.HasFlag(Alt))
        {
            parts.Add("Alt");
        }

        if (keys.Modifiers.HasFlag(Shift))
        {
            parts.Add(L.T("Maiusc"));
        }

        parts.Add(keys.Key switch
        {
            >= Key.D0 and <= Key.D9 => ((int)(keys.Key - Key.D0)).ToString(CultureInfo.InvariantCulture),
            Key.Space => L.T("Spazio"),
            Key.OemMinus => "-",
            _ => keys.Key.ToString()
        });

        return string.Join("+", parts);
    }

    // ------------------------------------------------------------------ stato

    /// <summary>Selezione e testo cambiano spesso: lo stato si aggiorna una volta, a riposo.</summary>
    private void ToolsLater()
    {
        if (_toolsDirty)
        {
            return;
        }

        _toolsDirty = true;
        Dispatcher.BeginInvoke(RefreshTools, System.Windows.Threading.DispatcherPriority.Background);
    }

    private void RefreshTools()
    {
        _toolsDirty = false;
        bool writable = !Editor.IsReadOnly;
        bool reshaped = false;

        foreach ((Tool tool, ButtonBase button) in _tools)
        {
            button.IsEnabled = (writable || tool.Always) && (tool.CanRun?.Invoke() ?? true);

            if (button is ToggleButton toggle)
            {
                toggle.IsChecked = writable && tool.IsOn!();
            }

            Visibility visible = tool.Shown?.Invoke() ?? true ? Visibility.Visible : Visibility.Collapsed;

            if (button.Visibility != visible)
            {
                button.Visibility = visible;
                reshaped = true;
            }
        }

        foreach (Folder folder in _folders)
        {
            folder.Button.IsEnabled = writable;

            if (folder.Name == L.T("Stile"))
            {
                folder.Label.Text = StyleName();
                System.Windows.Automation.AutomationProperties.SetName(folder.Button, L.F($"Stile: {folder.Label.Text}"));
            }

            // «Tabella» c'e' solo col cursore in una tabella, e li' «Stile» no
            Visibility visible = folder.Members[0].Shown?.Invoke() ?? true ? Visibility.Visible : Visibility.Collapsed;

            if (folder.Button.Visibility != visible)
            {
                folder.Button.Visibility = visible;
                reshaped = true;
            }
        }

        if (reshaped && IsLoaded)
        {
            FitToolbar();
        }
    }

    // ------------------------------------------------------------------ niente a capo: il resto in "Altro"

    private void FitToolbar()
    {
        // quanto e' largo ogni gruppo: lo si chiede a tutti, anche a quelli ora nascosti
        double[] widths = new double[_groups.Count];

        for (int i = 0; i < _groups.Count; i++)
        {
            StackPanel panel = _groups[i].Panel;
            Visibility now = panel.Visibility;
            panel.Visibility = Visibility.Visible;
            panel.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            widths[i] = panel.DesiredSize.Width;
            panel.Visibility = now;
        }

        // se ci stanno tutti il "⋯" non serve; altrimenti gli si tiene il posto
        double room = ToolHost.ActualWidth;
        bool all = widths.Sum() <= room;

        if (!all)
        {
            room -= 32;
        }

        double used = 0;
        bool full = false;

        for (int i = 0; i < _groups.Count; i++)
        {
            full |= used + widths[i] > room;
            _groups[i].Panel.Visibility = full ? Visibility.Collapsed : Visibility.Visible;
            used += full ? 0 : widths[i];
        }

        BtnMore.Visibility = all ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnMoreTools(object sender, RoutedEventArgs e)
    {
        ContextMenu menu = new() { PlacementTarget = BtnMore, Placement = PlacementMode.Bottom };
        bool writable = !Editor.IsReadOnly;

        foreach ((StackPanel panel, Tool[] tools) in _groups.Where(group => group.Panel.Visibility != Visibility.Visible))
        {
            if (menu.Items.Count > 0)
            {
                menu.Items.Add(new Separator());
            }

            foreach (Tool tool in tools)
            {
                if (tool.Shown is { } shown && !shown())
                {
                    continue;
                }

                MenuItem item = new()
                {
                    Header = tool.Name,
                    Icon = tool.Face(),
                    InputGestureText = tool.Keys is { } keys ? Shortcut(keys) : string.Empty,
                    IsEnabled = (writable || tool.Always) && (tool.CanRun?.Invoke() ?? true),
                    IsCheckable = false,
                    IsChecked = writable && (tool.IsOn?.Invoke() ?? false)
                };

                if (tool.Menu is { } items)
                {
                    foreach ((string name, Action run, Func<bool> canRun, Func<FrameworkElement>? icon) in items)
                    {
                        MenuItem sub = new() { Header = name, IsEnabled = writable && canRun(), Icon = icon?.Invoke() };
                        sub.Click += (_, _) => Do(run)();
                        item.Items.Add(sub);
                    }
                }
                else
                {
                    item.Click += (_, _) =>
                    {
                        tool.Run();
                        RefreshTools();
                    };
                }

                menu.Items.Add(item);
            }
        }

        menu.IsOpen = true;
    }

    // ------------------------------------------------------------------ tastiera

    /// <summary>Le scorciatoie della tabella, nel foglio. Torna true se ne ha eseguita una.</summary>
    private bool RunShortcut(KeyEventArgs e)
    {
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        ModifierKeys mods = Keyboard.Modifiers;

        if (key == Key.F10 && mods == Alt)
        {
            FocusToolbar();
            return true;
        }

        // Ripeti anche con Ctrl+Maiusc+Z, come in molti editor
        if (key == Key.Z && mods == (Ctrl | Shift))
        {
            if (!Editor.IsReadOnly && (SketchPad.Active is { } pad ? pad.CanRedo : Editor.CanRedo))
            {
                RedoStep();
                RefreshTools();
            }

            return true;
        }

        // tutta la tabella, anche i comandi che stanno in un menu a tendina: le scorciatoie restano
        foreach (Tool tool in _table)
        {
            if (tool.Keys is { } keys && keys.Key == key && keys.Modifiers == mods && tool.Menu is null)
            {
                // lo stato del pulsante si aggiorna a riposo: qui si chiede quello vero di adesso
                if ((!Editor.IsReadOnly || tool.Always) && (tool.CanRun?.Invoke() ?? true))
                {
                    tool.Run();
                    RefreshTools();
                }

                return true;
            }
        }

        return false;
    }

    /// <summary>I segni che si scrivono a inizio riga, seguiti da uno spazio, come in Docs e Notion.</summary>
    private static readonly (string Mark, Look Look)[] Typed =
    [
        ("#", Look.Heading1), ("##", Look.Heading2), ("###", Look.Heading3),
        ("-", Look.Bullet), ("*", Look.Bullet), ("1.", Look.Number), ("[]", Look.Todo), ("[ ]", Look.Todo),
        (">", Look.Quote), ("```", Look.Code)
    ];

    /// <summary>
    /// Spazio dopo un segno a inizio di una riga normale: il segno sparisce e la riga cambia tipo.
    /// Annulla (Ctrl+Z) riporta il segno scritto.
    /// </summary>
    private bool AutoFormat(KeyEventArgs e)
    {
        if (e.Key != Key.Space || Keyboard.Modifiers != ModifierKeys.None || Editor.IsReadOnly || !Editor.Selection.IsEmpty
            || Editor.CaretPosition is not { Paragraph: { } row } caret || row.Parent is TableCell)
        {
            return false;
        }

        string typed = new TextRange(row.ContentStart, caret).Text;

        // "- [ ]" come in Markdown: il trattino ha gia' fatto un elenco, le quadre lo fanno spunta
        if (Looks.Of(row) == Look.Bullet && typed is Looks.Dot + "[]" or Looks.Dot + "[ ]")
        {
            new TextRange(row.ContentStart, caret).Text = string.Empty;
            _commands.SetLook(Look.Todo);
            RefreshTools();
            return true;
        }

        if (Looks.Of(row) != Look.Text)
        {
            return false;
        }

        // "```powershell" e spazio: blocco di codice con la lingua dei colori (una sconosciuta: Automatica)
        if (Fence(typed) is { } language)
        {
            new TextRange(row.ContentStart, caret).Text = string.Empty;
            _commands.ToggleCode(language);
            RefreshTools();
            return true;
        }

        if (Typed.FirstOrDefault(pair => pair.Mark == typed) is not { Mark: not null } hit)
        {
            return false;
        }

        new TextRange(row.ContentStart, caret).Text = string.Empty;

        if (hit.Look == Look.Code)
        {
            _commands.ToggleCode();
        }
        else
        {
            _commands.SetLook(hit.Look);
        }

        RefreshTools();
        return true;
    }

    /// <summary>
    /// "```" seguito da un nome di lingua (lettere, cifre, # + . _ -), come la regola del Mac:
    /// l'id della lingua, vuoto se non la si conosce; null se non e' un recinto con la lingua.
    /// </summary>
    private static string? Fence(string typed)
    {
        if (typed.Length <= 3 || !typed.StartsWith("```", StringComparison.Ordinal))
        {
            return null;
        }

        string name = typed[3..];

        if (!name.All(c => char.IsAsciiLetterOrDigit(c) || c is '#' or '+' or '.' or '_' or '-'))
        {
            return null;
        }

        return Notes.Code.CodeLanguages.FromId(name) is { } language ? Notes.Code.CodeLanguages.Id(language) : string.Empty;
    }

    /// <summary>Alt+F10, come in Word e negli editor web: il primo pulsante attivo prende il fuoco.</summary>
    private void FocusToolbar() =>
        ToolStrip.Children.OfType<StackPanel>().SelectMany(panel => panel.Children.OfType<ButtonBase>())
            .FirstOrDefault(button => button.IsEnabled && button.IsVisible)?.Focus();

    private void OnToolKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Editor.Focus();
            e.Handled = true;
        }
    }

    // ------------------------------------------------------------------ facce dei pulsanti

    private FrameworkElement Glyph(string glyph) => new TextBlock { Text = glyph, Style = (Style)FindResource("FmtGlyph") };

    private FrameworkElement Letters(string text, double size, bool mono = false)
    {
        TextBlock letters = new() { Text = text, Style = (Style)FindResource("FmtText"), FontSize = size };

        if (mono)
        {
            letters.FontFamily = (FontFamily)FindResource("FMono");
        }

        return letters;
    }

    private FrameworkElement Drawn(string data, double thickness = 1.4) =>
        new Path { Style = (Style)FindResource("FmtPath"), Data = Geometry.Parse(data), StrokeThickness = thickness };

    private FrameworkElement Struck() =>
        new TextBlock { Text = "S", Style = (Style)FindResource("FmtText"), TextDecorations = System.Windows.TextDecorations.Strikethrough };

    /// <summary>La "A" del colore del testo, con sotto una barretta a colori.</summary>
    private FrameworkElement Coloured()
    {
        StackPanel face = new() { VerticalAlignment = VerticalAlignment.Center };
        face.Children.Add(new TextBlock { Text = "A", Style = (Style)FindResource("FmtText"), Margin = new Thickness(0, -2, 0, 0) });
        Border bar = new() { Height = 3, Width = 14, CornerRadius = new CornerRadius(1.5), Margin = new Thickness(0, 1, 0, 0) };
        bar.Background = new LinearGradientBrush(
            [new GradientStop(Colors.OrangeRed, 0), new GradientStop(Colors.Gold, 0.35), new GradientStop(Colors.MediumSeaGreen, 0.65), new GradientStop(Colors.DodgerBlue, 1)],
            0);
        face.Children.Add(bar);
        return face;
    }

    private static FrameworkElement Swatch(string token)
    {
        Ellipse dot = new() { Width = 12, Height = 12, StrokeThickness = 1 };
        dot.SetResourceReference(Shape.FillProperty, token);
        dot.SetResourceReference(Shape.StrokeProperty, "Separator");
        return dot;
    }

    private FrameworkElement Marker()
    {
        TextBlock letter = new() { Text = "A", Style = (Style)FindResource("FmtText") };
        letter.SetResourceReference(TextBlock.ForegroundProperty, "HighlightFg");
        Border chip = new() { CornerRadius = new CornerRadius(3), Padding = new Thickness(3, 0, 3, 0), Child = letter };
        chip.SetResourceReference(Border.BackgroundProperty, "Highlight");
        return chip;
    }
}
