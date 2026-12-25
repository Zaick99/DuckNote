using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using DuckNote.Desktop.Ui;
using DuckNote.Notes.Sheets;

namespace DuckNote.Desktop.Pages;

/// <summary>
/// La barra del foglio, nella fascia del titolo della finestra, descritta in una tabella sola
/// (<see cref="Tools"/>): da ogni riga nascono il pulsante (o la voce di un menu a tendina), il
/// tooltip con la scorciatoia e la voce nel menu "Altro" (⋯) quando non c'e' posto.
///
/// L'ordine segue quanto spesso si usa e dove si e':
/// - il foglio: Nuovo foglio, Cerca nel foglio, Cerca in tutti i fogli, sempre a portata;
/// - Annulla e Ripeti;
/// - «Stile», un menu col nome dello stile dove sta il cursore: testo, titoli 1-3, citazione,
///   blocco di codice, togli la formattazione;
/// - i segni sul testo e gli elenchi, diretti perche' si usano di continuo;
/// - «Inserisci», un menu per gli oggetti (tabella, immagine, disegno, grafico, separazione),
///   piu' il collegamento diretto; «Tabella» compare solo col cursore in una tabella.
/// Interruttori che restano premuti dove vale il formato, comandi spenti (non nascosti) quando
/// non si possono usare, mai a capo. Le scorciatoie restano quelle di prima.
/// </summary>
public sealed partial class NotesPage
{
    private sealed record Tool(string Group, string Name, Func<Control> Face, Action Run)
    {
        public string? Keys { get; init; }

        public string? Hint { get; init; }

        /// <summary>Interruttore: acceso dove sta il cursore (null = comando semplice).</summary>
        public Func<JsonNode, bool>? IsOn { get; init; }

        public Func<JsonNode, bool>? CanRun { get; init; }

        /// <summary>Comando con sottomenu: le voci, ognuna con la sua condizione.</summary>
        public IReadOnlyList<(string Name, Action Run, Func<JsonNode, bool> CanRun, Func<Control?>? Icon)>? Menu { get; init; }

        /// <summary>Sta in un menu a tendina della barra («Stile», «Inserisci», «Tabella») invece che da solo.</summary>
        public string? Under { get; init; }

        /// <summary>Il menu a tendina compare solo quando serve (la tabella: col cursore dentro).</summary>
        public Func<JsonNode, bool>? Shown { get; init; }

        /// <summary>Vale anche a nota in sola lettura (cercare, per esempio).</summary>
        public bool Always { get; init; }
    }

    /// <summary>Un menu a tendina della barra: il pulsante, la sua etichetta, le voci.</summary>
    private sealed record Folder(string Name, Button Button, TextBlock Label, List<Tool> Members);

    private readonly StackPanel _strip = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _more = new() { Width = 28, IsVisible = false };
    private readonly List<(Tool Tool, Control Button)> _tools = [];
    private readonly List<Folder> _folders = [];
    private readonly List<(StackPanel Panel, Tool[] Tools)> _groups = [];
    private readonly DockPanel _toolHost = new() { LastChildFill = false, ClipToBounds = true };
    private JsonNode _state = new JsonObject();

    /// <summary>La barra: la finestra la mette nella fascia del titolo.</summary>
    public Control Toolbar => _toolHost;

    private static string Mod => OperatingSystem.IsMacOS() ? "⌘" : "Ctrl+";

    private static string Alt => OperatingSystem.IsMacOS() ? "⌥" : "Alt+";

    private static string Shift => OperatingSystem.IsMacOS() ? "⇧" : L.T("Maiusc+");

