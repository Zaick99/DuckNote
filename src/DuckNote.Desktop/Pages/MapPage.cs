using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using DuckNote.App.Scanning;
using DuckNote.Desktop.Theme;
using DuckNote.Desktop.Ui;
using DuckNote.Notes.Scanning;
using MapWeb = DuckNote.Notes.Maps.MapPage;

namespace DuckNote.Desktop.Pages;

/// <summary>
/// La mappa della rete: la pagina web della mappa (DuckNote.Notes/Web, la stessa di Windows) in un
/// WebView a tutta pagina. Questa classe fa da ponte, come per la nota: manda alla pagina le
/// mappe salvate, il tema e gli host della tabella col loro stato (dm.*), e ascolta quello che
/// la pagina dice (le mappe cambiate, i tasti della finestra, un host da vedere nella pagina
/// Rete, un file da esportare).
/// </summary>
public sealed class MapPage : UserControl, IDuckPage, IWebPage
{
    private readonly Workspace _ws;
    private readonly NativeWebView _web = new() { Focusable = true };
    private readonly WebCurtain _curtain;
    private readonly DispatcherTimer _hosts = new() { Interval = TimeSpan.FromMilliseconds(400) };

    private bool _ready;
    private bool _front;
    private bool _navigated;

    public MapPage(Workspace ws)
    {
        _ws = ws;
        _curtain = new WebCurtain(_web, "BgContent");

        _web.EnvironmentRequested += NotesPage.OnEnvironment;
        _web.WebMessageReceived += (_, e) => OnMessage(e.Body);
        _web.NavigationStarted += (_, e) =>
        {
            // la mappa e' la pagina caricata da qui: nessun clic porta altrove
            if (!WebGuard.IsOwnPage(e.Request))
            {
                e.Cancel = true;
            }
        };
        _web.NewWindowRequested += (_, e) => e.Handled = true;

        Border paper = new() { Child = _web, ClipToBounds = true, BorderThickness = new Thickness(0, 1, 0, 0) };
        paper.Bind(Border.BackgroundProperty, paper.GetResourceObservable("BgContent"));
        paper.Bind(Border.BorderBrushProperty, paper.GetResourceObservable("Separator"));
        Content = paper;

        // durante un'analisi lo stato cambia di continuo: alla mappa si manda a ritmo calmo
        _hosts.Tick += (_, _) =>
        {
            _hosts.Stop();
            PushHosts();
        };

        ws.NoteReplaced += () => Load(focus: false);
        ws.WorkModeChanged += () =>
        {
            if (_ready)
            {
                Call($"dm.automatic({(_ws.AutomaticAllowed ? "true" : "false")})");
            }
        };
        ws.AccessChanged += () => Dispatcher.UIThread.Post(PushAccess);
        ws.CalendarChanged += () => Dispatcher.UIThread.Post(PushInterventions);
        // un accesso rinominato: gli apparati della pagina che lo usavano prendono il nome nuovo
        ws.AccessRenamed += (from, to) => Dispatcher.UIThread.Post(() =>
        {
            if (_ready && !_ws.IsLocked)
            {
                Call($"dm.accessRenamed({Js(from)}, {Js(to)})");
            }
        });
        ws.SnmpDefaultChanged += () => Dispatcher.UIThread.Post(PushAccess);
        ws.HostsChanged += () =>
        {
            if (!_hosts.IsEnabled)
            {
                _hosts.Start();
            }
        };
        Palette.Changed += _ => PushTheme();

        AttachedToVisualTree += (_, _) =>
        {
            if (!_navigated)
            {
                _navigated = true;
                _web.NavigateToString(MapPage.PageHtml(), new Uri("https://ducknote.invalid/mappa"));
            }
        };
    }

    /// <summary>Un tasto della finestra premuto sulla mappa (F9, Cmd+L...): lo gestisce la finestra.</summary>
    public event Action<string>? WindowKey;

