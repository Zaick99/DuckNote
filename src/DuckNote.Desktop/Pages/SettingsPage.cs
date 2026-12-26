using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using DuckNote.Desktop.Theme;
using DuckNote.Desktop.Ui;
using DuckNote.Desktop.Views;
using DuckNote.Notes.Settings;
using DuckNote.Notes.Updates;
using DuckNote.Desktop.Updates;
using DuckNote.Scan.Snmp;

namespace DuckNote.Desktop.Pages;

/// <summary>
/// Le impostazioni, come quelle del sistema: a sinistra l'elenco delle sezioni, ognuna con la sua
/// tessera colorata e la ricerca in cima, a destra una colonna sola di gruppi, larga quanto si
/// legge bene. Ogni modifica vale subito: niente tasto Salva. L'elenco sta in SettingsPage.Nav.cs.
/// </summary>
public sealed partial class SettingsPage : UserControl, IDuckPage
{
    private const string IeeeRegistry = "https://standards-oui.ieee.org/oui/oui.txt";

    private static readonly string SystemName =
        OperatingSystem.IsMacOS() ? "macOS" : OperatingSystem.IsWindows() ? "Windows" : L.T("il sistema");

    private readonly Workspace _ws;
    private readonly VaultPanel _vault;
    private bool _loading = true;

    // aspetto
    private readonly RadioButton _english = new() { Theme = Themes.Of("Segment"), GroupName = "language", Content = "English", Height = 28, Padding = new Thickness(14, 0) };
    private readonly RadioButton _italian = new() { Theme = Themes.Of("Segment"), GroupName = "language", Content = "Italiano", Height = 28, Padding = new Thickness(14, 0) };
    private readonly Border _restart;
    private readonly RadioButton _themeSystem;
    private readonly RadioButton _themeLight;
    private readonly RadioButton _themeDark;

    // nota
    private readonly OnOff _autosave;
    private readonly OnOff _enterContinues;
    private readonly OnOff _keepFound;
    private readonly TextBox _autosaveMs = Kit.Number(90, "1200");
    private readonly TextBox _hostMs = Kit.Number(90, "5000");

    // scansione
    private readonly OnOff _monitor;
    private readonly RadioButton _workNotes;
    private readonly RadioButton _workManual;
    private readonly RadioButton _workMonitor;
    private readonly Control _autosaveRow;
    private readonly Control _monitorRow;
    private readonly Control _dnsRow;
    private readonly TextBox _monitorSec = Kit.Number(90, "60");
    private readonly TextBox _ports = new() { Height = 64, TextWrapping = TextWrapping.Wrap, AcceptsReturn = false, PlaceholderText = "22, 80, 443", Margin = new Thickness(0, 8, 0, 0), VerticalContentAlignment = VerticalAlignment.Top, Padding = new Thickness(10, 8) };
    private readonly TextBlock _portsInfo = Kit.Note(string.Empty);
    private readonly OnOff _deadHosts;
    private readonly OnOff _offlinePorts;
    private readonly TextBox _threads = Kit.Number(90, "256");
    private readonly TextBox _sockets = Kit.Number(90, "900");
    private readonly TextBox _pingCount = Kit.Number(90, "2");
    private readonly TextBox _pingMs = Kit.Number(90, "800");
    private readonly TextBox _portMs = Kit.Number(90, "500");

    // raccolta
    private readonly OnOff _dns;
    private readonly TextBox _dnsServer = new() { Width = 150, PlaceholderText = "1.1.1.1", Height = 32 };
    private readonly OnOff _netBios;
    private readonly OnOff _mdns;
    private readonly Button _oui = new() { Content = L.T("Aggiorna") };
    private readonly TextBlock _ouiInfo = Kit.Note(string.Empty);
    private readonly OnOff _ssdp;
    private readonly OnOff _banners;
    private readonly OnOff _snmp;
    private readonly TextBox _community = new() { Width = 150, PlaceholderText = "public", Height = 32 };
    private readonly ComboBox _snmpVersion = Choices(L.T("Versione SNMP"), SnmpVersions.Select(item => item.Label));
    private readonly TextBox _snmpUser = new() { Width = 150, PlaceholderText = L.T("utente"), Height = 32 };
    private readonly ComboBox _snmpAuth = Choices(L.T("Autenticazione SNMPv3"), SnmpAuths.Select(item => SnmpCredentials.Label(item)));
    private readonly TextBox _snmpAuthPwd = new() { Width = 150, Height = 32, PasswordChar = '●' };
    private readonly ComboBox _snmpPriv = Choices(L.T("Cifratura SNMPv3"), SnmpPrivs.Select(item => SnmpCredentials.Label(item)));
    private readonly TextBox _snmpPrivPwd = new() { Width = 150, Height = 32, PasswordChar = '●' };
    private readonly TextBox _snmpContext = new() { Width = 150, PlaceholderText = L.T("nessuno"), Height = 32 };
    private readonly StackPanel _snmpCommunityRows = new();
    private readonly StackPanel _snmpV3Rows = new();
    private readonly OnOff _shares;
    private readonly OnOff _wmi;

    // accessi
    private readonly StackPanel _accessHost = new();
    private readonly Button _addAccess = Kit.Labelled("Soft", "add", L.T("Aggiungi un accesso"));

    // aggiornamenti
    private readonly OnOff _checkUpdates;
    private readonly TextBlock _updateText = Kit.Note(string.Empty);
    private readonly Button _updateButton = new() { Content = L.T("Controlla adesso") };