    private IReadOnlyList<Tool> Tools() =>
    [
        // con la barra laterale aperta, Nuovo foglio e la ricerca nei fogli stanno gia' li' (+ e lente):
        // nella barra del foglio compaiono quando la barra laterale e' nascosta
        new("pagina", L.T("Nuova pagina"), () => Icon("add"), () => AddSheet())
        {
            Keys = $"{Mod}N", CanRun = _ => !_ws.IsLocked && !_ws.IsDamaged, Shown = _ => !SidebarShown,
            Hint = L.T("Una pagina vuota in fondo alla nota, col cursore sul titolo.")
        },
        new("pagina", L.T("Cerca nella pagina"), () => Icon("search"), () => Command("find"))
        {
            Keys = $"{Mod}F", Always = true, Hint = L.T("Cerca e sostituisci nella pagina aperta. F3 va alla successiva.")
        },
        new("pagina", L.T("Cerca in tutte le pagine"), () => SearchAll(), () => ShowFilter(true))
        {
            Keys = $"{Mod}{Shift}F", Always = true, Shown = _ => !SidebarShown,
            Hint = L.T("Mostra nella barra laterale solo le pagine che contengono le parole cercate.")
        },

        new("storia", L.In("undo", "Annulla"), () => Icon("undo"), () => Command("undo")) { Keys = $"{Mod}Z", CanRun = s => Flag(s, "canUndo") },
        new("storia", L.T("Ripeti"), () => Icon("redo"), () => Command("redo")) { Keys = $"{Mod}Y", CanRun = s => Flag(s, "canRedo") },

        StyleTool(L.T("Testo normale"), "T", 13, "text", $"{Mod}{Alt}0", L.T("Toglie titolo, citazione o codice dalla riga.")),
        StyleTool(L.T("Titolo 1"), "H1", 13, "h1", $"{Mod}{Alt}1", L.T("Oppure scrivi # e uno spazio a inizio riga. Va nell'indice delle pagine.")),
        StyleTool(L.T("Titolo 2"), "H2", 11.5, "h2", $"{Mod}{Alt}2", L.T("Oppure scrivi ## e uno spazio a inizio riga. Va nell'indice delle pagine.")),
        StyleTool(L.T("Titolo 3"), "H3", 10, "h3", $"{Mod}{Alt}3", L.T("Oppure scrivi ### e uno spazio a inizio riga.")),
        StyleTool(L.T("Citazione"), "quote", 0, "quote", OperatingSystem.IsMacOS() ? "⌥⌘4" : $"{Mod}{Shift}Q", L.T("Oppure scrivi > e uno spazio a inizio riga.")),
        new("stile", L.T("Blocco di codice"), () => Icon("code"), () => Command("codeBlock"))
        {
            Under = L.T("Stile"), Keys = $"{Mod}{Alt}C", IsOn = s => Text(s, "look") == "code", Shown = s => !Flag(s, "inTable"),
            Hint = L.T("Maiusc+Invio aggiunge una riga al blocco, Invio torna al testo normale. Oppure scrivi ``` e uno spazio.")
        },
        new("stile", L.T("Togli la formattazione"), () => Icon("clear"), () => Command("clear"))
        {
            Under = L.T("Stile"), Keys = OperatingSystem.IsMacOS() ? L.T("⇧⌘Spazio") : L.F($"{Mod}Spazio"), Shown = s => !Flag(s, "inTable"), Hint = L.T("Toglie segni e tipo di riga dalla selezione.")
        },
        // nelle celle ci sono solo righe di testo: li' al posto di «Stile» c'e' «Tabella»
        TableTool(L.T("Aggiungi riga sopra"), "addRowAbove", outsideHeader: true),
        TableTool(L.T("Aggiungi riga sotto"), "addRow"),
        TableTool(L.T("Aggiungi colonna a sinistra"), "addColumnLeft"),
        TableTool(L.T("Aggiungi colonna a destra"), "addColumn"),
        TableTool(L.T("Togli riga"), "removeRow", outsideHeader: true),
        TableTool(L.T("Togli colonna"), "removeColumn"),

        MarkTool(L.T("Grassetto"), () => Letters("B", 13.5, FontWeight.Bold), "bold", $"{Mod}B"),
        MarkTool(L.T("Corsivo"), () => Letters("I", 13.5, FontWeight.SemiBold, FontStyle.Italic), "italic", $"{Mod}I"),
        MarkTool(L.T("Sottolineato"), () => Letters("U", 13, FontWeight.SemiBold, decorations: TextDecorations.Underline), "underline", $"{Mod}U"),
        MarkTool(L.T("Barrato"), () => Letters("S", 13, FontWeight.SemiBold, decorations: TextDecorations.Strikethrough), "strike", $"{Mod}{Shift}X"),
        MarkTool(L.T("Evidenziato"), () => Marker(), "highlight", OperatingSystem.IsMacOS() ? "⇧⌘H" : $"{Mod}{Alt}H"),
        new("segni", L.T("Colore del testo"), () => Coloured(), () => { })
        {
            Hint = L.T("Sulla selezione, sulla parola sotto il cursore o su quel che scrivi dopo. Segue il tema chiaro o scuro."),
            Menu = [.. ThemeColours.TextColours.Select(colour =>
                (colour.Name, (Action)(() => Command("colour", colour.Token)), (Func<JsonNode, bool>)(_ => true), (Func<Control?>?)(() => Swatch(colour.Token))))]
        },
        MarkTool(L.T("Codice nel testo"), () => Letters("</>", 10, FontWeight.SemiBold, mono: true), "code", $"{Mod}E"),

        ListTool(L.T("Elenco puntato"), "bullet", $"{Mod}{Shift}8", L.T("Maiusc+Invio aggiunge una voce, Invio torna al testo normale. Oppure scrivi - e uno spazio a inizio riga.")),
        ListTool(L.T("Elenco numerato"), "number", $"{Mod}{Shift}7", L.T("Maiusc+Invio aggiunge una voce, Invio torna al testo normale. Oppure scrivi 1. e uno spazio.")),
        ListTool(L.T("Spunte"), "todo", $"{Mod}{Shift}9", L.T("Clic sul quadratino per segnarla fatta. Maiusc+Invio aggiunge una spunta. Oppure scrivi [] e uno spazio.")),

        new("inserisci", L.T("Tabella"), () => Icon("table"), () => Command("table")) { Under = L.T("Inserisci"), CanRun = s => !Flag(s, "inTable") },
        new("inserisci", L.T("Immagine"), () => Icon("image"), PickPicture) { Under = L.T("Inserisci"), Hint = L.T("Anche incollando o trascinando un'immagine nella pagina.") },
        new("inserisci", L.T("Disegno a mano libera"), () => Icon("drawing"), NewDrawing) { Under = L.T("Inserisci") },
        new("inserisci", L.T("Grafico"), () => Icon("chart"), NewChart) { Under = L.T("Inserisci"), Hint = L.T("Una procedura guidata: tipo, dati, aspetto.") },
        new("inserisci", L.T("Separazione"), () => Icon("rule"), () => Command("rule")) { Under = L.T("Inserisci"), Keys = $"{Mod}{Shift}-", Hint = L.T("Oppure scrivi --- e premi Invio.") },
        new("inserisci", L.T("Collegamento"), () => Icon("link"), () => Command("askLink"))
        {
            Keys = $"{Mod}K", IsOn = s => s["link"] is JsonValue,
            Hint = L.T("Sul testo selezionato, o sul collegamento dove sta il cursore per cambiarlo.")
        }
    ];

