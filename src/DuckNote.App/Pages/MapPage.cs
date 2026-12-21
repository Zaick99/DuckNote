using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using DuckNote.App.Scanning;
using DuckNote.App.Theme;
using DuckNote.App.Ui;
using DuckNote.Notes.Scanning;
using DuckNote.Notes.Settings;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Microsoft.Win32;
using MapWeb = DuckNote.Notes.Maps.MapPage;

namespace DuckNote.App.Pages;

/// <summary>
/// La mappa della rete: la pagina web della mappa (DuckNote.Notes/Web, la stessa del Mac) in un WebView2.
/// La finestra di DuckNote e' trasparente (angoli tondi, vetro): un WebView2 classico, che e' una
/// finestra figlia, li' dentro non si vedrebbe. Il controllo "di composizione" invece disegna
/// dentro WPF, e ci si possono mettere sopra avvisi e menu. La pagina si serve da memoria su un
/// indirizzo che non esiste (ducknote.invalid): niente file su disco, niente rete; il profilo
/// del WebView e' privato (InPrivate), cosi' della mappa non resta nulla fuori dalla nota.
/// </summary>
public sealed class MapPage : UserControl, IDuckPage
{
    private const string Address = "https://ducknote.invalid/mappa";

    private readonly Workspace _ws;
    private readonly SafeWebView _web = new() { Focusable = true };
    private readonly Border _missing;
    private readonly TextBlock _missingTitle = new();
    private readonly TextBlock _missingText = new();
    private readonly DispatcherTimer _hosts = new() { Interval = TimeSpan.FromMilliseconds(400) };

    private bool _starting;
    private bool _ready;
    private bool _front;

    public MapPage(Workspace ws)
    {
        _ws = ws;
        _web.CreationProperties = new CoreWebView2CreationProperties
        {
            // il motore del WebView ha bisogno di una cartella sua anche in privato: fuori dai
            // dati di DuckNote e fuori dalla cartella del programma (che puo' essere in sola lettura)
            UserDataFolder = AppPaths.WebEngine,
            IsInPrivateModeEnabled = true,
            Language = "it-IT"
        };
        _web.SetResourceReference(BackgroundProperty, "BgContent");

        _missing = Missing();
        _web.Failed += ShowMissing;
        Grid root = new();
        root.Children.Add(_web);
        root.Children.Add(_missing);
        Content = root;
        SetResourceReference(BackgroundProperty, "BgContent");

        _hosts.Tick += (_, _) =>
        {
            _hosts.Stop();
            PushHosts();
        };

        ws.NoteReplaced += () => Dispatcher.BeginInvoke(() => Load(focus: false));
        ws.WorkModeChanged += () =>
        {
            if (_ready)
            {
                Dispatcher.BeginInvoke(() => Call($"dm.automatic({(_ws.AutomaticAllowed ? "true" : "false")})"));
            }
        };
        ws.AccessChanged += () => Dispatcher.BeginInvoke(PushAccess);
        ws.CalendarChanged += () => Dispatcher.BeginInvoke(PushInterventions);
        // un accesso rinominato: gli apparati della pagina che lo usavano prendono il nome nuovo
        ws.AccessRenamed += (from, to) => Dispatcher.BeginInvoke(() =>
        {
            if (_ready && !_ws.IsLocked)
            {
                Call($"dm.accessRenamed({Js(from)}, {Js(to)})");
            }
        });
        ws.SnmpDefaultChanged += () => Dispatcher.BeginInvoke(PushAccess);
        ws.HostsChanged += () =>
        {
            if (!_hosts.IsEnabled)
            {
                _hosts.Start();
            }
        };
        ThemeManager.Changed += _ => PushTheme();

        Loaded += async (_, _) => await Start();
    }

    /// <summary>Un tasto della finestra premuto sulla mappa (F9, Ctrl+L...): lo gestisce la finestra.</summary>
    public event Action<string>? WindowKey;

    /// <summary>La mappa chiede la pagina Rete (per analizzare, o per vedere un host).</summary>
    public event Action<string?>? NetworkWanted;

    /// <summary>"Promemoria" sulla scheda di un apparato: una voce nuova del calendario legata a lui.</summary>
    public event Action<object>? ReminderWanted;

    /// <summary>«Apri intervento» dalla scheda di un apparato: il foglio da modello, legato a lui.</summary>
    public event Action<DuckNote.Notes.Calendar.AgendaLink>? InterventionWanted;

