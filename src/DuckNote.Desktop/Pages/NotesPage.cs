using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;
using DuckNote.Desktop.Notes;
using DuckNote.Desktop.Theme;
using DuckNote.Desktop.Ui;
using DuckNote.Notes.Outline;
using DuckNote.Notes.Sheets;

namespace DuckNote.Desktop.Pages;

/// <summary>
/// La nota: il foglio aperto e' un editor web (ProseMirror) in un WebView, a tutta pagina.
/// Questa classe e' il ponte: manda all'editor il foglio, il tema, lo zoom e lo stato degli
/// indirizzi (dn.* via InvokeScript) e ascolta quello che l'editor dice (un messaggio JSON per
/// volta: il foglio cambiato, lo stato della barra, il titolo, il destro, i tasti della finestra).
/// La barra di formattazione e l'indice dei fogli li mette la finestra al loro posto.
/// </summary>
public sealed partial class NotesPage : UserControl, IDuckPage
{
    private readonly Workspace _ws;
    private readonly NativeWebView _web = new() { Focusable = true };
    private readonly Border _paper;
    private readonly DispatcherTimer _sync = new() { Interval = TimeSpan.FromMilliseconds(700) };

    /// <summary>L'indirizzo che si sta ancora scrivendo: non entra in tabella finche' non e' finito.</summary>
    private string? _typing;

    private readonly WebCurtain _curtain;
    private bool _ready;
    private bool _front;
    private Sheet? _sheet;

    /// <summary>Il foglio mandato all'editor e non ancora confermato: i suoi "changed" non contano.</summary>
    private int _loading;

    /// <summary>Le parole di un caricamento precedente a questo non valgono: il testo di quella pagina e' cambiato da fuori.</summary>
    private int _firstGood;

    public NotesPage(Workspace ws)
    {
        _ws = ws;

        _web.EnvironmentRequested += OnEnvironment;
        _web.WebMessageReceived += (_, e) => OnMessage(e.Body);
        _web.NavigationStarted += (_, e) =>
        {
            // il foglio e' la pagina caricata da qui: nessun clic porta altrove
            if (!WebGuard.IsOwnPage(e.Request))
            {
                e.Cancel = true;
            }
        };
        _web.NewWindowRequested += (_, e) => e.Handled = true;

        _curtain = new WebCurtain(_web, "NotePaper");
        _paper = new Border { Child = _web, ClipToBounds = true };
        _paper.Bind(Border.BackgroundProperty, _paper.GetResourceObservable("NotePaper"));
        _paper.Bind(Border.BorderBrushProperty, _paper.GetResourceObservable("Separator"));
        _paper.BorderThickness = new Thickness(0, 1, 0, 0);
        Content = BuildIntervention(_paper);

        _sync.Tick += (_, _) =>
        {
            _sync.Stop();
            _ws.SyncHosts(_typing);
        };

        OutlineTree.Restore(ws.Settings.ClosedOutline, _open);
        ws.NoteReplaced += OnNoteReplaced;
        ws.WorkModeChanged += () =>
        {
            TellSettings();
            RefreshOutline();
        };
        ws.ShelfChanged += () => Dispatcher.UIThread.Post(() => RefreshOutline());
        // la voce del foglio d'intervento fatta, spostata o tolta (anche dal calendario): la fascia lo dice
        ws.CalendarChanged += () => Dispatcher.UIThread.Post(ShowIntervention);
        // un foglio tornato dal cestino: la nota si e' appena riaperta, si mostra lui
        ws.SheetsArrived += id =>
        {
            if (_ws.Book.ById(id) is { } back)
            {
                Wanted?.Invoke();
                _arriving = row => row.IsPage && row.PageId == id;
                Show(back);
                RefreshOutline();
                // le righe nuove hanno un posto solo dopo che la finestra le ha disposte
                Dispatcher.UIThread.Post(() => _rows.Children.FirstOrDefault(child => child.Tag is OutlineRow { IsPage: true } row && row.PageId == id)?.BringIntoView(), DispatcherPriority.Loaded);
            }
        };
        ws.HostsChanged += PushHosts;
        ws.Saved += ShowMeta;
        // chi cita il foglio, i riferimenti interrotti: cambiano coi salvataggi degli altri fogli
        ws.Saved += () => Dispatcher.UIThread.Post(ShowCited);
        Palette.Changed += _ => PushTheme();

        BuildToolbar();
        BuildOutline();

        AttachedToVisualTree += (_, _) =>
        {
            if (!_navigated)
            {
                _navigated = true;
                _web.NavigateToString(PageHtml(), new Uri("https://ducknote.invalid/"));
            }
        };
    }