    private Tool StyleTool(string name, string face, double size, string look, string keys, string hint) =>
        new("stile", name, () => size > 0 ? Letters(face, size, FontWeight.SemiBold) : Icon(face), () => Command("look", look))
        {
            Under = L.T("Stile"), Keys = keys, Hint = hint, IsOn = s => Text(s, "look") == look, Shown = s => !Flag(s, "inTable")
        };

    private Tool ListTool(string name, string look, string keys, string hint) =>
        new("elenchi", name, () => Icon(look), () => Command("look", look))
        {
            Keys = keys, Hint = hint, IsOn = s => Text(s, "look") == look
        };

    private Tool MarkTool(string name, Func<Control> face, string mark, string keys) =>
        new("segni", name, face, () => Command(mark))
        {
            Keys = keys, IsOn = s => s["marks"]?[mark] is JsonValue on && on.GetValue<bool>(),
            Hint = L.T("Senza selezione vale per la parola sotto il cursore, o per quel che scrivi dopo.")
        };

    /// <summary>
    /// Una voce del menu «Tabella». <paramref name="outsideHeader"/>: non nell'intestazione (la
    /// prima riga resta la prima: sopra non si aggiunge, e non si toglie).
    /// </summary>
    private Tool TableTool(string name, string command, bool outsideHeader = false) =>
        new("stile", name, () => Icon("table"), () => Command(command))
        {
            Under = L.T("Tabella"), Shown = s => Flag(s, "inTable"), CanRun = s => Flag(s, "inTable") && !(outsideHeader && Flag(s, "headerRow"))
        };

