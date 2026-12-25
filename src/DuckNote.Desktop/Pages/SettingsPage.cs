using System.Globalization;
using System.Security.Cryptography;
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
/// Le impostazioni a schede, come nella versione WPF: un blocco centrato, largo al massimo 1100,
/// con i gruppi su due colonne. Ogni modifica vale subito: niente tasto Salva.
/// </summary>
public sealed class SettingsPage : UserControl, IDuckPage
{
    private const string IeeeRegistry = "https://standards-oui.ieee.org/oui/oui.txt";

    private static readonly string SystemName =
        OperatingSystem.IsMacOS() ? "macOS" : OperatingSystem.IsWindows() ? "Windows" : "il sistema";

    private static readonly (string Art, string Title, string Sub)[] Sections =
    [
        ("settings", "Aspetto", $"Tema chiaro, scuro o come {SystemName}."),
        ("note", "Nota", "Quando si salva, e quando una parola scritta diventa un host da controllare."),
        ("network", "Scansione", "Il monitoraggio degli host della nota, il ritmo delle analisi e le porte da provare."),
        ("hosts", "Raccolta", "Cosa chiedere a ogni host: nomi, produttori, servizi, inventario."),
        ("password", "Accessi", "Come DuckNote legge router, firewall, switch, access point e NAS: SNMP v1, v2c, v3 o l'API di UniFi e MikroTik."),
        ("vault", "Cassaforte", string.Empty),
        ("system", "Sistema", "Versione e sistema, cosa c'è nella nota, dove stanno i dati, la verifica dell'eseguibile.")
    ];

    /// <summary>La scheda degli accessi (dopo Aspetto, Nota, Scansione, Raccolta).</summary>
    private const int AccessTab = 4;

    /// <summary>La scheda della cassaforte (dopo Aspetto, Nota, Scansione, Raccolta, Accessi).</summary>
    private const int VaultTab = 5;

    private readonly Workspace _ws;
    private readonly VaultPanel _vault;
    private readonly RadioButton[] _tabs;
    private readonly Control[] _panels;
    private readonly Image _art = new() { Width = 52, Height = 52, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _overline = new() { FontSize = 11, FontWeight = FontWeight.Bold, LetterSpacing = 0.6 };
    private readonly TextBlock _sub = new() { TextWrapping = TextWrapping.Wrap };
    private int _section;
    private bool _loading = true;

    // aspetto
    private readonly RadioButton _themeSystem;
    private readonly RadioButton _themeLight;
    private readonly RadioButton _themeDark;

    // nota
    private readonly OnOff _autosave;
    private readonly TextBox _autosaveMs = Kit.Number(90, "1200");
    private readonly TextBox _hostMs = Kit.Number(90, "5000");

    // scansione
    private readonly OnOff _monitor;
    private readonly RadioButton _workNotes;
    private readonly RadioButton _workManual;
    private readonly RadioButton _workMonitor;
    private readonly TextBlock _workNote = new() { TextWrapping = TextWrapping.Wrap, FontSize = 11.5, Margin = new Thickness(0, 2, 0, 0) };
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
    private readonly Button _oui = new() { Content = "Aggiorna" };
    private readonly TextBlock _ouiInfo = Kit.Note(string.Empty);
    private readonly OnOff _ssdp;
    private readonly OnOff _banners;
    private readonly OnOff _snmp;
    private readonly TextBox _community = new() { Width = 150, PlaceholderText = "public", Height = 32 };
    private readonly ComboBox _snmpVersion = Choices("Versione SNMP", SnmpVersions.Select(item => item.Label));
    private readonly TextBox _snmpUser = new() { Width = 150, PlaceholderText = "utente", Height = 32 };
    private readonly ComboBox _snmpAuth = Choices("Autenticazione SNMPv3", SnmpAuths.Select(item => SnmpCredentials.Label(item)));
    private readonly TextBox _snmpAuthPwd = new() { Width = 150, Height = 32, PasswordChar = '●' };
    private readonly ComboBox _snmpPriv = Choices("Cifratura SNMPv3", SnmpPrivs.Select(item => SnmpCredentials.Label(item)));
    private readonly TextBox _snmpPrivPwd = new() { Width = 150, Height = 32, PasswordChar = '●' };
    private readonly TextBox _snmpContext = new() { Width = 150, PlaceholderText = "nessuno", Height = 32 };
    private readonly StackPanel _snmpCommunityRows = new();
    private readonly StackPanel _snmpV3Rows = new();
    private readonly OnOff _shares;
    private readonly OnOff _wmi;

    // accessi
    private readonly StackPanel _accessHost = new();
    private readonly Button _addAccess = Kit.Labelled("Soft", "add", "Aggiungi un accesso");

    // aggiornamenti
    private readonly OnOff _checkUpdates;
    private readonly TextBlock _updateText = Kit.Note(string.Empty);
    private readonly Button _updateButton = new() { Content = "Controlla adesso" };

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
            if (_section == VaultTab)
            {
                _sub.Text = _vault.Summary;
            }
        };