    /// <summary>La mappa chiede la pagina Rete (per analizzare, o per vedere un host).</summary>
    public event Action<string?>? NetworkWanted;

    /// <summary>"Promemoria" sulla scheda di un apparato: una voce nuova del calendario legata a lui.</summary>
    public event Action<object>? ReminderWanted;

    /// <summary>«Apri intervento» dalla scheda di un apparato: il foglio da modello, legato a lui.</summary>
    public event Action<DuckNote.Notes.Calendar.AgendaLink>? InterventionWanted;

    /// <summary>Un foglio d'intervento scelto nella scheda di un apparato.</summary>
    public event Action<string>? SheetWanted;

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
        _curtain.Drop();

        if (_ready)
        {
            Enter();
            PushHosts();
            PushInterventions();
            GiveKeyboard();
            Call("dm.focus()");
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

    /// <summary>La vista nativa compare di colpo: la pagina entra da se' (dissolvenza breve) e dice quando si puo' guardare.</summary>
    private void Enter()
    {
        _curtain.Expect();
        // dopo l'impaginazione: la vista ha gia' la sua misura, e il primo disegno la riempie
        Dispatcher.UIThread.Post(() =>
        {
            if (_front)
            {
                Call("dm.shown(true)");
            }
        }, DispatcherPriority.Input);
    }

    public event Action? Painted;

    public event Action? Warmed;

    void IWebPage.Warm()
    {
        _curtain.Drop();
        Call("dm.warm()");
    }

    private static string PageHtml()
    {
        byte[]? art = null;

        try
        {
            using Stream image = AssetLoader.Open(new Uri("avares://DuckNote/Assets/art/network.png"));
            using MemoryStream copy = new();
            image.CopyTo(copy);
            art = copy.ToArray();
        }
        catch (Exception problem) when (problem is IOException or FileNotFoundException)
        {
            // la mappa vuota resta senza disegno
        }

        return MapWeb.Html(new DuckNote.Notes.WebBoot(Palette.Css(), Palette.Effective == "dark"), art);
    }

    private void GiveKeyboard()
    {
        if (TopLevel.GetTopLevel(this)?.FocusManager is { } focus && ReferenceEquals(focus.GetFocusedElement(), _web))
        {
            focus.Focus(null!, NavigationMethod.Unspecified, KeyModifiers.None);
        }

        _web.Focus();
        NativeFocus.Give(_web);
    }

    // ------------------------------------------------------------------ verso la pagina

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
            _ws.Say(L.F($"Lettura di {host} non riuscita: {problem.Message}"));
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
            _ws.Say(L.F($"Esplorazione da {host} non riuscita: {problem.Message}"));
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
            Notices.Current?.Warning(L.T("Esplorazione finita"), L.F($"Da {host} non ha risposto nessun apparato: controlla l'accesso nella sua scheda."), () => ShowWanted?.Invoke(host), tab: L.T("Mappa"));
            return;
        }

        string read = result.Read.Count == 1 ? L.T("1 apparato letto") : L.F($"{result.Read.Count} apparati letti");
        string silent = result.Silent switch { 0 => string.Empty, 1 => L.T(", 1 senza risposta"), _ => L.F($", {result.Silent} senza risposta") };
        Notices.Current?.Success(L.T("Esplorazione finita"), L.F($"Da {host}: {read}{silent}. Le proposte sono nella scheda dell'apparato."), () => ShowWanted?.Invoke(host), tab: L.T("Mappa"));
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
    private async void NewAccess(string node, string kind, string version, string host, string name)
    {
        if (!_ready || _ws.IsLocked || _ws.IsDamaged)
        {
            return;
        }

        DuckNote.Notes.Settings.AccessProfile preset = DuckNote.Notes.Settings.AccessProfiles.Preset(kind, version, name, _ws.Settings.AccessProfiles);
        if (await Views.AccessDialog.Ask(TopLevel.GetTopLevel(this) as Window, null, [.. _ws.Settings.AccessProfiles], _ws.Snmp, host, preset) is not { Removed: false } choice || _ws.IsLocked)
        {
            return;
        }

        _ws.Settings.AccessProfiles.Add(choice.Profile);
        _ws.AccessEdited();
        PushAccess();
        string made = choice.Profile.Name.Trim();
        Call($"dm.accessMade({Js(node)}, {Js(made)})");
        _ws.Say(L.F($"Accesso «{made}» aggiunto nelle Impostazioni › Accessi: l'apparato lo usa già."));
    }