    // sistema
    private readonly TextBlock _dataFolder = Kit.Note(string.Empty);
    private readonly TextBlock _dataSize = Kit.Note(string.Empty);
    private readonly SelectableTextBlock _factVersion = new();
    private readonly SelectableTextBlock _factSystem = new();
    private readonly SelectableTextBlock _factRuntime = new();
    private readonly SelectableTextBlock _factEngine = new();
    private readonly SelectableTextBlock _factNote = new();
    private readonly SelectableTextBlock _factHosts = new();
    private readonly SelectableTextBlock _factVault = new();
    private readonly SelectableTextBlock _factSaved = new();
    private readonly SelectableTextBlock _fingerprint = new() { FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
    private readonly TextBlock _fingerprintPath = Kit.Note(string.Empty);

    public SettingsPage(Workspace ws, Func<Task> flush, Func<Task> lockNow, Action backToNotes)
    {
        _ws = ws;
        _vault = new VaultPanel(ws, flush, lockNow, backToNotes);
        _vault.SummaryChanged += () =>
        {
            if (_section == SettingsSections.Vault)
            {
                _sub.Text = _vault.Summary;
            }
        };

        foreach (RadioButton language in new[] { _english, _italian })
        {
            language.IsCheckedChanged += (_, _) =>
            {
                if (language.IsChecked == true)
                {
                    OnLanguage();
                }
            };
        }

        Button restart = new() { Theme = Themes.Of("Primary"), Content = L.T("Riavvia adesso") };
        restart.Click += (_, _) => OnRestart();
        _restart = new Border { IsVisible = false, Child = new StackPanel { Children = { Kit.Sep(), Kit.Row(L.T("Riavvia DuckNote per cambiare lingua"), L.T("La nota si salva e si riapre dov'era."), restart) } } };

        _themeSystem = Picture(L.F($"Come {SystemName}"), "light", "dark");
        _themeLight = Picture(L.T("Chiaro"), "light");
        _themeDark = Picture(L.T("Scuro"), "dark");
        foreach (RadioButton theme in new[] { _themeSystem, _themeLight, _themeDark })
        {
            theme.IsCheckedChanged += (_, _) =>
            {
                if (theme.IsChecked == true)
                {
                    OnTheme();
                }
            };
        }

        _autosave = Kit.Switch(false, _ => OnSwitch());
        _enterContinues = Kit.Switch(false, _ => OnSwitch());
        _keepFound = Kit.Switch(false, on =>
        {
            if (!_loading)
            {
                _ws.SetKeepFound(on);
            }
        });
        _monitor = Kit.Switch(false, _ => OnSwitch());
        _workNotes = Work(WorkModes.Notes, "note", "Orange");
        _workManual = Work(WorkModes.Manual, "user", "Blue");
        _workMonitor = Work(WorkModes.Monitor, "pulse", "Green");
        foreach (RadioButton work in new[] { _workNotes, _workManual, _workMonitor })
        {
            work.IsCheckedChanged += (_, _) =>
            {
                if (work.IsChecked == true && !_loading)
                {
                    string mode = work == _workNotes ? WorkModes.Notes : work == _workManual ? WorkModes.Manual : WorkModes.Monitor;
                    _ws.SetWorkMode(mode);
                    ShowWorkMode();
                    _ws.Say($"{WorkModes.Label(mode)}: {WorkModes.Describe(mode)}");
                }
            };
        }
        _deadHosts = Kit.Switch(false, _ => OnSwitch());
        _offlinePorts = Kit.Switch(true, _ => OnSwitch());
        _dns = Kit.Switch(false, _ => OnSwitch());
        _netBios = Kit.Switch(false, _ => OnSwitch());
        _mdns = Kit.Switch(false, _ => OnSwitch());
        _ssdp = Kit.Switch(false, _ => OnSwitch());
        _banners = Kit.Switch(false, _ => OnSwitch());
        _snmp = Kit.Switch(false, _ => OnSwitch());
        _shares = Kit.Switch(false, _ => OnSwitch());
        _wmi = Kit.Switch(false, _ => OnSwitch());
        _checkUpdates = Kit.Switch(false, _ => OnSwitch());
        _updateButton.Theme = Themes.Of("Soft");
        _updateButton.Click += async (_, _) => await OnUpdateButton();
        AppUpdates.Session.Changed += () => Avalonia.Threading.Dispatcher.UIThread.Post(ShowUpdate);

        foreach (TextBox number in new[] { _autosaveMs, _hostMs, _monitorSec, _threads, _sockets, _pingCount, _pingMs, _portMs })
        {
            Confirmed(number, OnNumbers);
        }

        Confirmed(_ports, OnPorts);
        Confirmed(_dnsServer, OnTexts);
        Confirmed(_community, OnTexts);
        foreach (TextBox v3 in new[] { _snmpUser, _snmpAuthPwd, _snmpPrivPwd, _snmpContext })
        {
            Confirmed(v3, OnTexts);
        }

        foreach (ComboBox choice in new[] { _snmpVersion, _snmpAuth, _snmpPriv })
        {
            choice.SelectionChanged += (_, _) => OnSnmpChoice();
        }

        Avalonia.Automation.AutomationProperties.SetName(_snmpAuthPwd, L.T("Password di autenticazione SNMPv3"));
        Avalonia.Automation.AutomationProperties.SetName(_snmpPrivPwd, L.T("Password di cifratura SNMPv3"));
        _dnsServer.FontFamily = Mono;
        _community.FontFamily = Mono;
        _snmpUser.FontFamily = Mono;
        _snmpContext.FontFamily = Mono;
        _ports.FontFamily = Mono;
        _fingerprint.FontFamily = Mono;
        _dataFolder.FontFamily = Mono;
        _fingerprintPath.FontFamily = Mono;
        _fingerprint.Bind(TextBlock.ForegroundProperty, _fingerprint.GetResourceObservable("Label"));

        _addAccess.Click += async (_, _) => await EditAccess(null);
        ws.AccessChanged += () => Avalonia.Threading.Dispatcher.UIThread.Post(ShowAccess);
        ws.Locked += () => Avalonia.Threading.Dispatcher.UIThread.Post(ShowAccess);

        _oui.Theme = Themes.Of("Soft");
        _oui.Click += async (_, _) => await OnOui();

        Button openFolder = new() { Theme = Themes.Of("Soft"), Content = L.T("Apri") };
        openFolder.Click += async (_, _) => await OnOpenFolder();
        Button wipe = new() { Theme = Themes.Of("Danger"), Content = L.T("Cancella tutto...") };
        wipe.Click += async (_, _) => await OnWipe();
        Button copyFacts = new() { Theme = Themes.Of("Soft"), Content = L.T("Copia") };
        copyFacts.Click += async (_, _) => await OnCopyFacts();

        // ------------------------------------------------------------ le sezioni
        _autosaveRow = Kit.Row(L.T("Attesa prima di salvare"), L.T("Da quando smetti di scrivere."), Kit.Measure(_autosaveMs, "ms"));
        _monitorRow = Kit.Row(L.T("Intervallo fra i controlli"), null, Kit.Measure(_monitorSec, "s"));
        _dnsRow = Kit.Row(L.T("Server DNS"), L.T("Vuoto: quello di sistema."), _dnsServer);
        _snmpVersion.Width = 184;

        Add(SettingsSections.Look, "moon",
            Kit.Header(L.T("Lingua"), first: true),
            Kit.Group(new StackPanel
            {
                Children =
                {
                    Kit.Row(L.T("Lingua di DuckNote"), L.T("Menu, pagine e avvisi. Quello che hai scritto resta com'è."), Segments.Well(new Thickness(0), _english, _italian)),
                    _restart
                }
            }),
            Kit.Header(L.T("Tema")),
            Kit.Group(Kit.Block(L.T("Colori"), L.F($"Con «Come {SystemName}» DuckNote cambia insieme al sistema, anche a finestra aperta."),
                new WrapPanel { Margin = new Thickness(-5, 12, 0, 0), Children = { _themeSystem, _themeLight, _themeDark } })));

        Add(SettingsSections.Note, "note",
            Kit.Header(L.T("Salvataggio"), first: true),
            Kit.Group(
                Kit.Row(L.T("Salvataggio automatico"), L.T("Senza, la nota si salva comunque alla chiusura e al blocco."), _autosave),
                _autosaveRow),
            Kit.Header(L.T("Elenchi e codice")),
            Kit.Group(Kit.Row(L.T("Invio continua l'elenco o il codice"),
                L.T("Acceso: la voce o la riga dopo, e da una vuota si esce. Spento: Invio torna al testo e Maiusc+Invio continua."), _enterContinues)),
            Kit.Header(L.T("Indirizzi nel testo")),
            Kit.Group(Kit.Row(L.T("Una parola diventa host dopo"),
                L.T("L'indirizzo sotto il cursore è una parola che si sta scrivendo: diventa host quando il cursore se ne va o dopo questa attesa."), Kit.Measure(_hostMs, "ms"))),
            Kit.Header(L.T("Scorciatoie")),
            Kit.Group(
                Kit.Row(L.T("Vai a una pagina o a un comando"), null, Keys(Mod + "P")),
                Kit.Row(L.T("Blocca la nota"), null, Keys(Mod + "L")),
                Kit.Row(L.T("Barra laterale"), null, Keys(Mod + "\\")),
                Kit.Row(L.T("Cerca nelle pagine"), null, Keys(Mod + Shift + "F")),
                Kit.Row(L.T("Cerca nella pagina"), null, Keys(Mod + "F")),
                Kit.Row(L.T("Zoom della nota"), null, Keys(Mod + "+  " + Mod + "-  " + Mod + "0"))));

        Add(SettingsSections.Monitor, "pulse",
            Kit.Header(L.T("Come lavori"), first: true),
            Kit.Group(_workNotes, _workManual, _workMonitor),
            Kit.Header(L.T("Controllo automatico")),
            Kit.Group(
                Kit.Row(L.T("Controlla da solo gli host della nota"), L.T("Senza notifiche: il risultato si vede nei colori degli indirizzi."), _monitor),
                _monitorRow));

        Add(SettingsSections.Scan, "radar",
            Kit.Header(L.T("Porte"), first: true),
            Kit.Group(
                Kit.Block(L.T("Porte da provare su ogni host"), null, _ports, Spaced(_portsInfo, 6)),
                Kit.Row(L.T("Analizza anche chi non risponde al ping"), L.T("Molti firewall scartano il ping ma rispondono sulle porte: più lento, più completo."), _deadHosts),
                Kit.Row(L.T("Verifica le porte degli host offline"), L.T("Prima di segnare spento chi non risponde al ping, prova le porte comuni e quelle che aveva aperte: è acceso anche chi rifiuta la connessione. Vale anche per il controllo e il monitoraggio."), _offlinePorts)),
            Kit.Header(L.T("Ritmo")),
            Kit.Group(
                Kit.Row(L.T("Host analizzati insieme"), null, Kit.Measure(_threads, "")),
                Kit.Row(L.T("Connessioni aperte insieme"), L.T("Il sistema ha un numero finito di porte: alzare gli host senza alzare le connessioni non rende."), Kit.Measure(_sockets, "")),
                Kit.Row(L.T("Ping per host"), null, Kit.Measure(_pingCount, "")),
                Kit.Row(L.T("Attesa del ping"), null, Kit.Measure(_pingMs, "ms")),
                Kit.Row(L.T("Attesa di una porta"), null, Kit.Measure(_portMs, "ms"))),
            Kit.Header(L.T("Risultati")),
            Kit.Group(
                Kit.Row(L.T("Ricorda gli host trovati"), L.T("Quelli di un'analisi per intervallo, fuori dalla nota e dai gruppi: restano anche alla prossima apertura, con quando si sono visti l'ultima volta."), _keepFound)));

        Add(SettingsSections.Probe, "tray",
            Kit.Header(L.T("Nomi"), first: true),
            Kit.Group(
                Kit.Row(L.T("Nome host via DNS inverso"), null, _dns),
                _dnsRow,
                Kit.Row(L.T("Nome, gruppo e MAC via NetBIOS"), null, _netBios),
                Kit.Row(L.T("Nome via mDNS (Bonjour)"), null, _mdns)),
            Kit.Header(L.T("Servizi")),
            Services(),
            Kit.Header(L.T("Produttori dei MAC")),
            Kit.Group(Kit.Row(L.T("Database IEEE"), null, _oui).With(row => ((StackPanel)row.Children[0]).Children.Add(_ouiInfo))));

        Add(SettingsSections.Access, "key",
            Kit.Header(L.T("Accessi per apparato"), first: true),
            Kit.Group(_accessHost),
            Kit.Header(L.T("SNMP predefinito")),
            DefaultSnmp(),
            Kit.Header(L.T("Come si sceglie")),
            Kit.Group(
                Kit.IconRow("map", "Blue", L.T("Scelto sulla scheda"), L.T("L'accesso scelto sulla scheda dell'apparato, nella mappa (SNMP o API › Accesso): vale per qualunque apparato, router e firewall compresi.")),
                Kit.IconRow("network", "Blue", L.T("Che vale per il suo indirizzo"), L.T("Altrimenti il primo accesso che, con «Vale per», copre il suo indirizzo, la sua rete o il suo nome.")),
                Kit.IconRow("settings", "Blue", L.T("L'SNMP predefinito"), L.T("Altrimenti quello qui sopra.")),
                Kit.IconRow("search", "Accent", L.T("Esplora"), L.T("Da una console UniFi letta con l'API arrivano tutti i suoi apparati, con porte, uplink, client e reti. Da uno switch o un router: i vicini LLDP, CDP e MNDP, ognuno col suo accesso."))),
            Kit.Header(L.T("Sicurezza")),
            Kit.Group(
                Kit.IconRow("lock", "Green", L.T("Credenziali nelle Impostazioni"), L.T("Cifrate con la cassaforte quando c'è. Sulla mappa e nella nota c'è solo il nome dell'accesso.")),
                Kit.IconRow("shield", "Green", L.T("Solo la rete locale"), L.T("SNMP e API solo verso indirizzi privati, senza proxy né redirezioni: le credenziali non escono dalla rete.")),
                Kit.IconRow("key", "Green", L.T("Certificati ricordati"), L.T("Il primo certificato fatto da sé di una console o di un router si ricorda per il suo indirizzo; poi vale solo quello, come con SSH.")),
                Kit.IconRow("user", "Orange", L.T("Utenti di sola lettura"), L.T("SNMPv3 con autenticazione e cifratura, un utente del gruppo read su MikroTik, una chiave UniFi solo per DuckNote."))));

        AddPanel(SettingsSections.Vault, "lock", new Border { Padding = new Thickness(24, 0, 24, 12), Child = _vault.With(vault => vault.MaxWidth = ColumnWide) });

        Add(SettingsSections.Updates, "refresh",
            Kit.Header(L.T("Versione"), first: true),
            Kit.Group(
                Kit.Row($"DuckNote {UpdateFeed.Describe(AppUpdates.Current)}", null, _updateButton).With(row => ((StackPanel)row.Children[0]).Children.Add(_updateText)),
                Kit.Row(L.T("Controlla all'avvio"),
                    L.T("Una richiesta anonima a GitHub per sapere se c'è una versione nuova: se c'è, si scarica, si verifica con la sua impronta e si installa alla chiusura. La nota non esce mai dal computer."), _checkUpdates)),
            Kit.Header(L.T("Verifica del codice")),
            Kit.Group(Kit.Block(L.T("SHA-256 dell'eseguibile in uso"), L.T("Da confrontare con le somme pubblicate con ogni release."), _fingerprint, _fingerprintPath)));

        Add(SettingsSections.System, "info",
            Kit.Header(L.T("Informazioni"), first: true),
            Kit.Group(
                Kit.Fact("DuckNote", _factVersion),
                Kit.Fact(L.T("Sistema"), _factSystem),
                Kit.Fact("Runtime", _factRuntime),
                Kit.Fact(L.T("Motore web"), _factEngine),
                Kit.Fact(L.T("Nella nota"), _factNote),
                Kit.Fact(L.T("Indirizzi"), _factHosts),
                Kit.Fact(L.T("Cassaforte"), _factVault),
                Kit.Fact(L.T("Salvataggio"), _factSaved),
                Kit.Row(L.T("Copia le informazioni"), L.T("Versione, sistema e contenuto della nota, senza percorsi né nomi: da incollare in una segnalazione."), copyFacts)),
            Kit.Header(L.T("Dati")),
            Kit.Group(Kit.Row(L.T("Cartella dei dati"), null, openFolder).With(row =>
            {
                ((StackPanel)row.Children[0]).Children.Add(_dataFolder);
                ((StackPanel)row.Children[0]).Children.Add(_dataSize);
            })),
            Kit.Note(L.T("La variabile DUCKNOTE_HOME sposta tutto altrove, per esempio su una chiavetta.")).With(note => note.Margin = new Thickness(16, 8, 16, 0)),
            Kit.Header(L.T("Disinstallazione")),
            Danger(Kit.Group(Kit.Row(L.T("Cancella tutti i dati"),
                L.T("Nota, copie, impostazioni, scansioni e cassaforte: i byte vengono sovrascritti, poi i file rimossi. Non si torna indietro."), wipe))));

        Content = BuildPage();

        Load();
        Open(SettingsSections.Look, animate: false);
        _loading = false;
    }

    private AppSettings S => _ws.Settings;

    /// <summary>Un'impostazione che conta per la finestra (il monitoraggio) e' cambiata.</summary>
    public event Action? Changed;

    /// <summary>Porta in primo piano la Cassaforte.</summary>
    public void ShowVault()
    {
        Open(SettingsSections.Vault);
        _vault.Offer();
    }

    /// <summary>Porta in primo piano gli Accessi («Gestisci accessi…» dalla mappa).</summary>
    public void ShowAccesses() => Open(SettingsSections.Access);

    /// <summary>Porta in primo piano il Monitoraggio (il modo di lavorare).</summary>
    public void ShowScan() => Open(SettingsSections.Monitor);

    public void OnShown()
    {
        _loading = true;
        Load();
        _loading = false;

        // leggono il disco: solo a pagina aperta, mai mentre DuckNote parte
        ShowFingerprint();
        ShowFacts();

        if (_section == SettingsSections.Vault)
        {
            _vault.OnShown();
        }
    }

    public void OnHidden()
    {
    }

    private void Load()
    {
        (S.Language == L.Italian ? _italian : _english).IsChecked = true;
        _restart.IsVisible = S.Language != L.Code;
        (S.FollowSystemTheme ? _themeSystem : S.Theme == "dark" ? _themeDark : _themeLight).IsChecked = true;

        _autosave.IsChecked = S.AutosaveEnabled;
        _autosaveMs.Text = Number(S.AutosaveDebounceMs);
        _enterContinues.IsChecked = S.EnterContinues;
        _keepFound.IsChecked = S.KeepFound;
        _hostMs.Text = Number(S.HostDebounceMs);

        _monitor.IsChecked = S.MonitorEnabled;
        ShowWorkMode();
        _monitorSec.Text = Number(S.MonitorIntervalSec);
        _threads.Text = Number(S.MaxThreads);
        _sockets.Text = Number(S.MaxSockets);
        _pingCount.Text = Number(S.PingCount);
        _pingMs.Text = Number(S.PingTimeoutMs);
        _portMs.Text = Number(S.PortTimeoutMs);
        _ports.Text = S.Ports;
        _portsInfo.Text = L.F($"{S.PortList().Count} porte. Separate da virgole o spazi.");
        _deadHosts.IsChecked = S.ScanDeadHosts;
        _offlinePorts.IsChecked = S.CheckPortsWhenOffline;

        _dns.IsChecked = S.ResolveDns;
        _dnsServer.Text = S.DnsServer;
        _netBios.IsChecked = S.ProbeNetBios;
        _mdns.IsChecked = S.ProbeMdns;
        _ssdp.IsChecked = S.ProbeSsdp;
        _banners.IsChecked = S.ProbeBanners;
        _snmp.IsChecked = S.ProbeSnmp;
        _community.Text = S.SnmpCommunity;
        _snmpVersion.SelectedIndex = Math.Max(0, Array.FindIndex(SnmpVersions, item => item.Value == S.SnmpVersion));
        _snmpAuth.SelectedIndex = Math.Max(0, Array.IndexOf(SnmpAuths, SnmpCredentials.ParseAuth(S.SnmpAuthProtocol)));
        _snmpPriv.SelectedIndex = Math.Max(0, Array.IndexOf(SnmpPrivs, SnmpCredentials.ParsePriv(S.SnmpPrivProtocol)));
        _snmpUser.Text = S.SnmpUser;
        _snmpAuthPwd.Text = S.SnmpAuthPassword;
        _snmpPrivPwd.Text = S.SnmpPrivPassword;
        _snmpContext.Text = S.SnmpContext;
        ShowSnmpV3();
        ShowAccess();
        _shares.IsChecked = S.ProbeShares;
        _wmi.IsChecked = S.ProbeWmi;
        _checkUpdates.IsChecked = S.CheckUpdates;
        ShowUpdate();
        ShowOui();

        ShowFollowers();
        _dataFolder.Text = AppPaths.Folder;
    }

    // ------------------------------------------------------------------ informazioni

    /// <summary>
    /// La scheda Informazioni: la versione, il sistema, il runtime, il motore della mappa, cosa
    /// c'e' nella nota, la cassaforte, l'ultimo salvataggio; e quanto occupa la cartella dei
    /// dati, contata in background.
    /// </summary>
    private async void ShowFacts()
    {
        bool bundle = AppContext.BaseDirectory.Contains(".app/Contents/", StringComparison.Ordinal);
        string commit = AppUpdates.Commit.Length > 0 ? $" (commit {AppUpdates.Commit})" : string.Empty;
        _factVersion.Text = $"{UpdateFeed.Describe(AppUpdates.Current)}{commit}{(bundle ? L.T(", app per macOS") : string.Empty)}";
        _factSystem.Text = AppFacts.System();
        _factRuntime.Text = AppFacts.Runtime();
        _factEngine.Text = OperatingSystem.IsMacOS() ? L.T("WebKit di macOS (lo stesso di Safari)") : OperatingSystem.IsWindows() ? "WebView2" : "WebKitGTK";
        NoteFacts note = AppFacts.Note(_ws.Book.Sheets.Count, _ws.Book.Map, _ws.Book.Calendar, _ws.Book.Groups);
        _factNote.Text = note.Text;
        _factHosts.Text = L.F($"{AppFacts.Count(_ws.NoteHostCount, L.T("indirizzo"), L.T("indirizzi"))} nelle pagine · {AppFacts.Count(_ws.MonitoredCount, L.T("controllato"), L.T("controllati"))} dal monitoraggio");
        _factVault.Text = _ws.Vault.IsOpen
            ? L.F($"attiva: la nota è cifrata sul disco con {(_ws.Vault.Kdf?.Algorithm == DuckNote.Core.Crypto.KdfAlgorithm.LegacyDuck ? L.T("la derivazione storica (formato 2)") : "Argon2id")}")
            : L.T("non attiva: la nota è in chiaro nella cartella dei dati");
        _factSaved.Text = DuckNote.Notes.Status.SaveStatus.Of(_ws.HasUnsaved || _ws.IsWriting, _ws.LastSaved, _ws.SaveProblem, _ws.Settings.AutosaveEnabled, "⌘S").Text;
        _dataSize.Text = L.T("Si conta quanto occupa…");
        (long Bytes, int Files) folder = await Task.Run(() => AppFacts.Folder(AppPaths.Folder));
        _dataSize.Text = AppFacts.FolderText(folder);
    }

    /// <summary>Le informazioni negli appunti, per una segnalazione: senza percorsi ne' nomi.</summary>
    private async Task OnCopyFacts()
    {
        string text = string.Join(Environment.NewLine,
            $"DuckNote {_factVersion.Text}",
            L.F($"Sistema: {_factSystem.Text}"),
            $"Runtime: {_factRuntime.Text}",
            L.F($"Motore web: {_factEngine.Text}"),
            L.F($"Nella nota: {_factNote.Text?.Replace(Environment.NewLine, " · ", StringComparison.Ordinal)}"),
            L.F($"Indirizzi: {_factHosts.Text}"),
            L.F($"Cassaforte: {_factVault.Text}"));

        if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(text);
            _ws.Say(L.T("Informazioni copiate: versione, sistema e contenuto, senza percorsi né nomi."));
        }
    }