        _themeSystem = Segment("theme", $"Come {SystemName}");
        _themeLight = Segment("theme", "Chiaro");
        _themeDark = Segment("theme", "Scuro");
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
        _monitor = Kit.Switch(false, _ => OnSwitch());
        _workNotes = Segment("workmode", "Solo appunti");
        _workManual = Segment("workmode", "Controlli manuali");
        _workMonitor = Segment("workmode", "Monitoraggio");
        _workNote.Bind(TextBlock.ForegroundProperty, _workNote.GetResourceObservable("LabelSecondary"));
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

        Avalonia.Automation.AutomationProperties.SetName(_snmpAuthPwd, "Password di autenticazione SNMPv3");
        Avalonia.Automation.AutomationProperties.SetName(_snmpPrivPwd, "Password di cifratura SNMPv3");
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

        Button openFolder = new() { Theme = Themes.Of("Soft"), Content = "Apri" };
        openFolder.Click += async (_, _) => await OnOpenFolder();
        Button wipe = new() { Theme = Themes.Of("Danger"), Content = "Cancella tutto..." };
        wipe.Click += async (_, _) => await OnWipe();
        Button copyFacts = new() { Theme = Themes.Of("Soft"), Content = "Copia" };
        copyFacts.Click += async (_, _) => await OnCopyFacts();