    private bool _navigated;

    /// <summary>Un clic nell'indice o un foglio nuovo: la finestra deve mostrare questa pagina.</summary>
    public event Action? Wanted;

    /// <summary>Un tasto della finestra premuto mentre si scrive (F9, Ctrl+L...): lo gestisce la finestra.</summary>
    public event Action<string>? WindowKey;

    /// <summary>Serve l'indice dei fogli (la ricerca da tastiera): se la sidebar e' nascosta deve mostrarsi.</summary>
    public event Action? SidebarWanted;

    public void OnShown()
    {
        _front = true;
        _curtain.Drop();

        if (_ready)
        {
            Enter();
            TellSettings();
        }

        RefreshOutline();
        FocusText();
    }

    /// <summary>
    /// Che cosa fa Invio, quanto si aspetta prima di riconoscere un indirizzo e se quelli scritti si
    /// controllano da soli: l'editor lo sa da qui, appena e' pronto e a ogni ritorno sulla nota.
    /// </summary>
    private void TellSettings() =>
        Call(string.Create(CultureInfo.InvariantCulture, $"dn.settle({_ws.Settings.HostDebounceMs});") + $"dn.enter({(_ws.Settings.EnterContinues ? "true" : "false")});dn.checks({(_ws.ChecksByItself ? "true" : "false")})");

    /// <summary>
    /// Un'altra pagina (Rete, Mappa, Impostazioni) e' in primo piano: nell'indice nessun foglio
    /// resta evidenziato, come se fosse aperto.
    /// </summary>
    public void OnHidden()
    {
        _front = false;

        if (_ready)
        {
            Call("dn.hidden()");
        }

        RefreshOutline();
    }

    /// <summary>La vista nativa compare di colpo: la pagina entra da se' (dissolvenza breve) e dice quando si puo' guardare.</summary>
    private void Enter()
    {
        _curtain.Expect();
        // dopo l'impaginazione: la vista ha gia' la sua misura, e il primo disegno la riempie
        Dispatcher.UIThread.Post(() =>
        {
            if (_front)
            {
                Call("dn.shown(true)");
            }
        }, DispatcherPriority.Input);
    }

    /// <summary>Il foglio si vede: l'avvio e' finito, le altre pagine si possono preparare.</summary>
    public event Action? Painted;

    /// <summary>Quando il foglio ha detto qualcosa l'ultima volta (un tasto, un clic, lo scorrimento): Environment.TickCount64.</summary>
    public long LastHeard { get; private set; }

    /// <summary>
    /// Il cursore nel testo. <paramref name="picked"/>: la pagina e' stata appena scelta nella barra
    /// laterale, e finche' non si tocca il testo Canc elimina lei (chiedendo), non la prima lettera.
    /// </summary>
    public void FocusText(bool picked = false)
    {
        GiveKeyboard();
        Call(picked ? "dn.focus(true)" : "dn.focus()");
    }

    /// <summary>
    /// La tastiera al WebView, davvero: il WebView passa il fuoco al controllo nativo (WKWebView,
    /// WebKitGTK) solo quando lo riceve. Se per Avalonia ce l'ha gia' (un clic su un pulsante che
    /// non prende il fuoco lo lascia li') non succederebbe nulla: prima lo si toglie.
    /// </summary>
    private void GiveKeyboard()
    {
        if (TopLevel.GetTopLevel(this)?.FocusManager is { } focus && ReferenceEquals(focus.GetFocusedElement(), _web))
        {
            // Avalonia 12 non ha ClearFocus: il fuoco a nessuno si chiede cosi'
            focus.Focus(null!, NavigationMethod.Unspecified, KeyModifiers.None);
        }

        _web.Focus();
        NativeFocus.Give(_web);
    }

    // ------------------------------------------------------------------ la pagina dell'editor

    private static string PageHtml()
    {
        string Resource(string name)
        {
            using Stream? stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name);
            return stream is null ? string.Empty : new StreamReader(stream).ReadToEnd();
        }

        string art = string.Empty;

        try
        {
            using Stream image = AssetLoader.Open(new Uri("avares://DuckNote/Assets/art/empty_note.png"));
            using MemoryStream copy = new();
            image.CopyTo(copy);
            art = "data:image/png;base64," + Convert.ToBase64String(copy.ToArray());
        }
        catch (Exception problem) when (problem is IOException or FileNotFoundException)
        {
            // l'invito della pagina vuota resta senza disegno
        }