    // ------------------------------------------------------------------ aspetto

    /// <summary>La lingua scelta si salva subito; i testi cambiano quando DuckNote riparte.</summary>
    private void OnLanguage()
    {
        if (_loading)
        {
            return;
        }

        S.Language = _italian.IsChecked == true ? L.Italian : L.English;
        S.LanguageAsked = true;
        S.Save();
        Motion.Reveal(_restart, S.Language != L.Code);
    }

    /// <summary>Si chiude come sempre, salvando, e si riapre (un aggiornamento pronto s'installa intanto).</summary>
    private void OnRestart()
    {
        if (!AppUpdates.Session.IsReady || !AppUpdates.Session.InstallNow())
        {
            Relaunch.Wanted = true;
        }

        (TopLevel.GetTopLevel(this) as Window)?.Close();
    }

    private void OnTheme()
    {
        if (_loading)
        {
            return;
        }

        S.FollowSystemTheme = _themeSystem.IsChecked == true;
        S.Theme = _themeDark.IsChecked == true ? "dark" : _themeLight.IsChecked == true ? "light" : Palette.SystemTheme();
        S.Save();
        Palette.Set(S.FollowSystemTheme ? "system" : S.Theme);
    }

    // ------------------------------------------------------------------ interruttori e numeri

    /// <summary>Il modo di lavorare scelto: segmento acceso e la sua spiegazione.</summary>
    private void ShowWorkMode()
    {
        bool was = _loading;
        _loading = true;
        _workNotes.IsChecked = S.WorkMode == WorkModes.Notes;
        _workManual.IsChecked = S.WorkMode == WorkModes.Manual;
        _workMonitor.IsChecked = S.WorkMode == WorkModes.Monitor;
        _monitor.IsChecked = S.MonitorEnabled;
        _loading = was;
        ShowFollowers();
    }