        // ------------------------------------------------------------ le schede
        _panels =
        [
            Panel(Kit.Columns(
                Kit.Stack(
                    Kit.Header("Tema", first: true),
                    Kit.Group(Kit.Block("Aspetto", $"Come {SystemName} segue il sistema anche a finestra aperta.", Well(new Thickness(0, 10, 0, 0), _themeSystem, _themeLight, _themeDark)))),
                Kit.Stack(
                    Kit.Header("Scorciatoie", first: true),
                    Kit.Group(
                        Kit.Row("Blocca la nota", null, Keys(Mod + "L")),
                        Kit.Row("Barra laterale", null, Keys(Mod + "\\")),
                        Kit.Row("Cerca nei fogli", null, Keys(Mod + Shift + "F")),
                        Kit.Row("Cerca nel foglio", null, Keys(Mod + "F")),
                        Kit.Row("Zoom della nota", null, Keys(Mod + "+  " + Mod + "-  " + Mod + "0")))))),
            Panel(Kit.Columns(
                Kit.Stack(
                    Kit.Header("Salvataggio", first: true),
                    Kit.Group(
                        Kit.Row("Salvataggio automatico", "Senza, la nota si salva comunque alla chiusura e al blocco.", _autosave),
                        Kit.Row("Attesa prima di salvare (ms)", null, _autosaveMs))),
                Kit.Stack(
                    Kit.Header("Indirizzi nel testo", first: true),
                    Kit.Group(
                        Kit.Row("Una parola diventa host dopo (ms)",
                            "L'indirizzo sotto il cursore è una parola che si sta scrivendo: diventa host quando il cursore se ne va o dopo questa attesa.", _hostMs))))),
            Panel(Kit.Columns(
                Kit.Stack(
                    Kit.Header("Come lavori", first: true),
                    Kit.Group(Kit.Block("Quanto fa DuckNote da solo verso la rete", null, new StackPanel { Children = { _workNote, Well(new Thickness(0, 10, 0, 0), _workNotes, _workManual, _workMonitor) } })),
                    Kit.Header("Monitoraggio"),
                    Kit.Group(
                        Kit.Row("Controlla da solo gli host della nota", "Senza notifiche: il risultato si vede nei colori degli indirizzi.", _monitor),
                        Kit.Row("Ogni quanti secondi", null, _monitorSec)),
                    Kit.Header("Porte"),
                    Kit.Group(
                        Kit.Block("Porte da provare su ogni host", null, _ports, Spaced(_portsInfo, 6)),
                        Kit.Row("Analizza anche chi non risponde al ping", "Molti firewall scartano il ping ma rispondono sulle porte: più lento, più completo.", _deadHosts),
                        Kit.Row("Verifica le porte degli host offline", "Prima di segnare spento chi non risponde al ping, prova le porte comuni e quelle che aveva aperte: è acceso anche chi rifiuta la connessione. Vale anche per il controllo e il monitoraggio.", _offlinePorts))),
                Kit.Stack(
                    Kit.Header("Ritmo", first: true),
                    Kit.Group(
                        Kit.Row("Host analizzati insieme", null, _threads),
                        Kit.Row("Connessioni aperte insieme", "Il sistema ha un numero finito di porte: alzare gli host senza alzare le connessioni non rende.", _sockets),
                        Kit.Row("Ping per host", null, _pingCount),
                        Kit.Row("Attesa del ping (ms)", null, _pingMs),
                        Kit.Row("Attesa di una porta (ms)", null, _portMs))))),
            Panel(Kit.Columns(
                Kit.Stack(
                    Kit.Header("Nomi", first: true),
                    Kit.Group(
                        Kit.Row("Nome host via DNS inverso", null, _dns),
                        Kit.Row("Server DNS", "Vuoto: quello di sistema.", _dnsServer),
                        Kit.Row("Nome, gruppo e MAC via NetBIOS", null, _netBios),
                        Kit.Row("Nome via mDNS (Bonjour)", null, _mdns)),
                    Kit.Header("Produttori dei MAC"),
                    Kit.Group(Kit.Row("Database IEEE", null, _oui).With(row => ((StackPanel)row.Children[0]).Children.Add(_ouiInfo)))),
                Kit.Stack(
                    Kit.Header("Servizi", first: true),
                    Services()))),
            Panel(Kit.Columns(
                Kit.Stack(
                    Kit.Header("Accessi per apparato", first: true),
                    Kit.Group(_accessHost),
                    Kit.Header("Come si sceglie"),
                    Kit.Group(
                        Kit.IconRow("map", "Blue", "Scelto sulla scheda", "L'accesso scelto sulla scheda dell'apparato, nella mappa (SNMP o API › Accesso): vale per qualunque apparato, router e firewall compresi."),
                        Kit.IconRow("network", "Blue", "Che vale per il suo indirizzo", "Altrimenti il primo accesso che, con «Vale per», copre il suo indirizzo, la sua rete o il suo nome."),
                        Kit.IconRow("settings", "Blue", "L'SNMP predefinito", "Altrimenti quello qui a destra."),
                        Kit.IconRow("search", "Accent", "Esplora", "Da una console UniFi letta con l'API arrivano tutti i suoi apparati, con porte, uplink, client e reti. Da uno switch o un router: i vicini LLDP, CDP e MNDP, ognuno col suo accesso."))),
                Kit.Stack(
                    Kit.Header("SNMP predefinito", first: true),
                    DefaultSnmp(),
                    Kit.Header("Sicurezza"),
                    Kit.Group(
                        Kit.IconRow("lock", "Green", "Credenziali nelle Impostazioni", "Cifrate con la cassaforte quando c'è. Sulla mappa e nella nota c'è solo il nome dell'accesso."),
                        Kit.IconRow("shield", "Green", "Solo la rete locale", "SNMP e API solo verso indirizzi privati, senza proxy né redirezioni: le credenziali non escono dalla rete."),
                        Kit.IconRow("key", "Green", "Certificati ricordati", "Il primo certificato fatto da sé di una console o di un router si ricorda per il suo indirizzo; poi vale solo quello, come con SSH."),
                        Kit.IconRow("user", "Orange", "Utenti di sola lettura", "SNMPv3 con autenticazione e cifratura, un utente del gruppo read su MikroTik, una chiave UniFi solo per DuckNote."))))),
            _vault,
            Panel(Kit.Columns(
                Kit.Stack(
                    Kit.Header("Informazioni", first: true),
                    Kit.Group(
                        Kit.Fact("DuckNote", _factVersion),
                        Kit.Fact("Sistema", _factSystem),
                        Kit.Fact("Runtime", _factRuntime),
                        Kit.Fact("Motore web", _factEngine),
                        Kit.Fact("Nella nota", _factNote),
                        Kit.Fact("Indirizzi", _factHosts),
                        Kit.Fact("Cassaforte", _factVault),
                        Kit.Fact("Salvataggio", _factSaved),
                        Kit.Row("Copia le informazioni", "Versione, sistema e contenuto della nota, senza percorsi né nomi: da incollare in una segnalazione.", copyFacts)),
                    Kit.Header("Dati"),
                    Kit.Group(Kit.Row("Cartella dei dati", null, openFolder).With(row =>
                    {
                        ((StackPanel)row.Children[0]).Children.Add(_dataFolder);
                        ((StackPanel)row.Children[0]).Children.Add(_dataSize);
                    })),
                    Spaced(Kit.Note("La variabile DUCKNOTE_HOME sposta tutto altrove, per esempio su una chiavetta."), 8).With(note => note.Margin = new Thickness(16, 8, 16, 0))),
                Kit.Stack(
                    Kit.Header("Aggiornamenti", first: true),
                    Kit.Group(
                        Kit.Row("Controlla all'avvio",
                            "Una richiesta anonima a GitHub per sapere se c'è una versione nuova: se c'è, si scarica, si verifica con la sua impronta e si installa alla chiusura. La nota non esce mai dal computer.", _checkUpdates),
                        Kit.Row($"Versione {UpdateFeed.Describe(AppUpdates.Current)}", null, _updateButton).With(row => ((StackPanel)row.Children[0]).Children.Add(_updateText))),
                    Kit.Header("Verifica del codice"),
                    Kit.Group(Kit.Block("SHA-256 dell'eseguibile in uso", "Da confrontare con le somme pubblicate con ogni release.", _fingerprint, _fingerprintPath)),
                    Kit.Header("Disinstallazione"),
                    Danger(Kit.Group(Kit.Row("Cancella tutti i dati",
                        "Nota, copie, impostazioni, scansioni e cassaforte: i byte vengono sovrascritti, poi i file rimossi. Non si torna indietro.", wipe))))))
        ];