    /// <summary>Il nome breve dello stile dove sta il cursore, sul pulsante «Stile».</summary>
    private static string StyleName(JsonNode state) => Text(state, "look") switch
    {
        "h1" => L.T("Titolo 1"),
        "h2" => L.T("Titolo 2"),
        "h3" => L.T("Titolo 3"),
        "quote" => L.T("Citazione"),
        "code" => L.T("Codice"),
        _ => L.T("Testo")
    };

    private static bool Flag(JsonNode state, string name) => state[name] is JsonValue value && value.GetValue<bool>();

    private static string? Text(JsonNode state, string name) => state[name] is JsonValue value ? value.GetValue<string>() : null;

    private void Command(string name, string? argument = null)
    {
        Call(argument is null ? $"dn.cmd({Js(name)})" : $"dn.cmd({Js(name)}, {Js(argument)})");

        // il clic sulla barra ha portato la tastiera fuori dal foglio: ci torna, e si continua a
        // scrivere. Il collegamento no: si apre una finestra che la vuole per se'
        if (name != "askLink")
        {
            GiveKeyboard();
        }
    }

    /// <summary>Un foglio nuovo, anche dalla finestra (⌘N, Ctrl+N).</summary>
    public void NewSheet() => AddSheet();

    private bool _sidebarShown = true;

    /// <summary>La barra laterale e' aperta: Nuovo foglio e Cerca nei fogli stanno li', non nella barra.</summary>
    public bool SidebarShown
    {
        get => _sidebarShown;
        set
        {
            _sidebarShown = value;
            ShowState(_state);
            Fit();
        }
    }

    // ------------------------------------------------------------------ costruzione

    private void BuildToolbar()
    {
        string? group = null;
        StackPanel? panel = null;
        List<Tool> members = [];

        foreach (Tool tool in Tools())
        {
            if (tool.Group != group)
            {
                if (panel is not null)
                {
                    _groups.Add((panel, [.. members]));
                }

                panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 1 };

                if (group is not null)
                {
                    Rectangle sep = new() { Width = 1, Height = 18, Margin = new Thickness(5, 0), VerticalAlignment = VerticalAlignment.Center };
                    sep.Bind(Shape.FillProperty, sep.GetResourceObservable("Separator"));
                    panel.Children.Add(sep);
                }

                _strip.Children.Add(panel);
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

            Control button;

            if (tool.IsOn is not null)
            {
                ToggleButton toggle = new() { Content = tool.Face(), Theme = Find("ToolToggle") };
                toggle.Click += (_, _) => Fire(tool, toggle);
                button = toggle;
            }
            else
            {
                Button plain = new() { Content = tool.Face(), Width = 28, Theme = Find("Tool") };
                plain.Click += (_, _) => Fire(tool, plain);
                button = plain;
            }

            ToolTip.SetTip(button, Tip(tool));
            ToolTip.SetShowDelay(button, 450);
            Avalonia.Automation.AutomationProperties.SetName(button, tool.Keys is null ? tool.Name : $"{tool.Name} ({tool.Keys})");
            panel!.Children.Add(button);
            _tools.Add((tool, button));
        }

        if (panel is not null)
        {
            _groups.Add((panel, [.. members]));
        }

        _more.Content = Icon("more");
        _more.Theme = Find("Tool");
        ToolTip.SetTip(_more, L.T("Altri comandi"));
        Avalonia.Automation.AutomationProperties.SetName(_more, L.T("Altri comandi"));
        _more.Click += (_, _) => ShowMore();
        DockPanel.SetDock(_strip, Dock.Left);
        DockPanel.SetDock(_more, Dock.Left);
        _toolHost.Children.Add(_strip);
        _toolHost.Children.Add(_more);
        _toolHost.SizeChanged += (_, _) => Fit();
        ShowState(_state);
    }