    /// <summary>Le righe che valgono solo con un interruttore acceso.</summary>
    private void ShowFollowers()
    {
        Kit.Follow(_autosaveRow, _autosave.IsChecked == true);
        Kit.Follow(_monitorRow, _monitor.IsChecked == true);
        Kit.Follow(_dnsRow, _dns.IsChecked == true);
    }

    private void OnSwitch()
    {
        if (_loading)
        {
            return;
        }

        ShowFollowers();

        S.AutosaveEnabled = _autosave.IsChecked == true;
        S.EnterContinues = _enterContinues.IsChecked == true;

        // acceso a mano con i controlli manuali: e' una scelta di monitorare
        if (_monitor.IsChecked == true && !_ws.AutomaticAllowed)
        {
            _ws.SetWorkMode(WorkModes.Monitor);
            ShowWorkMode();
        }

        S.MonitorEnabled = _monitor.IsChecked == true;
        S.ScanDeadHosts = _deadHosts.IsChecked == true;
        S.CheckPortsWhenOffline = _offlinePorts.IsChecked == true;
        S.ResolveDns = _dns.IsChecked == true;
        S.ProbeNetBios = _netBios.IsChecked == true;
        S.ProbeMdns = _mdns.IsChecked == true;
        S.ProbeSsdp = _ssdp.IsChecked == true;
        S.ProbeBanners = _banners.IsChecked == true;
        S.ProbeSnmp = _snmp.IsChecked == true;
        S.ProbeShares = _shares.IsChecked == true;
        S.ProbeWmi = _wmi.IsChecked == true;
        S.CheckUpdates = _checkUpdates.IsChecked == true;
        S.Save();
        _ws.StartTimers();
        Changed?.Invoke();
    }