        _tabs =
        [
            Segment("section", "Aspetto", true),
            Segment("section", "Nota"),
            Segment("section", "Scansione"),
            Segment("section", "Raccolta"),
            Segment("section", "Accessi"),
            Segment("section", "Cassaforte"),
            Segment("section", "Sistema")
        ];

        foreach (RadioButton tab in _tabs)
        {
            tab.Height = 30;
            tab.Padding = new Thickness(10, 0);
            tab.FontSize = 12.5;
            tab.IsCheckedChanged += (_, _) =>
            {
                if (tab.IsChecked == true)
                {
                    OnSection(Array.IndexOf(_tabs, tab));
                }
            };
        }

        // ------------------------------------------------------------ pagina
        _overline.Bind(TextBlock.ForegroundProperty, _overline.GetResourceObservable("AccentInk"));
        TextBlock title = new() { Text = "Impostazioni" };
        title.Classes.Add("title");
        _sub.Classes.Add("muted");
        RenderOptions.SetBitmapInterpolationMode(_art, Avalonia.Media.Imaging.BitmapInterpolationMode.HighQuality);

        Grid head = new() { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        head.Children.Add(_art);
        StackPanel words = new() { Margin = new Thickness(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Children = { _overline, title, _sub } };
        Grid.SetColumn(words, 1);
        head.Children.Add(words);

        Border tabs = Well(new Thickness(0, 12, 0, 2), _tabs);
        tabs.HorizontalAlignment = HorizontalAlignment.Left;

        Grid host = new() { ClipToBounds = true, Margin = new Thickness(0, 6, 0, 0) };
        host.Children.AddRange(_panels);

        Grid column = new() { RowDefinitions = new RowDefinitions("Auto,Auto,*"), MaxWidth = 1100 };
        column.Children.Add(head);
        Grid.SetRow(tabs, 1);
        column.Children.Add(tabs);
        Grid.SetRow(host, 2);
        column.Children.Add(host);

        Content = new Border { Padding = new Thickness(20, 14, 20, 16), Child = column };

        Load();
        OnSection(0, animate: false);
        _loading = false;
    }

    private AppSettings S => _ws.Settings;

    /// <summary>Un'impostazione che conta per la finestra (il monitoraggio) e' cambiata.</summary>
    public event Action? Changed;

    /// <summary>Porta in primo piano la scheda Cassaforte.</summary>
    public void ShowVault()
    {
        _tabs[VaultTab].IsChecked = true;
        _vault.Offer();
    }

    /// <summary>Porta in primo piano la scheda Accessi («Gestisci accessi…» dalla mappa).</summary>
    public void ShowAccesses() => _tabs[AccessTab].IsChecked = true;

    /// <summary>Porta in primo piano la scheda Scansione (il modo di lavorare).</summary>
    public void ShowScan() => _tabs[2].IsChecked = true;

    public void OnShown()
    {
        _loading = true;
        Load();
        _loading = false;

        if (_section == VaultTab)
        {
            _vault.OnShown();
        }
    }

    public void OnHidden()
    {
    }

    private void Load()
    {
        (S.FollowSystemTheme ? _themeSystem : S.Theme == "dark" ? _themeDark : _themeLight).IsChecked = true;

        _autosave.IsChecked = S.AutosaveEnabled;
        _autosaveMs.Text = Number(S.AutosaveDebounceMs);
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
        _portsInfo.Text = $"{S.PortList().Count} porte. Separate da virgole o spazi.";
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

        _dataFolder.Text = AppPaths.Folder;
        ShowFingerprint();
        ShowFacts();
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
        _factVersion.Text = $"{UpdateFeed.Describe(AppUpdates.Current)}{commit}{(bundle ? ", app per macOS" : string.Empty)}";
        _factSystem.Text = AppFacts.System();
        _factRuntime.Text = AppFacts.Runtime();
        _factEngine.Text = OperatingSystem.IsMacOS() ? "WebKit di macOS (lo stesso di Safari)" : OperatingSystem.IsWindows() ? "WebView2" : "WebKitGTK";
        NoteFacts note = AppFacts.Note(_ws.Book.Sheets.Count, _ws.Book.Map, _ws.Book.Calendar, _ws.Book.Groups);
        _factNote.Text = note.Text;
        _factHosts.Text = $"{AppFacts.Count(_ws.NoteHostCount, "indirizzo", "indirizzi")} nei fogli · {AppFacts.Count(_ws.MonitoredCount, "controllato", "controllati")} dal monitoraggio";
        _factVault.Text = _ws.Vault.IsOpen
            ? $"attiva: la nota è cifrata sul disco con {(_ws.Vault.Kdf?.Algorithm == DuckNote.Core.Crypto.KdfAlgorithm.LegacyDuck ? "la derivazione storica (formato 2)" : "Argon2id")}"
            : "non attiva: la nota è in chiaro nella cartella dei dati";
        _factSaved.Text = DuckNote.Notes.Status.SaveStatus.Of(_ws.HasUnsaved || _ws.IsWriting, _ws.LastSaved, _ws.SaveProblem, _ws.Settings.AutosaveEnabled, "⌘S").Text;
        _dataSize.Text = "Si conta quanto occupa…";
        (long Bytes, int Files) folder = await Task.Run(() => AppFacts.Folder(AppPaths.Folder));
        _dataSize.Text = AppFacts.FolderText(folder);
    }

    /// <summary>Le informazioni negli appunti, per una segnalazione: senza percorsi ne' nomi.</summary>
    private async Task OnCopyFacts()
    {
        string text = string.Join(Environment.NewLine,
            $"DuckNote {_factVersion.Text}",
            $"Sistema: {_factSystem.Text}",
            $"Runtime: {_factRuntime.Text}",
            $"Motore web: {_factEngine.Text}",
            $"Nella nota: {_factNote.Text?.Replace(Environment.NewLine, " · ", StringComparison.Ordinal)}",
            $"Indirizzi: {_factHosts.Text}",
            $"Cassaforte: {_factVault.Text}");

        if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(text);
            _ws.Say("Informazioni copiate: versione, sistema e contenuto, senza percorsi né nomi.");
        }
    }