    /// <summary>
    /// «Modifica «nome»…» dalla scheda di un apparato: la finestra dell'accesso, come in Impostazioni ›
    /// Accessi (le credenziali si scrivono solo li'). Salvato, le letture ripartono; rinominato, gli
    /// apparati che lo usavano seguono il nome nuovo; eliminato, tornano ad Automatico.
    /// </summary>
    private async void EditAccess(string name)
    {
        if (!_ready || _ws.IsLocked || _ws.IsDamaged)
        {
            return;
        }

        List<DuckNote.Notes.Settings.AccessProfile> list = _ws.Settings.AccessProfiles;
        if (list.FirstOrDefault(one => string.Equals(one.Name.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase)) is not { } profile)
        {
            _ws.Say(L.F($"«{name}» non c'è più nelle Impostazioni › Accessi."));
            return;
        }

        string before = profile.Name.Trim();
        List<DuckNote.Notes.Settings.AccessProfile> others = [.. list.Where(one => !ReferenceEquals(one, profile))];
        if (await Views.AccessDialog.Ask(TopLevel.GetTopLevel(this) as Window, profile, others, _ws.Snmp) is not { } choice || _ws.IsLocked)
        {
            return;
        }

        int index = list.IndexOf(profile);
        string after = choice.Profile.Name.Trim();

        if (choice.Removed)
        {
            list.Remove(profile);
            _ws.Say(L.F($"Accesso «{before}» eliminato: gli apparati che lo usavano si leggono con l'accesso del loro indirizzo o con l'SNMP predefinito."));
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

            _ws.Say(L.F($"Accesso «{after}» salvato: gli apparati che lo usano si rileggono con i dati nuovi."));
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

    private void PushTheme() => Call($"dm.theme({Js(Palette.Css())}, {Js(Palette.Effective == "dark")})");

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

    /// <summary>Le mappe come sono adesso nella pagina, prima di salvare per chiudere o bloccare.</summary>
    public async Task Flush()
    {
        if (!_ready || _ws.IsLocked)
        {
            return;
        }

        try
        {
            if (await _web.InvokeScript("dm.doc()") is { Length: > 2 } raw)
            {
                // InvokeScript restituisce il valore come JSON: una stringa JSON dentro una stringa
                string json = raw.StartsWith('"') ? JsonSerializer.Deserialize<string>(raw) ?? string.Empty : raw;
                _ws.UpdateMap(json);
            }
        }
        catch (Exception problem)
        {
            System.Diagnostics.Debug.WriteLine($"mappa: {problem.Message}");
        }
    }

    /// <summary>Un apparato della mappa al centro (dalla pagina Rete: "mostra sulla mappa").</summary>
    public void Reveal(string host) => Call($"dm.reveal({Js(host)})");

    /// <summary>Le voci del menu Modifica del Mac, sulla mappa.</summary>
    public void Edit(string action)
    {
        switch (action)
        {
            case "undo" or "redo" or "selectAll":
                Call($"dm.edit('{action}')");
                break;

            case "cut" or "copy":
                // il WKWebView copia da se' (anche dal campo nascosto della mappa): la pagina
                // riceve l'evento degli appunti e ci mette gli apparati scelti
                if (!NativeFocus.Edit(_web, action + ":"))
                {
                    Call($"dm.edit('{action}')");
                }

                break;

            case "paste" or "pastePlain":
                if (!NativeFocus.Edit(_web, "paste:"))
                {
                    PasteText();
                }

                break;
        }
    }

    private async void PasteText()
    {
        if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
        {
            string? text = await clipboard.TryGetTextAsync();
            Call($"dm.paste({Js(text ?? string.Empty)})");
        }
    }

    // ------------------------------------------------------------------ dalla pagina

    private void OnMessage(string? body)
    {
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

        switch (message?["t"]?.GetValue<string>())
        {
            case "ready":
                _ready = true;
                PushTheme();
                // la pagina sa se si vede: l'onda dell'apertura aspetta che si veda
                Call("dm.hidden()");
                Load(focus: _front);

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

            case "warm":
                Warmed?.Invoke();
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
                    ["title"] = name.Length > 0 ? DuckNote.Notes.Calendar.Intervention.ItemTitle(name) : string.Empty,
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
                _ws.Say(L.F($"Controllo di {host}..."));
                break;

            // la sottorete di una zona: si analizza tenendo quello che la tabella sa gia'
            case "scan" when message["range"]?.GetValue<string>() is { Length: > 0 } range && DuckNote.App.Scanning.MapFeed.IsSubnet(range):
                _ = _ws.Scan(range.Trim(), keep: true);
                _ws.Say(L.F($"Analisi di {range.Trim()}: gli host trovati arrivano nella libreria della mappa."));
                break;

            // un'apertura della scheda dell'apparato: si apre solo quella che la tabella conosce
            case "open" when message["host"]?.GetValue<string>() is { Length: > 0 } host
                             && message["kind"]?.GetValue<string>() is { Length: > 0 } kind:
                _ = OpenDoor(host, kind, message["label"]?.GetValue<string>() ?? string.Empty);
                break;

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
            case "url" when DuckNote.App.Scanning.MapFeed.PublicUrl(message["href"]?.GetValue<string>()) is { } address:
                _ = OpenUrl(address);
                break;

            case "export":
                _ = Export(message);
                break;

            case "error" when message["text"]?.GetValue<string>() is { } text:
                Notices.Current?.Error(L.T("Esportazione non riuscita"), text);
                break;
        }
    }

    /// <summary>Un'esportazione della pagina (PNG, SVG, draw.io, JSON o CSV) in un file scelto da chi la chiede.</summary>
    private async Task Export(JsonNode message)
    {
        string format = message["format"]?.GetValue<string>() ?? string.Empty;
        string name = message["name"]?.GetValue<string>() ?? L.T("Mappa");
        byte[]? bytes;
        FilePickerFileType type;

        try
        {
            switch (format)
            {
                case "png":
                    bytes = Convert.FromBase64String(message["data"]?.GetValue<string>() ?? string.Empty);
                    type = new FilePickerFileType(L.T("Immagine PNG")) { Patterns = ["*.png"], AppleUniformTypeIdentifiers = ["public.png"], MimeTypes = ["image/png"] };
                    break;

                case "svg":
                    bytes = System.Text.Encoding.UTF8.GetBytes(message["text"]?.GetValue<string>() ?? string.Empty);
                    type = new FilePickerFileType(L.T("Disegno SVG")) { Patterns = ["*.svg"], AppleUniformTypeIdentifiers = ["public.svg-image"], MimeTypes = ["image/svg+xml"] };
                    break;

                // il diagramma di draw.io e i dati della mappa: testo che la pagina ha gia' scritto
                case "drawio":
                    bytes = System.Text.Encoding.UTF8.GetBytes(message["text"]?.GetValue<string>() ?? string.Empty);
                    type = new FilePickerFileType(L.T("Diagramma draw.io")) { Patterns = ["*.drawio"], MimeTypes = ["application/vnd.jgraph.mxfile"] };
                    break;

                case "json":
                    bytes = System.Text.Encoding.UTF8.GetBytes(message["text"]?.GetValue<string>() ?? string.Empty);
                    type = new FilePickerFileType(L.T("Dati JSON")) { Patterns = ["*.json"], AppleUniformTypeIdentifiers = ["public.json"], MimeTypes = ["application/json"] };
                    break;

                case "csv":
                    List<string> header = message["header"]?.AsArray().Select(cell => cell?.GetValue<string>() ?? string.Empty).ToList() ?? [];
                    List<IReadOnlyList<string>> rows = message["rows"]?.AsArray()
                        .Select(row => (IReadOnlyList<string>)(row?.AsArray().Select(cell => cell?.GetValue<string>() ?? string.Empty).ToList() ?? []))
                        .ToList() ?? [];
                    bytes = CsvTable.Write(header, rows);
                    type = new FilePickerFileType(L.T("CSV (separato da punto e virgola)")) { Patterns = ["*.csv"], AppleUniformTypeIdentifiers = ["public.comma-separated-values-text"] };
                    break;

                default:
                    return;
            }
        }
        catch (Exception problem) when (problem is FormatException or InvalidOperationException)
        {
            Notices.Current?.Error(L.T("Esportazione non riuscita"), problem.Message);
            return;
        }

        if (TopLevel.GetTopLevel(this)?.StorageProvider is not { CanSave: true } storage)
        {
            return;
        }

        if (!await _ws.ConfirmPlainExport(TopLevel.GetTopLevel(this) as Window))
        {
            return;
        }

        IStorageFile? file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = DuckNote.Notes.Settings.ExportNotice.Title(L.T("Esporta la mappa"), DuckNote.App.Vault.VaultSession.Exists),
            SuggestedFileName = name,
            DefaultExtension = format,
            FileTypeChoices = [type]
        });

        if (file is null)
        {
            return;
        }

        try
        {
            await using (Stream stream = await file.OpenWriteAsync())
            {
                await stream.WriteAsync(bytes);
            }

            Notices.Current?.Success(L.T("Mappa esportata"), DuckNote.Notes.Settings.ExportNotice.Done(file.Name, DuckNote.App.Vault.VaultSession.Exists));
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
            Notices.Current?.Error(L.T("Esportazione non riuscita"), problem.Message);
        }
    }