    private void OnNumbers()
    {
        if (_loading)
        {
            return;
        }

        S.AutosaveDebounceMs = Read(_autosaveMs, S.AutosaveDebounceMs, 200, 60000);
        S.HostDebounceMs = Read(_hostMs, S.HostDebounceMs, 500, 30000);
        S.MonitorIntervalSec = Read(_monitorSec, S.MonitorIntervalSec, 10, 86400);
        S.MaxThreads = Read(_threads, S.MaxThreads, 1, 1024);
        S.MaxSockets = Read(_sockets, S.MaxSockets, 16, 4096);
        S.PingCount = Read(_pingCount, S.PingCount, 1, 10);
        S.PingTimeoutMs = Read(_pingMs, S.PingTimeoutMs, 100, 10000);
        S.PortTimeoutMs = Read(_portMs, S.PortTimeoutMs, 50, 10000);
        S.Save();
        _ws.StartTimers();
        Changed?.Invoke();
    }

    private void OnPorts()
    {
        if (_loading)
        {
            return;
        }

        S.Ports = _ports.Text?.Trim() ?? string.Empty;
        S.Save();
        _portsInfo.Text = L.F($"{S.PortList().Count} porte. Separate da virgole o spazi.");
    }

    private void OnTexts()
    {
        if (_loading)
        {
            return;
        }

        S.DnsServer = _dnsServer.Text?.Trim() ?? string.Empty;
        string community = _community.Text?.Trim() ?? string.Empty;
        S.SnmpCommunity = community.Length > 0 ? community : "public";
        S.SnmpUser = _snmpUser.Text?.Trim() ?? string.Empty;
        S.SnmpAuthPassword = _snmpAuthPwd.Text ?? string.Empty;
        S.SnmpPrivPassword = _snmpPrivPwd.Text ?? string.Empty;
        S.SnmpContext = _snmpContext.Text?.Trim() ?? string.Empty;
        S.Save();

        // i protocolli v3 trovati con le credenziali di prima non valgono piu'; la mappa sa se c'e' l'utente v3
        _ws.SnmpDefaultEdited();
    }