    private void OnSection(int index, bool animate = true)
    {
        (string art, string title, string sub) = Sections[index];
        _art.Source = Art.Of($"art/{art}.png");
        _overline.Text = title.ToUpperInvariant();
        _sub.Text = index == VaultTab ? _vault.Summary : sub;

        for (int i = 0; i < _panels.Length; i++)
        {
            _panels[i].IsVisible = i == index;
        }

        if (index == VaultTab)
        {
            _vault.OnShown();
        }

        if (animate && index != _section)
        {
            // l'illustrazione della sezione fa un piccolo salto, come su Windows
            Motion.Pop(_art);
            Control panel = _panels[index];
            TranslateTransform shift = panel.RenderTransform as TranslateTransform ?? new TranslateTransform();
            panel.RenderTransform = shift;
            double from = index > _section ? 34 : -34;
            Motion.Tween((panel, "carousel"), from, 0, 280, x => shift.X = x, null, Curves.CubicOut);
            Motion.Show(panel, rise: 0, ms: 220);
        }

        _section = index;
    }

    // ------------------------------------------------------------------ aspetto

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
        _workNote.Text = WorkModes.Describe(S.WorkMode);
        _monitor.IsChecked = S.MonitorEnabled;
        _loading = was;
    }

    private void OnSwitch()
    {
        if (_loading)
        {
            return;
        }

        S.AutosaveEnabled = _autosave.IsChecked == true;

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
        _portsInfo.Text = $"{S.PortList().Count} porte. Separate da virgole o spazi.";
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
    private static readonly (string Value, string Label)[] SnmpVersions = [("2c", "1 e 2c (community)"), ("3", "3 (utente)"), ("3+2c", "3, poi 2c")];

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
        _snmpCommunityRows.IsVisible = S.SnmpVersion != "3";
        _snmpV3Rows.IsVisible = S.SnmpVersion != "2c";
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
        _updateText.Text = updates.Message.Length > 0 ? updates.Message : "Non ancora controllato in questo avvio.";
        _updateButton.IsEnabled = !updates.IsChecking;
        _updateButton.Content = updates.IsChecking ? "Controllo..."
            : updates.IsReady ? "Riavvia e aggiorna"
            : updates.CanOpenDownloaded ? "Apri l'aggiornamento"
            : updates.Available is not null ? "Apri la pagina"
            : "Controlla adesso";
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
            ? string.Create(CultureInfo.CurrentCulture, $"{_ws.Session.Vendors:N0} produttori, oui.txt del {File.GetLastWriteTime(AppPaths.Oui):d}.")
            : string.Create(CultureInfo.CurrentCulture, $"{_ws.Session.Vendors:N0} produttori dalla tabella integrata.");
    }

    private async Task OnOui()
    {
        object? before = _oui.Content;
        _oui.IsEnabled = false;
        _oui.Content = "Scaricamento...";

        try
        {
            using HttpClient http = new() { Timeout = TimeSpan.FromMinutes(2) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("DuckNote");
            byte[] registry = await http.GetByteArrayAsync(IeeeRegistry);

            if (registry.Length < 100_000)
            {
                throw new InvalidDataException("il file arrivato è troppo piccolo per essere il registro IEEE");
            }

            AppPaths.Ensure();
            await File.WriteAllBytesAsync(AppPaths.Oui, registry);
            _ws.Session.ReloadVendors();
            ShowOui();
            Notices.Current?.Success("Produttori aggiornati", _ouiInfo.Text ?? string.Empty);
        }
        catch (Exception problem) when (problem is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Notices.Current?.Error("Aggiornamento non riuscito", problem.Message);
        }
        finally
        {
            _oui.Content = before;
            _oui.IsEnabled = true;
        }
    }

    // ------------------------------------------------------------------ sistema

    private void ShowFingerprint()
    {
        string? path = Environment.ProcessPath;
        _fingerprintPath.Text = path ?? string.Empty;

        try
        {
            _fingerprint.Text = path is null ? "non disponibile" : Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
            _fingerprint.Text = "non leggibile: " + problem.Message;
        }
    }

    private async Task OnOpenFolder()
    {
        try
        {
            AppPaths.Ensure();

            if (TopLevel.GetTopLevel(this)?.Launcher is not { } launcher || !await launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(AppPaths.Folder)))
            {
                _ws.Say("La cartella non si apre da qui: " + AppPaths.Folder);
            }
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _ws.Say("La cartella non si apre: " + problem.Message);
        }
    }

    private async Task OnWipe()
    {
        if (TopLevel.GetTopLevel(this) is not Window owner
            || !await Message.Ask(owner, "Cancellare tutti i dati?",
                $"Ogni file in {AppPaths.Folder} viene sovrascritto e rimosso: nota, copie, impostazioni, scansioni e cassaforte. Non si torna indietro.",
                "Cancella tutto", danger: true))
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
            Kit.Row("Descrizione via SSDP/UPnP", null, _ssdp),
            Kit.Row("Banner, titolo web e certificato TLS", null, _banners),
            Kit.Row("Interrogazione SNMP", "Con l'SNMP predefinito della scheda Accessi.", _snmp),
            Kit.Row("Condivisioni SMB", OperatingSystem.IsMacOS() ? "Più lento. Usa smbutil del sistema." : "Più lento.", _shares)
        ];

        // l'inventario WMI c'e' solo su Windows: altrove la riga non avrebbe effetto
        if (OperatingSystem.IsWindows())
        {
            rows.Add(Kit.Row("Inventario via WMI/WinRM", "Credenziali dell'utente corrente; fuori dominio serve un account locale.", _wmi));
        }

        return Kit.Group([.. rows]);
    }

    /// <summary>L'SNMP di chi non ha un accesso suo: la versione, poi la community o l'utente v3 a seconda di quella.</summary>
    private Border DefaultSnmp()
    {
        _snmpVersion.Width = 184;
        Grid version = Kit.Row("Versione SNMP", "Per la mappa e l'analisi. Gli apparati UniFi usano v3 con SHA e AES-128.", _snmpVersion);
        Fill(_snmpCommunityRows, Kit.Row("Community SNMP", null, _community));
        Fill(_snmpV3Rows,
            Kit.Row("Utente SNMPv3", null, _snmpUser),
            Kit.Row("Autenticazione", "Automatica: la cerca DuckNote.", _snmpAuth),
            Kit.Row("Password", "Vuota: niente firma né cifratura. Cifrata sul disco solo con la cassaforte.", _snmpAuthPwd),
            Kit.Row("Cifratura", null, _snmpPriv),
            Kit.Row("Password di cifratura", "Vuota: la stessa dell'autenticazione.", _snmpPrivPwd),
            Kit.Row("Contesto", "Quasi sempre vuoto.", _snmpContext));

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
            _accessHost.Children.Add(AccessRow(profile));
            _accessHost.Children.Add(Kit.Sep());
        }

        string note = locked
            ? "Sblocca la nota per vedere e modificare gli accessi: le loro credenziali stanno nella cassaforte."
            : count == 0
                ? "Tutti gli apparati usano l'SNMP predefinito. Aggiungi un accesso per SNMP v3 o v1, una community diversa, l'API di UniFi o di MikroTik."
                : "SNMP v1, v2c o v3, oppure l'API di UniFi e MikroTik: per router, firewall, switch, access point e NAS.";
        _addAccess.IsEnabled = !locked && count < AccessProfiles.Most;

        // il pulsante e' sempre lo stesso: lascia la riga di prima per entrare nella nuova
        if (_addAccess.Parent is Panel previous)
        {
            previous.Children.Remove(_addAccess);
        }

        _accessHost.Children.Add(Kit.Row(locked ? "Cassaforte chiusa" : AccessDialog.Count(count), note, _addAccess));
    }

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

        Button edit = new() { Theme = Themes.Of("Soft"), Content = "Modifica" };
        edit.Click += async (_, _) => await EditAccess(profile);
        Avalonia.Automation.AutomationProperties.SetName(edit, $"Modifica l'accesso {profile.Name}");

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
            0 => "solo dove lo scegli sulla mappa",
            1 => $"vale per {hosts[0]}",
            2 => $"vale per {hosts[0]} e {hosts[1]}",
            _ => $"vale per {hosts[0]}, {hosts[1]} e altri {hosts.Count - 2}"
        };
        string pins = profile.Certificates.Count switch
        {
            0 => string.Empty,
            1 => " · 1 certificato ricordato",
            _ => $" · {profile.Certificates.Count} certificati ricordati"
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
        if (choice.Removed)
        {
            S.AccessProfiles.Remove(choice.Profile);
            Notices.Current?.Info("Accesso eliminato", $"«{choice.Profile.Name}» non c'è più: gli apparati che lo usavano tornano all'SNMP predefinito o all'accesso del loro indirizzo.");
        }
        else if (index >= 0)
        {
            S.AccessProfiles[index] = choice.Profile;
        }
        else
        {
            S.AccessProfiles.Add(choice.Profile);
            Notices.Current?.Success("Accesso aggiunto", $"«{choice.Profile.Name}» si sceglie sulla scheda degli apparati della mappa{(choice.Profile.HostPatterns().Count > 0 ? " e vale da solo per gli indirizzi che hai scritto" : string.Empty)}.");
        }

        _ws.AccessEdited();

        // rinominato: gli apparati delle mappe che lo usavano seguono il nome nuovo
        if (!choice.Removed && before.Length > 0 && !string.Equals(before, choice.Profile.Name.Trim(), StringComparison.Ordinal))
        {
            _ws.RenameAccess(before, choice.Profile.Name.Trim());
        }

        ShowAccess();
    }

    private static ScrollViewer Panel(Control content) => new() { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, IsVisible = false };

    private static RadioButton Segment(string group, string text, bool chosen = false) =>
        new() { Theme = Themes.Of("Segment"), GroupName = group, Content = text, IsChecked = chosen };

    private static Border Well(Thickness margin, params RadioButton[] segments) => Segments.Well(margin, segments);

    private static string Mod => OperatingSystem.IsMacOS() ? "⌘" : "Ctrl+";

    private static string Shift => OperatingSystem.IsMacOS() ? "⇧" : "Maiusc+";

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