    /// <summary>
    /// Apre l'apertura chiesta dalla scheda dell'apparato (pagina web, Finder, Terminale), come la
    /// pagina Rete; l'indirizzo lo ricalcola la tabella, non arriva dalla pagina.
    /// </summary>
    private async Task OpenUrl(Uri address)
    {
        bool opened = false;

        try
        {
            if (TopLevel.GetTopLevel(this)?.Launcher is { } launcher)
            {
                opened = await launcher.LaunchUriAsync(address);
            }
        }
        catch (InvalidOperationException)
        {
            opened = false;
        }

        _ws.Say(opened ? L.F($"Aperto {address.Host}.") : L.F($"Non si è aperto {address.Host}: nessun browser lo sa aprire."));
    }

    private async Task OpenDoor(string host, string kind, string label)
    {
        if (DuckNote.App.Scanning.MapFeed.Door(_ws.Session, host, kind, label) is not { } door)
        {
            _ws.Say(L.F($"{host}: niente da aprire finché un controllo non trova le sue porte."));
            return;
        }

        bool opened = false;

        try
        {
            if (TopLevel.GetTopLevel(this)?.Launcher is { } launcher)
            {
                opened = await launcher.LaunchUriAsync(new Uri(door.Target));
            }
        }
        catch (Exception problem) when (problem is UriFormatException or InvalidOperationException)
        {
            opened = false;
        }

        _ws.Say(opened ? L.F($"Aperto {door.Label}.") : L.F($"Non si è aperto {door.Label}: nessuna app lo sa aprire."));
    }
}