    /// <summary>Le versioni di SNMP come le scrive l'impostazione e come si leggono.</summary>
    private static readonly (string Value, string Label)[] SnmpVersions = [("2c", L.T("1 e 2c (community)")), ("3", L.T("3 (utente)")), ("3+2c", L.T("3, poi 2c"))];

    private static readonly SnmpAuth[] SnmpAuths = [SnmpAuth.Auto, SnmpAuth.Md5, SnmpAuth.Sha1, SnmpAuth.Sha224, SnmpAuth.Sha256, SnmpAuth.Sha384, SnmpAuth.Sha512];

    private static readonly SnmpPriv[] SnmpPrivs = [SnmpPriv.Auto, SnmpPriv.None, SnmpPriv.Des, SnmpPriv.Aes128, SnmpPriv.Aes192, SnmpPriv.Aes256, SnmpPriv.Aes192Cisco, SnmpPriv.Aes256Cisco];

    /// <summary>Versione, autenticazione o cifratura scelte da un menu.</summary>
    private void OnSnmpChoice()
    {
        if (_loading)
        {
            return;
        }

        S.SnmpVersion = SnmpVersions[Math.Max(0, _snmpVersion.SelectedIndex)].Value;
        S.SnmpAuthProtocol = SnmpCredentials.Name(SnmpAuths[Math.Max(0, _snmpAuth.SelectedIndex)]);
        S.SnmpPrivProtocol = SnmpCredentials.Name(SnmpPrivs[Math.Max(0, _snmpPriv.SelectedIndex)]);
        S.Save();
        _ws.SnmpDefaultEdited();
        ShowSnmpV3();
    }

    /// <summary>La community serve con v1 e v2c, l'utente solo con la versione 3.</summary>
    private void ShowSnmpV3()
    {
        Motion.Reveal(_snmpCommunityRows, S.SnmpVersion != "3");
        Motion.Reveal(_snmpV3Rows, S.SnmpVersion != "2c", 280);
    }

    /// <summary>Un menu a tendina largo come le caselle delle impostazioni.</summary>
    private static ComboBox Choices(string name, IEnumerable<string> items)
    {
        ComboBox box = new() { Width = 150, Height = 32, ItemsSource = items.ToList(), SelectedIndex = 0 };
        Avalonia.Automation.AutomationProperties.SetName(box, name);
        return box;
    }

    /// <summary>Righe che si nascondono insieme, ognuna col suo separatore davanti.</summary>
    private static void Fill(StackPanel panel, params Control[] rows)
    {
        foreach (Control row in rows)
        {
            panel.Children.Add(Kit.Sep());
            panel.Children.Add(row);
        }
    }

    /// <summary>Un numero fuori misura torna nel suo intervallo; uno illeggibile resta quello di prima.</summary>
    private static int Read(TextBox field, int current, int least, int most)
    {
        int value = int.TryParse(field.Text, NumberStyles.Integer, CultureInfo.CurrentCulture, out int typed)
            ? Math.Clamp(typed, least, most)
            : current;

        if (field.Text != Number(value))
        {
            field.Text = Number(value);
            Kit.Shake(field);
        }

        return value;
    }

    private static string Number(int value) => value.ToString(CultureInfo.CurrentCulture);