    /// <summary>Un menu a tendina: etichetta (lo stile corrente, o il nome) e la freccetta.</summary>
    private Folder MakeFolder(string name, Tool first)
    {
        // «Tabella» compare solo nelle tabelle, al posto di «Stile» e largo uguale
        TextBlock label = new() { Text = name == L.T("Stile") ? L.T("Testo") : name, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
        StackPanel face = new() { Orientation = Orientation.Horizontal, Spacing = 5, Margin = new Thickness(7, 0, 5, 0) };

        if (name != L.T("Stile"))
        {
            face.Children.Add(new Glyph { Kind = name == L.T("Tabella") ? "table" : "add", Width = name == L.T("Tabella") ? 14 : 12, Height = name == L.T("Tabella") ? 14 : 12, VerticalAlignment = VerticalAlignment.Center });
        }

        face.Children.Add(label);

        face.Children.Add(new Glyph { Kind = "down", Width = 9, Height = 9, VerticalAlignment = VerticalAlignment.Center, Opacity = 0.7 });

        // «Stile» ha una larghezza fissa: cambiando riga il pulsante non salta
        Button button = new() { Content = face, Theme = Find("Tool"), MinWidth = name == L.T("Stile") || name == L.T("Tabella") ? 86 : 0, HorizontalContentAlignment = HorizontalAlignment.Left };
        Folder folder = new(name, button, label, [first]);
        button.Click += (_, _) => OpenFolder(folder, button);

        string tip = name switch
        {
            _ when name == L.T("Stile") => L.T("Stile della riga: testo, titoli, citazione, codice"),
            _ when name == L.T("Inserisci") => L.T("Inserisci tabella, immagine, disegno, grafico o separazione"),
            _ => L.T("Tabella: aggiungi o togli righe e colonne")
        };
        ToolTip.SetTip(button, tip);
        ToolTip.SetShowDelay(button, 450);
        Avalonia.Automation.AutomationProperties.SetName(button, name);
        Avalonia.Automation.AutomationProperties.SetHelpText(button, tip);
        return folder;
    }

    private void OpenFolder(Folder folder, Control target)
    {
        ContextMenu menu = new() { Placement = PlacementMode.Bottom };
        bool writable = !ReadOnly;

        foreach (Tool tool in folder.Members)
        {
            bool on = writable && (tool.IsOn?.Invoke(_state) ?? false);
            MenuItem item = new()
            {
                Header = Entry(tool.Name, tool.Keys),
                Icon = on ? new Glyph { Kind = "check", Width = 13, Height = 13 } : tool.Face(),
                IsEnabled = (writable || tool.Always) && (tool.CanRun?.Invoke(_state) ?? true)
            };

            if (on)
            {
                Avalonia.Automation.AutomationProperties.SetName(item, L.F($"{tool.Name}, attivo"));
            }

            item.Click += (_, _) => tool.Run();
            menu.Items.Add(item);

            // nel menu «Stile» il togliere la formattazione sta da solo, in fondo
            if (folder.Name == L.T("Stile") && tool.Name == L.T("Blocco di codice"))
            {
                menu.Items.Add(new Separator());
            }
        }

        menu.Open(target);
    }

    /// <summary>La voce di un menu: il nome a sinistra, la scorciatoia a destra.</summary>
    private static Control Entry(string name, string? keys)
    {
        Grid entry = new() { ColumnDefinitions = new ColumnDefinitions("*,Auto"), MinWidth = 200 };
        entry.Children.Add(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center });

        if (keys is not null)
        {
            TextBlock shortcut = new() { Text = keys, Opacity = 0.6, Margin = new Thickness(24, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(shortcut, 1);
            entry.Children.Add(shortcut);
        }

        return entry;
    }

    private static ControlTheme? Find(string key) => Themes.Of(key);

    private void Fire(Tool tool, Control button)
    {
        if (tool.Menu is { } items)
        {
            if (button is ToggleButton toggle)
            {
                toggle.IsChecked = false;
            }

            ContextMenu menu = new() { Placement = PlacementMode.Bottom };

            foreach ((string name, Action run, Func<JsonNode, bool> canRun, Func<Control?>? icon) in items)
            {
                MenuItem item = new() { Header = name, IsEnabled = !ReadOnly && canRun(_state), Icon = icon?.Invoke() };
                item.Click += (_, _) => run();
                menu.Items.Add(item);
            }

            menu.Open(button);
            return;
        }

        tool.Run();
    }

    private bool ReadOnly => _ws.IsLocked || _ws.IsDamaged || _sheet is null;

    private static object Tip(Tool tool)
    {
        StackPanel tip = new() { MaxWidth = 280, Spacing = 2 };
        tip.Children.Add(new TextBlock { Text = tool.Name, FontWeight = FontWeight.SemiBold });

        if (tool.Keys is { } keys)
        {
            tip.Children.Add(new TextBlock { Text = keys, Opacity = 0.7 });
        }

        if (tool.Hint is { } hint)
        {
            tip.Children.Add(new TextBlock { Text = hint, TextWrapping = TextWrapping.Wrap, Opacity = 0.7, Margin = new Thickness(0, 3, 0, 0) });
        }

        return tip;
    }

    // ------------------------------------------------------------------ stato

    /// <summary>Lo stato che manda l'editor (segni e tipo di riga dove sta il cursore, Annulla possibile...).</summary>
    private void ShowState(JsonNode state)
    {
        _state = state;
        bool writable = !ReadOnly;

        bool reshaped = false;

        foreach ((Tool tool, Control button) in _tools)
        {
            button.IsEnabled = (writable || tool.Always) && (tool.CanRun?.Invoke(state) ?? true);

            if (button is ToggleButton toggle)
            {
                toggle.IsChecked = writable && tool.Menu is null && (tool.IsOn?.Invoke(state) ?? false);
            }

            bool visible = tool.Shown?.Invoke(state) ?? true;

            if (button.IsVisible != visible)
            {
                button.IsVisible = visible;
                reshaped = true;
            }
        }

        foreach (Folder folder in _folders)
        {
            folder.Button.IsEnabled = writable;

            if (folder.Name == L.T("Stile"))
            {
                folder.Label.Text = StyleName(state);
                Avalonia.Automation.AutomationProperties.SetName(folder.Button, L.F($"Stile: {folder.Label.Text}"));
            }

            // «Tabella» c'e' solo col cursore in una tabella
            bool shown = folder.Members[0].Shown?.Invoke(state) ?? true;

            if (folder.Button.IsVisible != shown)
            {
                folder.Button.IsVisible = shown;
                reshaped = true;
            }
        }

        if (reshaped)
        {
            Fit();
        }
    }

    // ------------------------------------------------------------------ niente a capo: il resto in "Altro"

    private void Fit()
    {
        double[] widths = new double[_groups.Count];

        for (int i = 0; i < _groups.Count; i++)
        {
            StackPanel panel = _groups[i].Panel;
            bool shown = panel.IsVisible;
            panel.IsVisible = true;
            panel.Measure(Size.Infinity);
            widths[i] = panel.DesiredSize.Width;
            panel.IsVisible = shown;
        }

        double room = _toolHost.Bounds.Width;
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
            _groups[i].Panel.IsVisible = !full;
            used += full ? 0 : widths[i];
        }

        _more.IsVisible = !all;
    }

    private void ShowMore()
    {
        ContextMenu menu = new() { Placement = PlacementMode.Bottom };
        bool writable = !ReadOnly;

        foreach ((StackPanel panel, Tool[] tools) in _groups.Where(group => !group.Panel.IsVisible))
        {
            if (menu.Items.Count > 0)
            {
                menu.Items.Add(new Separator());
            }

            foreach (Tool tool in tools)
            {
                if (tool.Shown is { } shown && !shown(_state))
                {
                    continue;
                }

                MenuItem item = new()
                {
                    Header = Entry(tool.Name, tool.Keys),
                    Icon = tool.Face(),
                    IsEnabled = (writable || tool.Always) && (tool.CanRun?.Invoke(_state) ?? true)
                };

                if (tool.Menu is { } items)
                {
                    foreach ((string name, Action run, Func<JsonNode, bool> canRun, Func<Control?>? icon) in items)
                    {
                        MenuItem sub = new() { Header = name, IsEnabled = writable && canRun(_state), Icon = icon?.Invoke() };
                        sub.Click += (_, _) => run();
                        item.Items.Add(sub);
                    }
                }
                else
                {
                    item.Click += (_, _) => tool.Run();
                }

                menu.Items.Add(item);
            }
        }

        menu.Open(_more);
    }

    /// <summary>Alt+F10, come in Word: il primo pulsante attivo della barra prende il fuoco.</summary>
    private void FocusToolbar() =>
        _strip.Children.OfType<StackPanel>().SelectMany(panel => panel.Children).Where(child => child is Button or ToggleButton)
            .FirstOrDefault(button => button.IsEnabled && button.IsEffectivelyVisible)?.Focus();

    // ------------------------------------------------------------------ facce dei pulsanti

    private static Control Icon(string name) => new Glyph { Kind = name, Width = 14, Height = 14 };

    /// <summary>La lente con le righe: cerca in tutti i fogli.</summary>
    private static Control SearchAll()
    {
        Grid face = new() { Width = 16, Height = 14 };
        face.Children.Add(new Glyph { Kind = "search", Width = 11, Height = 11, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top });
        face.Children.Add(new Glyph { Kind = "bullet", Width = 8, Height = 8, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom });
        return face;
    }

    private static Control Letters(string text, double size, FontWeight weight, FontStyle style = FontStyle.Normal,
        TextDecorationCollection? decorations = null, bool mono = false)
    {
        TextBlock letters = new()
        {
            Text = text,
            FontSize = size,
            FontWeight = weight,
            FontStyle = style,
            TextDecorations = decorations,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };

        if (mono && Application.Current?.TryFindResource("Mono", out object? family) == true && family is FontFamily font)
        {
            letters.FontFamily = font;
        }

        return letters;
    }

    /// <summary>La "A" del colore del testo, con sotto una barretta a colori.</summary>
    private static Control Coloured()
    {
        StackPanel face = new() { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        face.Children.Add(new TextBlock { Text = "A", FontSize = 12.5, FontWeight = FontWeight.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, -2, 0, 0) });
        face.Children.Add(new Border
        {
            Height = 3,
            Width = 14,
            CornerRadius = new CornerRadius(1.5),
            Margin = new Thickness(0, 1, 0, 0),
            Background = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
                GradientStops =
                {
                    new GradientStop(Colors.OrangeRed, 0), new GradientStop(Colors.Gold, 0.35),
                    new GradientStop(Colors.MediumSeaGreen, 0.65), new GradientStop(Colors.DodgerBlue, 1)
                }
            }
        });
        return face;
    }

    private static Control Swatch(string token)
    {
        Ellipse dot = new() { Width = 12, Height = 12, StrokeThickness = 1 };
        dot.Bind(Shape.FillProperty, dot.GetResourceObservable(token));
        dot.Bind(Shape.StrokeProperty, dot.GetResourceObservable("Separator"));
        return dot;
    }

    private static Control Marker()
    {
        TextBlock letter = new() { Text = "A", FontSize = 12.5, FontWeight = FontWeight.SemiBold };
        letter.Bind(TextBlock.ForegroundProperty, letter.GetResourceObservable("HighlightFg"));
        Border chip = new() { CornerRadius = new CornerRadius(3), Padding = new Thickness(3, 0), Child = letter, VerticalAlignment = VerticalAlignment.Center };
        chip.Bind(Border.BackgroundProperty, chip.GetResourceObservable("Highlight"));
        return chip;
    }
}