        DuckNote.Notes.WebBoot boot = new(Palette.Css(), Palette.Effective == "dark");
        return boot.Head() +
               "<style>" + Resource("editor.css") + "</style>" +
               $"<style>:root{{--empty-art:url({art})}}</style></head><body>" +
               boot.Script(Resource("editor.js")) + "</body></html>";
    }

    /// <summary>
    /// Niente della nota resta su disco per colpa del motore web: niente cache, niente archivi
    /// persistenti (la nota cifrata resta cifrata anche li').
    /// </summary>
    internal static void OnEnvironment(object? sender, WebViewEnvironmentRequestedEventArgs e)
    {
        e.EnableDevTools = false;

        switch (e)
        {
            case AppleWKWebViewEnvironmentRequestedEventArgs apple:
                apple.NonPersistentDataStore = true;
                apple.ApplicationNameForUserAgent = "DuckNote";
                break;

            case GtkWebViewEnvironmentRequestedEventArgs gtk:
                gtk.EphemeralDataManager = true;
                gtk.DisableCache = true;
                break;

            case WindowsWebView2EnvironmentRequestedEventArgs edge:
                edge.IsInPrivateModeEnabled = true;
                break;
        }
    }

    // ------------------------------------------------------------------ verso l'editor

    /// <summary>Uno script nell'editor, quando c'e'; gli errori dell'editor non fermano la finestra.</summary>
    private async void Call(string script)
    {
        if (!_ready)
        {
            return;
        }

        try
        {
            await _web.InvokeScript(script);
        }
        catch (Exception problem)
        {
            // qualunque sia: da un «async void» arriverebbe dritto al sistema, e l'app si chiuderebbe
            System.Diagnostics.Debug.WriteLine($"editor: {problem.Message}");
        }
    }

    private async Task<string?> Ask(string script)
    {
        if (!_ready)
        {
            return null;
        }

        try
        {
            return await _web.InvokeScript(script);
        }
        catch (Exception problem)
        {
            System.Diagnostics.Debug.WriteLine($"editor: {problem.Message}");
            return null;
        }
    }

    private static string Js(object? value) => JsonSerializer.Serialize(value);

    private void PushTheme() =>
        Call($"dn.theme({Js(Palette.Css())}, {Js(Palette.Effective == "dark")})");

    private void PushZoom() => Call($"dn.zoom({_ws.Settings.EditorZoom})");

    private void PushHosts()
    {
        Call($"dn.hosts({Js(_ws.HostStates())}, {Js(_ws.Session.Hidden)})");
    }

    /// <summary>Un foglio nell'editor: documento, titolo, riga di dati, e i byte dei suoi riquadri.</summary>
    private void Load(Sheet? sheet, bool focus = true)
    {
        _sheet = sheet;
        _ws.CurrentSheet = sheet;
        ShowIntervention();

        if (sheet is not null)
        {
            _ws.VisitSheet(sheet.Id);
        }

        if (sheet is null || !_ready)
        {
            return;
        }

        _loading++;
        string doc = SheetJson.ToJson(sheet.Doc).ToJsonString();
        string options = Js(new Dictionary<string, object?>
        {
            ["id"] = sheet.Id,
            ["turn"] = _loading,
            ["title"] = sheet.Name,
            ["meta"] = MetaLine(sheet),
            ["readonly"] = _ws.IsDamaged || _ws.IsLocked,
            ["focus"] = focus && _front,
            ["hosts"] = new { states = _ws.HostStates(), hidden = _ws.Session.Hidden },
            ["settleMs"] = _ws.Settings.HostDebounceMs
        });
        _typing = null;

        if (focus && _front)
        {
            // il fuoco dentro alla pagina non basta: la tastiera deve arrivare al WebView
            GiveKeyboard();
        }

        Call($"dn.load({doc}, {options})");
        PushInsets(sheet);
        RefreshOutline();
    }

    private void OnNoteReplaced()
    {
        OutlineTree.Restore(_ws.Settings.ClosedOutline, _open);
        // la pagina che si guardava resta quella (la nota puo' essersi riaperta con quello che ha
        // scritto un altro computer); se il suo testo e' un altro, l'editor non ci torna sopra
        Sheet? old = _sheet;
        Sheet? next = _ws.IsLocked ? null : _ws.Book.ById(old?.Id ?? string.Empty) ?? _ws.LastSheet;
        bool same = old is not null && next is not null && old.Id == next.Id;
        bool other = same && !JsonNode.DeepEquals(SheetJson.ToJson(old!.Doc), SheetJson.ToJson(next!.Doc));
        Load(next, focus: same && _front && _web.IsKeyboardFocusWithin);

        if (other || !same)
        {
            _firstGood = _loading;
        }

        if (_ws.IsLocked)
        {
            Call("dn.clear()");
        }

        RefreshOutline();
    }

    /// <summary>La nota si chiude a chiave: via tutto dall'editor, subito.</summary>
    public void Forget()
    {
        _sheet = null;
        Call("dn.clear()");
    }

    /// <summary>Il foglio com'e' adesso nell'editor, prima di salvare per chiudere o bloccare.</summary>
    public async Task Flush()
    {
        if (_sheet is null || _ws.IsLocked)
        {
            return;
        }

        if (await Ask("dn.now()") is { Length: > 4 } raw)
        {
            // InvokeScript restituisce il valore come JSON: una stringa JSON dentro una stringa
            string json = raw.StartsWith('"') ? JsonSerializer.Deserialize<string>(raw) ?? string.Empty : raw;

            if (JsonNode.Parse(json) is { } now && now["doc"] is { } node && Said(now) is { } sheet)
            {
                Take(sheet, node);
            }
        }
    }

    private string MetaLine(Sheet sheet)
    {
        int words = sheet.Doc.Words();
        int place = _ws.Book.IndexOf(sheet) + 1;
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

        return string.Join("  ·  ", meta);
    }

    private void ShowMeta()
    {
        if (_sheet is { } sheet)
        {
            Call($"dn.meta({Js(MetaLine(sheet))})");
        }
    }

    // ------------------------------------------------------------------ dall'editor

    private void OnMessage(string? body)
    {
        LastHeard = Environment.TickCount64;

        if (!WebGuard.IsReadable(body))
        {
            return;
        }

        JsonNode? message;

        try
        {
            message = JsonNode.Parse(body);
        }
        catch (JsonException)
        {
            return;
        }

        if (message is null)
        {
            return;
        }

        string? type = message["t"]?.GetValue<string>();
        JsonNode? doc = message["doc"];

        switch (type)
        {
            case "ready":
                _ready = true;
                PushTheme();
                PushZoom();
                TellSettings();
                Call("dn.hidden()");
                Load(_sheet ?? _ws.LastSheet, focus: _front);

                if (_front)
                {
                    Enter();
                }

                break;

            case "painted":
                if (_front)
                {
                    _curtain.Lift();
                    Painted?.Invoke();
                }

                break;

            case "changed" when doc is not null && Said(message) is { } sheet:
                if (ReferenceEquals(sheet, _sheet))
                {
                    _typing = message["typing"] is JsonValue word ? word.GetValue<string>() : null;
                }

                Take(sheet, doc);
                break;

            case "settled":
                // la parola sotto al cursore e' diventata un indirizzo: in tabella e al controllo
                _typing = null;
                _sync.Stop();
                _ws.SyncHosts();
                break;

            case "state":
                ShowState(message);
                break;

            case "title" when Said(message) is { } named:
                Rename(named, message["text"]?.GetValue<string>() ?? string.Empty);
                break;

            case "open":
                Open(message["href"]?.GetValue<string>());
                break;

            case "context":
                ShowContext(message);
                break;

            case "askLink":
                AskLink(message["href"]?.GetValue<string>() ?? string.Empty, message["text"]?.GetValue<string>() ?? string.Empty);
                break;

            case "enterEnds" when !_ws.Settings.EnterExplained:
                // la prima volta che Invio chiude un elenco o un blocco di codice
                _ws.Settings.EnterExplained = true;
                _ws.Settings.Save();
                _ws.Say(L.F($"Invio finisce l'elenco o il codice, {(OperatingSystem.IsMacOS() ? "⇧↩" : L.T("Maiusc+Invio"))} lo continua. Si sceglie in Impostazioni › Scrittura."));
                break;

            case "insetEdit":
                EditChart(message["id"]?.GetValue<string>());
                break;

            case "insetBytes":
                KeepDrawing(message["id"]?.GetValue<string>(), message["text"]?.GetValue<string>());
                break;

            case "pasteImage":
                PasteImage(message["dataUrl"]?.GetValue<string>());
                break;

            case "key":
                OnWindowKey(message["key"]?.GetValue<string>() ?? string.Empty);
                break;

            case "activity":
                _ws.Activity();
                break;

            case "copy":
                CopyCode(message["text"]?.GetValue<string>() ?? string.Empty, message["label"]?.GetValue<string>());
                break;

            case "codeDropped":
                _ws.Say(L.F($"Il blocco di codice è stato eliminato. {Mod}Z lo rimette."));
                break;
        }
    }

    /// <summary>
    /// Di quale pagina parla l'editor: lo dice lui, perche' le ultime parole di una pagina possono
    /// arrivare quando la finestra e' gia' passata a un'altra.
    /// </summary>
    private Sheet? Said(JsonNode message) =>
        message["turn"] is JsonValue turn && turn.GetValue<int>() < _firstGood ? null
        : message["page"] is JsonValue page && page.GetValue<string>() is { Length: > 0 } id ? _ws.Book.ById(id)
        : _sheet;

    private void Take(Sheet sheet, JsonNode doc)
    {
        if (_ws.IsLocked || _ws.IsDamaged)
        {
            return;
        }

        SheetDoc next = SheetJson.FromJson(doc);
        _ws.Update(sheet, next);

        // gli indirizzi si allineano a riposo, i titoli dell'indice subito
        _sync.Stop();
        _sync.Start();
        RefreshOutline();
        ShowMeta();
    }

    private void Rename(Sheet sheet, string title)
    {
        string wanted = DuckNote.Notes.Notebook.PageIds.Clean(title);

        if (wanted == sheet.Name)
        {
            return;
        }

        sheet.Name = wanted;
        _ws.Touch();
        RefreshOutline();
    }

    private void Open(string? href)
    {
        if (href is null || OpenInternal(href) || !Uri.TryCreate(href, UriKind.Absolute, out Uri? uri))
        {
            return;
        }

        if (!DuckNote.Notes.Links.WebAddress.Safe(uri))
        {
            _ws.Say(L.F($"Collegamento non aperto: lo schema {uri.Scheme} non è fra quelli ammessi."));
            return;
        }

        _ = TopLevel.GetTopLevel(this)?.Launcher.LaunchUriAsync(uri);
    }

    private void OnWindowKey(string key)
    {
        switch (key)
        {
            case "zoomIn":
                Zoom(_ws.Settings.EditorZoom + 10);
                break;
            case "zoomOut":
                Zoom(_ws.Settings.EditorZoom - 10);
                break;
            case "zoomReset":
                Zoom(100);
                break;
            case "searchSheets":
                ShowFilter(true);
                break;
            case "newSheet":
                AddSheet();
                break;
            case "dropSheet" when _sheet is { } sheet && !_ws.IsLocked && !_ws.IsDamaged:
                DropSheet(sheet.Id);
                break;
            case "toolbar":
                FocusToolbar();
                break;
            default:
                WindowKey?.Invoke(key);
                break;
        }
    }

    private void Zoom(int percent)
    {
        _ws.Settings.EditorZoom = Math.Clamp(percent, 50, 300);
        _ = _ws.Settings.SaveAside();
        PushZoom();
        ShowMeta();
    }

    /// <summary>Una tabella di risultati portata nella pagina aperta, in fondo.</summary>
    public void InsertTable(IReadOnlyList<string> header, IReadOnlyList<IReadOnlyList<string>> rows)
    {
        if (_sheet is not { } sheet || _ws.IsLocked)
        {
            return;
        }

        // con l'editor pronto la tabella la mette lui: un passo di Annulla, niente foglio ricaricato
        if (_ready && ReferenceEquals(sheet, _ws.CurrentSheet))
        {
            Call($"dn.insertRows({Js(header)},{Js(rows)})");
            _ws.Say(L.F(CultureInfo.CurrentCulture, $"Tabella di {rows.Count} host aggiunta alla pagina «{sheet.Title}»."));
            return;
        }

        List<IReadOnlyList<IReadOnlyList<SheetLine>>> table =
        [
            [.. header.Select(cell => (IReadOnlyList<SheetLine>)[SheetLine.Of(LineKind.Text, cell)])],
            .. rows.Select(row => (IReadOnlyList<IReadOnlyList<SheetLine>>)[.. header.Select((_, i) => (IReadOnlyList<SheetLine>)[SheetLine.Of(LineKind.Text, i < row.Count ? row[i] : string.Empty)])])
        ];

        SheetDoc doc = new();
        doc.Blocks.AddRange(sheet.Doc.Blocks);
        doc.Blocks.Add(new SheetTable(table));
        doc.Blocks.Add(SheetLine.Empty());
        _ws.Update(sheet, doc);
        Load(sheet);
        _ws.Say(L.F(CultureInfo.CurrentCulture, $"Tabella di {rows.Count} host aggiunta alla pagina «{sheet.Title}»."));
    }

    private static Control Label(string text, string token = "LabelSecondary", double size = 12)
    {
        TextBlock block = new() { Text = text, FontSize = size, VerticalAlignment = VerticalAlignment.Center };
        block.Bind(TextBlock.ForegroundProperty, block.GetResourceObservable(token));
        return block;
    }
}

/// <summary>Una pagina della finestra: sa quando e' in primo piano.</summary>
public interface IDuckPage
{
    void OnShown();

    void OnHidden();
}