    /// <summary>Invio in una casella conferma il valore, come uscirne: le impostazioni valgono subito.</summary>
    private static void Confirmed(TextBox box, Action apply)
    {
        box.LostFocus += (_, _) => apply();
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                apply();
            }
        };
    }

    // ------------------------------------------------------------------ aggiornamenti

    private void ShowUpdate()
    {
        UpdateSession updates = AppUpdates.Session;
        Motion.Reword(_updateText, updates.Message.Length > 0 ? updates.Message : L.T("Non ancora controllato in questo avvio."));
        _updateButton.IsEnabled = !updates.IsChecking;
        _updateButton.Content = updates.IsChecking ? L.T("Controllo...")
            : updates.IsReady ? L.T("Riavvia e aggiorna")
            : updates.CanOpenDownloaded ? L.T("Apri l'aggiornamento")
            : updates.Available is not null ? L.T("Apri la pagina")
            : L.T("Controlla adesso");
        // una versione nuova si vede dall'elenco, da qualunque sezione
        ShowDot(SettingsSections.Updates, updates.Available is not null || updates.IsReady || updates.CanOpenDownloaded);
    }

    private async Task OnUpdateButton()
    {
        UpdateSession updates = AppUpdates.Session;

        if (updates.IsReady)
        {
            if (updates.InstallNow() && TopLevel.GetTopLevel(this) is Window window)
            {
                window.Close();
            }

            return;
        }

        if (updates.CanOpenDownloaded)
        {
            // aperto il disco, DuckNote si chiude (salvando): l'app si puo' trascinare al posto di quella vecchia
            if (updates.OpenDownloaded() && TopLevel.GetTopLevel(this) is Window window)
            {
                window.Close();
            }

            return;
        }

        if (updates.Available is { } release)
        {
            if (TopLevel.GetTopLevel(this)?.Launcher is { } launcher)
            {
                await launcher.LaunchUriAsync(release.Page);
            }

            return;
        }

        await updates.CheckAsync();
    }

    // ------------------------------------------------------------------ produttori

    private void ShowOui()
    {
        _ouiInfo.Text = File.Exists(AppPaths.Oui)
            ? L.F(CultureInfo.CurrentCulture, $"{_ws.Session.Vendors:N0} produttori, oui.txt del {File.GetLastWriteTime(AppPaths.Oui):d}.")
            : L.F(CultureInfo.CurrentCulture, $"{_ws.Session.Vendors:N0} produttori dalla tabella integrata.");
    }

    private async Task OnOui()
    {
        object? before = _oui.Content;
        _oui.IsEnabled = false;
        _oui.Content = L.T("Scaricamento...");

        try
        {
            using HttpClient http = new() { Timeout = TimeSpan.FromMinutes(2) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("DuckNote");
            byte[] registry = await http.GetByteArrayAsync(IeeeRegistry);

            if (registry.Length < 100_000)
            {
                throw new InvalidDataException(L.T("il file arrivato è troppo piccolo per essere il registro IEEE"));
            }

            AppPaths.Ensure();
            await File.WriteAllBytesAsync(AppPaths.Oui, registry);
            _ws.Session.ReloadVendors();
            ShowOui();
            Notices.Current?.Success(L.T("Produttori aggiornati"), _ouiInfo.Text ?? string.Empty);
        }
        catch (Exception problem) when (problem is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Notices.Current?.Error(L.T("Aggiornamento non riuscito"), problem.Message);
        }
        finally
        {
            _oui.Content = before;
            _oui.IsEnabled = true;
        }
    }

    // ------------------------------------------------------------------ sistema

    private async void ShowFingerprint()
    {
        string? path = Environment.ProcessPath;
        _fingerprintPath.Text = path ?? string.Empty;

        if (path is null)
        {
            _fingerprint.Text = L.T("non disponibile");
            return;
        }

        if (string.IsNullOrEmpty(_fingerprint.Text))
        {
            _fingerprint.Text = L.T("Si calcola…");
        }

        try
        {
            _fingerprint.Text = await AppFacts.Sum(path);
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
            _fingerprint.Text = L.T("non leggibile: ") + problem.Message;
        }
    }

    private async Task OnOpenFolder()
    {
        try
        {
            AppPaths.Ensure();

            if (TopLevel.GetTopLevel(this)?.Launcher is not { } launcher || !await launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(AppPaths.Folder)))
            {
                _ws.Say(L.T("La cartella non si apre da qui: ") + AppPaths.Folder);
            }
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _ws.Say(L.T("La cartella non si apre: ") + problem.Message);
        }
    }

    private async Task OnWipe()
    {
        if (TopLevel.GetTopLevel(this) is not Window owner
            || !await Message.Ask(owner, L.T("Cancellare tutti i dati?"),
                L.F($"Ogni file in {AppPaths.Folder} viene sovrascritto e rimosso: nota, copie, impostazioni, scansioni e cassaforte. Non si torna indietro."),
                L.T("Cancella tutto"), danger: true))
        {
            return;
        }

        _ws.Wipe();

        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.Shutdown();
        }
    }

    // ------------------------------------------------------------------ pezzi

    private Border Services()
    {
        List<Control> rows =
        [
            Kit.Row(L.T("Descrizione via SSDP/UPnP"), null, _ssdp),
            Kit.Row(L.T("Banner, titolo web e certificato TLS"), null, _banners),
            Kit.Row(L.T("Interrogazione SNMP"), L.T("Con l'SNMP predefinito della sezione Accessi."), _snmp),
            Kit.Row(L.T("Condivisioni SMB"), OperatingSystem.IsMacOS() ? L.T("Più lento. Usa smbutil del sistema.") : L.T("Più lento."), _shares)
        ];

        // l'inventario WMI c'e' solo su Windows: altrove la riga non avrebbe effetto
        if (OperatingSystem.IsWindows())
        {
            rows.Add(Kit.Row(L.T("Inventario via WMI/WinRM"), L.T("Credenziali dell'utente corrente; fuori dominio serve un account locale."), _wmi));
        }

        return Kit.Group([.. rows]);
    }

    /// <summary>L'SNMP di chi non ha un accesso suo: la versione, poi la community o l'utente v3 a seconda di quella.</summary>
    private Border DefaultSnmp()
    {
        Grid version = Kit.Row(L.T("Versione SNMP"), L.T("Per la mappa e l'analisi. Gli apparati UniFi usano v3 con SHA e AES-128."), _snmpVersion);
        Fill(_snmpCommunityRows, Kit.Row(L.T("Community SNMP"), null, _community));
        Fill(_snmpV3Rows,
            Kit.Row(L.T("Utente SNMPv3"), null, _snmpUser),
            Kit.Row(L.T("Autenticazione"), L.T("Automatica: la cerca DuckNote."), _snmpAuth),
            Kit.Row("Password", L.T("Vuota: niente firma né cifratura. Cifrata sul disco solo con la cassaforte."), _snmpAuthPwd),
            Kit.Row(L.T("Cifratura"), null, _snmpPriv),
            Kit.Row(L.T("Password di cifratura"), L.T("Vuota: la stessa dell'autenticazione."), _snmpPrivPwd),
            Kit.Row(L.T("Contesto"), L.T("Quasi sempre vuoto."), _snmpContext));

        Border group = Kit.Group(version);
        Avalonia.Controls.Controls lines = ((StackPanel)group.Child!).Children;
        lines.Add(_snmpCommunityRows);
        lines.Add(_snmpV3Rows);
        return group;
    }

    // ------------------------------------------------------------------ accessi

    /// <summary>L'elenco degli accessi: uno per riga, col tipo, il riassunto e a chi vale; in fondo «Aggiungi».</summary>
    private void ShowAccess()
    {
        _accessHost.Children.Clear();
        bool locked = _ws.IsLocked;
        int count = S.AccessProfiles.Count;
        foreach (AccessProfile profile in locked ? [] : S.AccessProfiles)
        {
            Grid row = AccessRow(profile);
            _accessHost.Children.Add(row);
            _accessHost.Children.Add(Kit.Sep());

            // quello appena scritto arriva da solo; l'elenco si rifa' due volte (anche per l'avviso
            // della nota), quindi vale per un attimo e non per una chiamata
            if (ReferenceEquals(profile, _written) && DateTime.UtcNow - _writtenAt < TimeSpan.FromMilliseconds(600))
            {
                Motion.Arrive(row);
            }
        }

        string note = locked
            ? L.T("Sblocca la nota per vedere e modificare gli accessi: le loro credenziali stanno nella cassaforte.")
            : count == 0
                ? L.T("Tutti gli apparati usano l'SNMP predefinito. Aggiungi un accesso per SNMP v3 o v1, una community diversa, l'API di UniFi o di MikroTik.")
                : L.T("SNMP v1, v2c o v3, oppure l'API di UniFi e MikroTik: per router, firewall, switch, access point e NAS.");
        _addAccess.IsEnabled = !locked && count < AccessProfiles.Most;

        // il pulsante e' sempre lo stesso: lascia la riga di prima per entrare nella nuova
        if (_addAccess.Parent is Panel previous)
        {
            previous.Children.Remove(_addAccess);
        }

        _accessHost.Children.Add(Kit.Row(locked ? L.T("Cassaforte chiusa") : AccessDialog.Count(count), note, _addAccess));
    }

    /// <summary>L'accesso appena aggiunto o modificato, e quando.</summary>
    private AccessProfile? _written;
    private DateTime _writtenAt;

    private Grid AccessRow(AccessProfile profile)
    {
        (string tone, string icon) = profile.Kind switch
        {
            AccessProfile.UniFi => ("Blue", "code"),
            AccessProfile.MikroTik => ("Purple", "code"),
            _ => ("Orange", "key")
        };

        Glyph glyph = new() { Kind = icon, Width = 14, Height = 14, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        glyph.Bind(Glyph.ForegroundProperty, glyph.GetResourceObservable(tone));
        Border badge = new() { Width = 30, Height = 30, CornerRadius = new CornerRadius(15), Child = glyph, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
        badge.Bind(Border.BackgroundProperty, badge.GetResourceObservable(tone + "Soft"));

        Button edit = new() { Theme = Themes.Of("Soft"), Content = L.T("Modifica") };
        edit.Click += async (_, _) => await EditAccess(profile);
        Avalonia.Automation.AutomationProperties.SetName(edit, L.F($"Modifica l'accesso {profile.Name}"));

        Grid row = Kit.Row(profile.Name, Describe(profile), edit);
        row.ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto");
        Control texts = row.Children[0];
        Grid.SetColumn(texts, 1);
        Grid.SetColumn(edit, 2);
        row.Children.Insert(0, badge);
        return row;
    }

    /// <summary>"SNMPv3 · SHA/AES-128 · vale per 10.0.0.0/24 e sw-*", "API UniFi · 192.168.1.1 · solo dove lo scegli sulla mappa".</summary>
    private static string Describe(AccessProfile profile)
    {
        IReadOnlyList<string> hosts = profile.HostPatterns();
        string where = hosts.Count switch
        {
            0 => L.T("solo dove lo scegli sulla mappa"),
            1 => L.F($"vale per {hosts[0]}"),
            2 => L.F($"vale per {hosts[0]} e {hosts[1]}"),
            _ => L.F($"vale per {hosts[0]}, {hosts[1]} e altri {hosts.Count - 2}")
        };
        string pins = profile.Certificates.Count switch
        {
            0 => string.Empty,
            1 => L.T(" · 1 certificato ricordato"),
            _ => L.F($" · {profile.Certificates.Count} certificati ricordati")
        };
        return $"{profile.Summary()} · {where}{pins}";
    }

    /// <summary>La finestra dell'accesso: nuovo (null) o da modificare; al ritorno si salva, le letture ripartono.</summary>
    private async Task EditAccess(AccessProfile? profile)
    {
        if (_ws.IsLocked)
        {
            ShowAccess();
            return;
        }

        List<AccessProfile> others = [.. S.AccessProfiles.Where(one => !ReferenceEquals(one, profile))];
        string before = profile?.Name.Trim() ?? string.Empty;
        if (await AccessDialog.Ask(TopLevel.GetTopLevel(this) as Window, profile, others, _ws.Snmp) is not { } choice || _ws.IsLocked)
        {
            return;
        }

        int index = profile is null ? -1 : S.AccessProfiles.IndexOf(profile);
        (_written, _writtenAt) = (choice.Removed ? null : choice.Profile, DateTime.UtcNow);

        if (choice.Removed)
        {
            S.AccessProfiles.Remove(choice.Profile);
            Notices.Current?.Info(L.T("Accesso eliminato"), L.F($"«{choice.Profile.Name}» non c'è più: gli apparati che lo usavano tornano all'SNMP predefinito o all'accesso del loro indirizzo."));
        }
        else if (index >= 0)
        {
            S.AccessProfiles[index] = choice.Profile;
        }
        else
        {
            S.AccessProfiles.Add(choice.Profile);
            Notices.Current?.Success(L.T("Accesso aggiunto"), L.F($"«{choice.Profile.Name}» si sceglie sulla scheda degli apparati della mappa{(choice.Profile.HostPatterns().Count > 0 ? L.T(" e vale da solo per gli indirizzi che hai scritto") : string.Empty)}."));
        }

        _ws.AccessEdited();

        // rinominato: gli apparati delle mappe che lo usavano seguono il nome nuovo
        if (!choice.Removed && before.Length > 0 && !string.Equals(before, choice.Profile.Name.Trim(), StringComparison.Ordinal))
        {
            _ws.RenameAccess(before, choice.Profile.Name.Trim());
        }

        ShowAccess();
    }

    private static RadioButton Work(string mode, string icon, string tone) =>
        Kit.Choice(new RadioButton { GroupName = "workmode" }, icon, tone, WorkModes.Label(mode), WorkModes.Describe(mode));

    private static string Mod => OperatingSystem.IsMacOS() ? "⌘" : "Ctrl+";

    private static string Shift => OperatingSystem.IsMacOS() ? "⇧" : L.T("Maiusc+");

    private static Border Keys(string text)
    {
        TextBlock keys = new() { Text = text, FontFamily = Mono, FontSize = 11.5 };
        keys.Bind(TextBlock.ForegroundProperty, keys.GetResourceObservable("LabelSecondary"));
        Border chip = new() { Child = keys, Padding = new Thickness(8, 2), CornerRadius = new CornerRadius(6) };
        chip.Bind(Border.BackgroundProperty, chip.GetResourceObservable("BgPressed"));
        return chip;
    }

    private static T Spaced<T>(T control, double top) where T : Control
    {
        control.Margin = new Thickness(control.Margin.Left, top, control.Margin.Right, control.Margin.Bottom);
        return control;
    }

    private static Border Danger(Border group)
    {
        group.Bind(Border.BorderBrushProperty, group.GetResourceObservable("RedBorder"));
        return group;
    }

    private static FontFamily Mono =>
        Application.Current?.TryFindResource("Mono", out object? family) == true && family is FontFamily mono ? mono : FontFamily.Default;
}

internal static class Tweaks
{
    /// <summary>Un ritocco al volo su un controllo appena creato, senza spezzare l'espressione.</summary>
    public static T With<T>(this T control, Action<T> change)
    {
        change(control);
        return control;
    }
}