    /// <summary>Un foglio d'intervento scelto nella scheda di un apparato.</summary>
    public event Action<string>? SheetWanted;

    /// <summary>Un apparato chiesto prima che la pagina fosse pronta.</summary>
    private string? _reveal;

    /// <summary>Un apparato (identificativo o indirizzo) al centro e scelto, anche su un'altra mappa: dal calendario.</summary>
    public void Reveal(string what)
    {
        if (_ready)
        {
            Call($"dm.reveal({Js(what)})");
        }
        else
        {
            _reveal = what;
        }
    }

    /// <summary>I fogli degli interventi (uno nuovo, uno concluso, un foglio rinominato) nella scheda degli apparati.</summary>
    private void PushInterventions()
    {
        if (_ready && !_ws.IsLocked)
        {
            Call($"dm.interventions({Js(_ws.InterventionList())})");
        }
    }

    /// <summary>Una mappa per id (dalla palette dei comandi).</summary>
    public void OpenMap(string id)
    {
        if (_ready)
        {
            Call($"dm.openMap({Js(id)})");
        }
    }

    public void OnShown()
    {
        _front = true;

        if (_ready)
        {
            // la pagina la fa entrare gia' la finestra (Fx.PageIn): qui solo l'onda, se aspettava
            Call("dm.shown(false)");
            PushHosts();
            PushInterventions();
            _web.Focus();
            Call("dm.focus()");
        }
        else if (!_starting && IsLoaded && _web.Problem is null)
        {
            // il motore non c'e' (non e' ancora partito, o si e' fermato): riparte
            _ = Start();
        }
    }

    public void OnHidden()
    {
        _front = false;

        if (_ready)
        {
            Call("dm.hidden()");
        }
    }

    // ------------------------------------------------------------------ il WebView

    private async Task Start()
    {
        if (_starting || _web.Problem is not null)
        {
            return;
        }

        _starting = true;

        try
        {
            await _web.EnsureCoreWebView2Async();
        }
        catch (Exception problem) when (SafeWebView.IsEngineProblem(problem) || problem is IOException or UnauthorizedAccessException)
        {
            _starting = false;
            ShowMissing(problem);
            return;
        }

        CoreWebView2 core = _web.CoreWebView2;
        CoreWebView2Settings settings = core.Settings;
        settings.AreDevToolsEnabled = false;
        settings.AreDefaultContextMenusEnabled = false;
        settings.AreDefaultScriptDialogsEnabled = false;
        settings.IsStatusBarEnabled = false;
        settings.IsZoomControlEnabled = false;
        settings.IsPinchZoomEnabled = false;
        settings.IsSwipeNavigationEnabled = false;
        settings.AreBrowserAcceleratorKeysEnabled = false;
        settings.AreHostObjectsAllowed = false;
        settings.IsGeneralAutofillEnabled = false;
        settings.IsPasswordAutosaveEnabled = false;
        settings.IsWebMessageEnabled = true;

        // la pagina arriva da memoria; tutto il resto della rete e' chiuso
        core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
        core.WebResourceRequested += (_, e) =>
        {
            e.Response = e.Request.Uri.Equals(Address, StringComparison.Ordinal)
                ? core.Environment.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes(PageHtml())), 200, "OK", "Content-Type: text/html; charset=utf-8")
                : core.Environment.CreateWebResourceResponse(null, 404, "Not Found", string.Empty);
        };
        core.NavigationStarting += (_, e) =>
        {
            if (!e.Uri.Equals(Address, StringComparison.Ordinal))
            {
                e.Cancel = true;
            }
        };
        core.NewWindowRequested += (_, e) => e.Handled = true;
        core.WebMessageReceived += (_, e) =>
        {
            // un messaggio piu' grosso di qualunque mappa o calendario non e' della pagina
            string? body = e.TryGetWebMessageAsString();

            if (body is { Length: > 0 and <= 32 * 1024 * 1024 })
            {
                OnMessage(body);
            }
        };
        core.ProcessFailed += (_, _) => Dispatcher.BeginInvoke(() =>
        {
            // il motore si e' fermato: si ricarica la pagina, la mappa e' al sicuro nella nota
            _ready = false;
            _web.CoreWebView2?.Navigate(Address);
        });

        core.Navigate(Address);
    }

    private static string PageHtml()
    {
        byte[]? art = null;

        try
        {
            using Stream? image = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/art/network.png"))?.Stream;

            if (image is not null)
            {
                using MemoryStream copy = new();
                image.CopyTo(copy);
                art = copy.ToArray();
            }
        }
        catch (IOException)
        {
            // la mappa vuota resta senza disegno
        }

        return MapWeb.Html(art);
    }

    /// <summary>Senza il motore WebView2 (Windows vecchi o ridotti) la mappa dice cosa manca, invece di fermare la finestra.</summary>
    private Border Missing()
    {
        _missingTitle.FontSize = 17;
        _missingTitle.FontWeight = FontWeights.Bold;
        _missingTitle.TextAlignment = TextAlignment.Center;
        _missingTitle.SetResourceReference(TextBlock.ForegroundProperty, "Label");
        _missingText.TextWrapping = TextWrapping.Wrap;
        _missingText.TextAlignment = TextAlignment.Center;
        _missingText.Margin = new Thickness(0, 8, 0, 0);
        _missingText.MaxWidth = 460;
        _missingText.SetResourceReference(TextBlock.ForegroundProperty, "LabelSecondary");

        return new Border
        {
            Visibility = Visibility.Collapsed,
            Child = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Children = { _missingTitle, _missingText } }
        };
    }

    private void ShowMissing(Exception problem)
    {
        if (problem is WebView2RuntimeNotFoundException)
        {
            _missingTitle.Text = "Per la mappa serve Microsoft Edge WebView2";
            _missingText.Text = "È già in Windows 10 e 11 aggiornati. Se manca si installa gratis da Microsoft (\"WebView2 Runtime\"); poi riapri DuckNote. Il resto di DuckNote funziona anche senza.";
        }
        else
        {
            _missingTitle.Text = "La mappa non è partita";
            _missingText.Text = $"Il motore della pagina (WebView2) ha dato un errore: {problem.Message} Aggiorna Windows e WebView2 Runtime, poi riapri DuckNote. Il resto di DuckNote funziona anche senza; la mappa salvata nella nota resta com'è.";
        }

        _ready = false;
        _web.Visibility = Visibility.Collapsed;
        _missing.Visibility = Visibility.Visible;
    }

    // ------------------------------------------------------------------ verso la pagina

    private async void Call(string script)
    {
        if (!_ready || Core() is not { } core)
        {
            return;
        }

        try
        {
            await core.ExecuteScriptAsync(script);
        }
        catch (Exception problem) when (problem is InvalidOperationException or ObjectDisposedException or System.Runtime.InteropServices.COMException)
        {
            System.Diagnostics.Debug.WriteLine($"mappa: {problem.Message}");
        }
    }

    private static string Js(object? value) => JsonSerializer.Serialize(value);

    /// <summary>Un testo corto dalla pagina (il nome di un accesso, un MAC): stringa, al massimo 64 caratteri; vuoto altrimenti.</summary>
    private static string Short(JsonNode? node)
    {
        string text = node is JsonValue value && value.TryGetValue(out string? found) ? found ?? string.Empty : string.Empty;
        return text.Length <= 64 ? text.Trim() : string.Empty;
    }

    /// <summary>
    /// Una lettura chiesta dalla pagina, con l'accesso dell'apparato: quello scelto sulla scheda,
    /// quello che copre il suo indirizzo, o l'SNMP predefinito delle Impostazioni (SNMP v1, v2c, v3 o
    /// l'API UniFi e MikroTik). Il modello scritto nella scheda aiuta chi non dice il suo, il MAC
    /// trova l'apparato fra quelli della console. La risposta torna con dm.snmp; se per lo stesso
    /// apparato ce n'e' gia' una in corso, la pagina riceve quella. seen: le console della mappa
    /// (accesso e indirizzo) a cui chiedere un apparato in «Automatico» che in SNMP non risponde.
    /// </summary>
    private async void ReadSnmp(string host, string model, string access, string mac, IReadOnlyList<(string Access, string Host)> seen)
    {
        if (_ws.IsLocked)
        {
            return;
        }

        try
        {
            DuckNote.Scan.Api.DeviceAccess how = DuckNote.Notes.Settings.AccessProfiles.Resolve(_ws.Settings, access, host);
            // «Automatico» in SNMP: se l'apparato non risponde, lo si chiede alle console UniFi (Impostazioni e mappa)
            IReadOnlyList<DuckNote.Scan.Api.ApiAccess> consoles = DuckNote.Notes.Settings.AccessProfiles.Consoles(_ws.Settings, access, how, seen);
            Dictionary<string, object?>? report = await _ws.Snmp.ReadAsync(host, how, model, mac, consoles);
            if (report is not null && !_ws.IsLocked)
            {
                Call($"dm.snmp({Js(host)}, {Js(report)})");
            }
        }
        catch (Exception problem) when (problem is System.Net.Sockets.SocketException or InvalidOperationException or IOException or System.Net.Http.HttpRequestException)
        {
            _ws.Say($"Lettura di {host} non riuscita: {problem.Message}");
        }
    }

    /// <summary>
    /// L'esplorazione chiesta dalla scheda di un apparato: ogni apparato letto arriva alla pagina con
    /// dm.snmp appena c'e', il giro con dm.snmpExplore; alla fine la pagina propone cosa aggiungere.
    /// Da una console UniFi con l'API arrivano tutti i suoi apparati; altrimenti si va a cascata coi
    /// vicini, ognuno col suo accesso. Le letture passano dal thread dell'interfaccia (Progress)
    /// nell'ordine in cui arrivano. Se intanto la mappa non e' davanti, alla fine c'e' un avviso.
    /// </summary>
    private async void ExploreSnmp(string host, string model, string access, string mac)
    {
        if (_ws.IsLocked)
        {
            return;
        }

        Progress<DuckNote.Scan.Snmp.SnmpExploreStep> progress = new(step =>
        {
            if (_ws.IsLocked)
            {
                return;
            }

            if (step.Report is { } report)
            {
                Dictionary<string, object?> feed = MapFeed.Snmp(step.Address, report);
                Call($"dm.snmp({Js(step.Address)}, {Js(feed)})");
                // l'apparato di partenza scritto per nome: la sua scheda trova la lettura col suo indirizzo
                if (step.Seed && !string.Equals(host.Trim(), step.Address, StringComparison.OrdinalIgnoreCase))
                {
                    Call($"dm.snmp({Js(host.Trim())}, {Js(feed)})");
                }
            }

            Call($"dm.snmpExplore({Js(MapFeed.ExploreStep(host, step, _ws.Session.VendorLookup))})");
        });

        // gli accessi di adesso, copiati: l'esplorazione li usa fuori dal thread dell'interfaccia
        List<DuckNote.Notes.Settings.AccessProfile> profiles = [.. _ws.Settings.AccessProfiles.Select(one => one.Copy())];
        DuckNote.Scan.Snmp.SnmpCredentials fallback = _ws.Settings.ToSnmpCredentials();
        DuckNote.Scan.Api.DeviceAccess AccessFor(string? chosen, string address) =>
            DuckNote.Notes.Settings.AccessProfiles.For(profiles, chosen, address)?.ToDeviceAccess() ?? DuckNote.Scan.Api.DeviceAccess.Of(fallback);

        try
        {
            DuckNote.Scan.Snmp.SnmpExploreResult? result = await _ws.Snmp.ExploreAsync(host, AccessFor(access, host), address => AccessFor(null, address), model, mac, progress);
            if (!_ws.IsLocked)
            {
                Call($"dm.snmpExplore({Js(MapFeed.ExploreDone(host, result))})");
                Announce(host, result);
            }
        }
        catch (Exception problem) when (problem is System.Net.Sockets.SocketException or InvalidOperationException or IOException or System.Net.Http.HttpRequestException)
        {
            _ws.Say($"Esplorazione da {host} non riuscita: {problem.Message}");
            if (!_ws.IsLocked)
            {
                Call($"dm.snmpExplore({Js(MapFeed.ExploreDone(host, null, failed: true))})");
            }
        }
    }

    /// <summary>
    /// La fine di un'esplorazione mentre la mappa non e' davanti: un avviso con quanti apparati ha
    /// letto; un clic riporta alla mappa, sull'apparato da cui si e' partiti.
    /// </summary>
    private void Announce(string host, DuckNote.Scan.Snmp.SnmpExploreResult? result)
    {
        if (_front || result is null)
        {
            return;
        }

        if (result.Read.Count == 0)
        {
            Toast.Warning("Esplorazione finita", $"Da {host} non ha risposto nessun apparato: controlla l'accesso nella sua scheda.", () => ShowWanted?.Invoke(host), tab: "Mappa");
            return;
        }

        string read = result.Read.Count == 1 ? "1 apparato letto" : $"{result.Read.Count} apparati letti";
        string silent = result.Silent switch { 0 => string.Empty, 1 => ", 1 senza risposta", _ => $", {result.Silent} senza risposta" };
        Toast.Success("Esplorazione finita", $"Da {host}: {read}{silent}. Le proposte sono nella scheda dell'apparato.", () => ShowWanted?.Invoke(host), tab: "Mappa");
    }

    /// <summary>
    /// Gli accessi delle Impostazioni (nome, tipo, versione, riassunto: mai le credenziali) e l'SNMP
    /// predefinito (versione, se c'e' l'utente v3) per il menu della scheda.
    /// </summary>
    private void PushAccess()
    {
        if (_ready && !_ws.IsLocked)
        {
            Call($"dm.access({Js(DuckNote.Notes.Settings.AccessProfiles.ForPage(_ws.Settings.AccessProfiles))}, {Js(DuckNote.Notes.Settings.AccessProfiles.DefaultForPage(_ws.Settings))})");
        }
    }

    /// <summary>
    /// «Nuovo accesso…» dalla scheda di un apparato: la finestra dell'accesso col tipo e la versione
    /// scelti, il nome proposto e l'indirizzo dell'apparato per «Prova». Creato, va nelle
    /// Impostazioni › Accessi e l'apparato lo prende (sulla mappa, un passo di Annulla).
    /// </summary>
    private void NewAccess(string node, string kind, string version, string host, string name)
    {
        if (!_ready || _ws.IsLocked || _ws.IsDamaged)
        {
            return;
        }

        AccessProfile preset = AccessProfiles.Preset(kind, version, name, _ws.Settings.AccessProfiles);
        if (Views.AccessDialog.Ask(Window.GetWindow(this), null, [.. _ws.Settings.AccessProfiles], _ws.Snmp, host, preset) is not { Removed: false } choice || _ws.IsLocked)
        {
            return;
        }

        _ws.Settings.AccessProfiles.Add(choice.Profile);
        _ws.AccessEdited();
        PushAccess();
        string made = choice.Profile.Name.Trim();
        Call($"dm.accessMade({Js(node)}, {Js(made)})");
        Toast.Success("Accesso aggiunto", $"«{made}» è nelle Impostazioni › Accessi e l'apparato lo usa già.", tab: "Mappa");
    }

    /// <summary>
    /// «Modifica «nome»…» dalla scheda di un apparato: la finestra dell'accesso, come in Impostazioni ›
    /// Accessi (le credenziali si scrivono solo li'). Salvato, le letture ripartono; rinominato, gli
    /// apparati che lo usavano seguono il nome nuovo; eliminato, tornano ad Automatico.
    /// </summary>
    private void EditAccess(string name)
    {
        if (!_ready || _ws.IsLocked || _ws.IsDamaged)
        {
            return;
        }

        List<AccessProfile> list = _ws.Settings.AccessProfiles;
        if (list.FirstOrDefault(one => string.Equals(one.Name.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase)) is not { } profile)
        {
            Toast.Info("Accesso non trovato", $"«{name}» non c'è più nelle Impostazioni › Accessi.", tab: "Mappa");
            return;
        }

        string before = profile.Name.Trim();
        List<AccessProfile> others = [.. list.Where(one => !ReferenceEquals(one, profile))];
        if (Views.AccessDialog.Ask(Window.GetWindow(this), profile, others, _ws.Snmp) is not { } choice || _ws.IsLocked)
        {
            return;
        }

        int index = list.IndexOf(profile);
        string after = choice.Profile.Name.Trim();

        if (choice.Removed)
        {
            list.Remove(profile);
            Toast.Info("Accesso eliminato", $"«{before}» non c'è più: gli apparati che lo usavano si leggono con l'accesso del loro indirizzo o con l'SNMP predefinito.", tab: "Mappa");
        }
        else
        {
            if (index >= 0)
            {
                list[index] = choice.Profile;
            }
            else
            {
                list.Add(choice.Profile);
            }

            Toast.Success("Accesso salvato", $"«{after}»: gli apparati che lo usano si rileggono con i dati nuovi.", tab: "Mappa");
        }

        _ws.AccessEdited();
        PushAccess();

        if (!choice.Removed && !string.Equals(before, after, StringComparison.Ordinal))
        {
            _ws.RenameAccess(before, after);
        }
    }

    /// <summary>«Gestisci accessi…» dalla scheda di un apparato: si va in Impostazioni › Accessi.</summary>
    public event Action? AccessesWanted;

    /// <summary>La mappa chiede di tornare davanti (un clic sull'avviso della fine di un'esplorazione).</summary>
    public event Action<string>? ShowWanted;

    private void PushTheme() => Call($"dm.theme({Js(MapWeb.ThemeCss(ThemeManager.Effective))}, {Js(ThemeManager.Effective == "dark")})");

    private void PushHosts()
    {
        if (_ready && !_ws.IsLocked)
        {
            Call($"dm.hosts({Js(MapFeed.Hosts(_ws.Session, _ws.Groups))}, {Js(MapFeed.Groups(_ws.Groups))})");
        }
    }

    /// <summary>Le mappe della nota nella pagina (all'apertura, allo sblocco, al blocco).</summary>
    private void Load(bool focus)
    {
        if (!_ready)
        {
            return;
        }

        if (_ws.IsLocked)
        {
            Call("dm.clear()");
            return;
        }

        string options = Js(new Dictionary<string, object?>
        {
            ["readonly"] = _ws.IsDamaged,
            ["focus"] = focus && _front,
            ["hosts"] = MapFeed.Hosts(_ws.Session, _ws.Groups),
            ["groups"] = MapFeed.Groups(_ws.Groups),
            ["access"] = DuckNote.Notes.Settings.AccessProfiles.ForPage(_ws.Settings.AccessProfiles),
            ["snmpDefault"] = DuckNote.Notes.Settings.AccessProfiles.DefaultForPage(_ws.Settings),
            // con i controlli a mano la mappa non rilegge da sola i suoi apparati
            ["automatic"] = _ws.AutomaticAllowed,
            // i fogli degli interventi legati agli apparati, per la loro scheda
            ["interventions"] = _ws.InterventionList()
        });

        Call($"dm.load({_ws.MapJson ?? "null"}, {options})");
    }

    /// <summary>La nota si chiude a chiave: via la mappa dalla pagina, subito.</summary>
    public void Forget() => Call("dm.clear()");

    /// <summary>
    /// La pagina e' aperta e ha qualcosa da dare alla nota. No per quella preparata in anticipo e
    /// mai mostrata (il motore non e' partito), con la nota chiusa a chiave o col motore fermo.
    /// </summary>
    public bool CanFlush => _ready && !_ws.IsLocked && Core() is not null;

    /// <summary>Il motore della pagina; null se non c'e' o non c'e' piu' (chiuso, fermato).</summary>
    private CoreWebView2? Core()
    {
        try
        {
            return _web.CoreWebView2;
        }
        catch (Exception problem) when (problem is InvalidOperationException or ObjectDisposedException or System.Runtime.InteropServices.COMException)
        {
            return null;
        }
    }

    /// <summary>Le mappe come sono adesso nella pagina, prima di salvare per chiudere o bloccare.</summary>
    public async Task Flush()
    {
        if (!_ready || _ws.IsLocked || Core() is not { } core)
        {
            return;
        }

        try
        {
            string raw = await core.ExecuteScriptAsync("dm.doc()");

            if (raw is { Length: > 2 })
            {
                // ExecuteScriptAsync restituisce il valore come JSON: una stringa JSON dentro una stringa
                string json = raw.StartsWith('"') ? JsonSerializer.Deserialize<string>(raw) ?? string.Empty : raw;
                _ws.UpdateMap(json);
            }
        }
        catch (Exception problem) when (problem is InvalidOperationException or ObjectDisposedException or JsonException or System.Runtime.InteropServices.COMException)
        {
            System.Diagnostics.Debug.WriteLine($"mappa: {problem.Message}");
        }
    }

    // ------------------------------------------------------------------ dalla pagina

    private void OnMessage(string? body)
    {
        if (string.IsNullOrEmpty(body))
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

        switch (message?["t"]?.GetValue<string>())
        {
            case "ready":
                _ready = true;
                PushTheme();
                // la pagina sa se si vede: l'onda dell'apertura aspetta che si veda
                Call(_front ? "dm.shown(false)" : "dm.hidden()");
                Load(focus: _front);

                if (_reveal is { } what)
                {
                    _reveal = null;
                    Call($"dm.reveal({Js(what)})");
                }

                break;

            case "changed" when message["doc"] is { } doc:
                _ws.UpdateMap(doc.ToJsonString());
                break;

            case "activity":
                _ws.Activity();
                break;

            case "key" when message["key"]?.GetValue<string>() is { } key:
                WindowKey?.Invoke(key);
                break;

            case "network":
                NetworkWanted?.Invoke(null);
                break;

            case "reveal" when message["host"]?.GetValue<string>() is { Length: > 0 } host:
                NetworkWanted?.Invoke(host);
                break;

            case "intervention" when message["node"]?.GetValue<string>() is { Length: > 0 } node:
                InterventionWanted?.Invoke(new DuckNote.Notes.Calendar.AgendaLink(
                    DuckNote.Notes.Calendar.AgendaLink.NodeKind,
                    message["host"]?.GetValue<string>() ?? string.Empty,
                    message["map"]?.GetValue<string>() ?? string.Empty,
                    node,
                    message["name"]?.GetValue<string>() ?? string.Empty));
                break;

            case "sheet" when message["id"]?.GetValue<string>() is { Length: > 0 } sheet:
                SheetWanted?.Invoke(sheet);
                break;

            case "remind" when message["node"]?.GetValue<string>() is { Length: > 0 } node:
                string name = message["name"]?.GetValue<string>() ?? string.Empty;
                ReminderWanted?.Invoke(new Dictionary<string, object?>
                {
                    ["kind"] = "event",
                    ["title"] = name.Length > 0 ? $"Intervento su {name}" : string.Empty,
                    ["link"] = new Dictionary<string, string>
                    {
                        ["kind"] = "node",
                        ["map"] = message["map"]?.GetValue<string>() ?? string.Empty,
                        ["node"] = node,
                        ["name"] = name,
                        ["host"] = message["host"]?.GetValue<string>() ?? string.Empty
                    }
                });
                break;

            case "check" when message["host"]?.GetValue<string>() is { Length: > 0 } host:
                _ = _ws.Analyse(host);
                _ws.Say($"Controllo di {host}...");
                break;

            // la sottorete di una zona: si analizza tenendo quello che la tabella sa gia'
            case "scan" when message["range"]?.GetValue<string>() is { Length: > 0 } range && MapFeed.IsSubnet(range):
                _ = _ws.Scan(range.Trim(), keep: true);
                _ws.Say($"Analisi di {range.Trim()}: gli host trovati arrivano nella libreria della mappa.");
                break;

            // un'apertura della scheda dell'apparato: si apre solo quella che la tabella conosce
            // accendere da lontano: la pagina dice il MAC, qui lo si ricontrolla e si manda il pacchetto magico
            case "wake" when DuckNote.Scan.WakeOnLan.ParseMac(message["mac"]?.GetValue<string>()) is not null:
                _ = _ws.Wake(message["mac"]!.GetValue<string>(), message["host"]?.GetValue<string>() ?? string.Empty, message["name"]?.GetValue<string>() ?? string.Empty);
                break;

            // la lettura di un apparato (interfacce, vicini LLDP/CDP, tabelle MAC, traffico, dischi): l'app la
            // fa solo verso la rete locale, con l'accesso scelto sulla scheda (solo il nome: SNMP v1/v2c/v3 o
            // API, le credenziali restano nelle Impostazioni) o quello che copre l'indirizzo, e la rimanda alla pagina
            case "snmp" when message["host"]?.GetValue<string>() is { Length: > 0 and <= 253 } host:
                ReadSnmp(host, MapFeed.ModelHint(message["model"]?.GetValue<string>()), Short(message["access"]), Short(message["mac"]), MapFeed.Consoles(message["consoles"]));
                break;

            // l'esplorazione a cascata (LLDP e CDP) da un apparato: anche questa solo verso la rete locale
            case "snmp-explore" when message["host"]?.GetValue<string>() is { Length: > 0 and <= 253 } host:
                ExploreSnmp(host, MapFeed.ModelHint(message["model"]?.GetValue<string>()), Short(message["access"]), Short(message["mac"]));
                break;

            // «Nuovo accesso…» dalla scheda di un apparato: la finestra dell'accesso gia' impostata (tipo,
            // versione, nome); creato, va nelle Impostazioni e l'apparato lo prende. Credenziali solo qui
            case "access-new" when Short(message["node"]) is { Length: > 0 } node:
                NewAccess(node, Short(message["kind"]), Short(message["version"]), Short(message["host"]), Short(message["name"]));
                break;

            // «Modifica «nome»…»: la finestra dell'accesso scelto (dalla pagina arriva solo il nome)
            case "access-edit" when Short(message["name"]) is { Length: > 0 } accessName:
                EditAccess(accessName);
                break;

            // «Gestisci accessi…»: le Impostazioni › Accessi
            case "access-manage":
                AccessesWanted?.Invoke();
                break;

            // l'URL pubblico di un apparato esposto: solo una pagina web, aperta dal browser
            case "url" when MapFeed.PublicUrl(message["href"]?.GetValue<string>()) is { } address:
                DoorLauncher.Open(new DuckNote.Notes.Hosts.HostDoor("web", address.Host, address.AbsoluteUri), _ws.Say);
                break;

            case "open" when message["host"]?.GetValue<string>() is { Length: > 0 } host
                             && message["kind"]?.GetValue<string>() is { Length: > 0 } kind:
                if (MapFeed.Door(_ws.Session, host, kind, message["label"]?.GetValue<string>() ?? string.Empty) is { } door)
                {
                    DoorLauncher.Open(door, _ws.Say);
                }
                else
                {
                    _ws.Say($"{host}: niente da aprire finché un controllo non trova le sue porte.");
                }

                break;

            case "export":
                Export(message);
                break;

            case "error" when message["text"]?.GetValue<string>() is { } text:
                Toast.Error("Esportazione non riuscita", text);
                break;
        }
    }

    /// <summary>Un'esportazione della pagina (PNG, SVG, draw.io, JSON o CSV) in un file scelto da chi la chiede.</summary>
    private void Export(JsonNode message)
    {
        string format = message["format"]?.GetValue<string>() ?? string.Empty;
        string name = message["name"]?.GetValue<string>() ?? "Mappa";
        byte[] bytes;
        string filter;

        try
        {
            switch (format)
            {
                case "png":
                    bytes = Convert.FromBase64String(message["data"]?.GetValue<string>() ?? string.Empty);
                    filter = "Immagine PNG|*.png";
                    break;

                case "svg":
                    bytes = Encoding.UTF8.GetBytes(message["text"]?.GetValue<string>() ?? string.Empty);
                    filter = "Disegno SVG|*.svg";
                    break;

                // il diagramma di draw.io e i dati della mappa: testo che la pagina ha gia' scritto
                case "drawio":
                    bytes = Encoding.UTF8.GetBytes(message["text"]?.GetValue<string>() ?? string.Empty);
                    filter = "Diagramma draw.io|*.drawio";
                    break;

                case "json":
                    bytes = Encoding.UTF8.GetBytes(message["text"]?.GetValue<string>() ?? string.Empty);
                    filter = "Dati JSON|*.json";
                    break;

                case "csv":
                    List<string> header = message["header"]?.AsArray().Select(cell => cell?.GetValue<string>() ?? string.Empty).ToList() ?? [];
                    List<IReadOnlyList<string>> rows = message["rows"]?.AsArray()
                        .Select(row => (IReadOnlyList<string>)(row?.AsArray().Select(cell => cell?.GetValue<string>() ?? string.Empty).ToList() ?? []))
                        .ToList() ?? [];
                    bytes = CsvTable.Write(header, rows);
                    filter = "CSV (separato da punto e virgola)|*.csv";
                    break;

                default:
                    return;
            }
        }
        catch (Exception problem) when (problem is FormatException or InvalidOperationException)
        {
            Toast.Error("Esportazione non riuscita", problem.Message);
            return;
        }

        SaveFileDialog pick = new() { Title = DuckNote.Notes.Settings.ExportNotice.Title("Esporta la mappa", DuckNote.App.Vault.VaultSession.Exists), Filter = filter, FileName = name };

        if (pick.ShowDialog(Window.GetWindow(this)) != true)
        {
            return;
        }

        try
        {
            File.WriteAllBytes(pick.FileName, bytes);
            Toast.Success("Mappa esportata", DuckNote.Notes.Settings.ExportNotice.Done(Path.GetFileName(pick.FileName), DuckNote.App.Vault.VaultSession.Exists));
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
            Toast.Error("Esportazione non riuscita", problem.Message);
        }
    }
}
