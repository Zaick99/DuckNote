using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using DuckNote.App.Dialogs;
using DuckNote.App.Theme;
using DuckNote.App.Ui;
using DuckNote.Notes.Settings;
using DuckNote.Notes.Status;
using DuckNote.Notes.Updates;
using DuckNote.Scan.Snmp;

namespace DuckNote.App.Pages;

/// <summary>Le impostazioni, a sezioni. Ogni modifica si applica e si salva subito.</summary>
public partial class SettingsPage : UserControl, IDuckPage
{
    private const string IeeeRegistry = "https://standards-oui.ieee.org/oui/oui.txt";

    private readonly Workspace _ws;
    private bool _loading = true;

    public SettingsPage(Workspace ws)
    {
        _ws = ws;
        InitializeComponent();
        Vault = new VaultPage(ws) { Embedded = true };
        Vault.SummaryChanged += () =>
        {
            if (_section == SettingsSections.Vault) SectionSub.Text = Vault.Summary;
        };
        PanelVault.Content = Vault;

        ThemeSystem.Content = Picture("light", "dark");
        ThemeLight.Content = Picture("light");
        ThemeDark.Content = Picture("dark");
        Work(WorkNotes, "\uE70F", "Orange", WorkModes.Notes);
        Work(WorkManual, "\uE77B", "Blue", WorkModes.Manual);
        Work(WorkMonitor, "\uE9D9", "Green", WorkModes.Monitor);

        BuildList();
        Load();
        Open(SettingsSections.Look, animate: false);
        _loading = false;

        Updates.AppUpdates.Session.Changed += () => Dispatcher.BeginInvoke(ShowUpdate);
        _ws.AccessChanged += () => Dispatcher.BeginInvoke(ShowAccess);
        _ws.Locked += () => Dispatcher.BeginInvoke(ShowAccess);
    }

    private AppSettings S => _ws.Settings;

    /// <summary>La cassaforte, che qui e' una sezione.</summary>
    public VaultPage Vault { get; }

    /// <summary>Porta in primo piano la Cassaforte.</summary>
    public void ShowVault()
    {
        bool there = _section == SettingsSections.Vault;
        Open(SettingsSections.Vault);

        if (there)
        {
            Vault.OnShown();
        }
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
            Vault.OnShown();
        }
    }

    /// <summary>
    /// Invio in una casella conferma il valore, come uscire dalla casella (le impostazioni valgono
    /// subito: non c'e' un tasto Salva da cercare).
    /// </summary>
    private void OnPageKey(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Enter && e.OriginalSource is TextBox { AcceptsReturn: false } box
            && !ReferenceEquals(box, Ports) && !ReferenceEquals(box, Search) && !Vault.IsAncestorOf(box))
        {
            box.MoveFocus(new System.Windows.Input.TraversalRequest(System.Windows.Input.FocusNavigationDirection.Next));
            e.Handled = true;
        }
    }

    private void Load()
    {
        (S.Language == L.Italian ? InItalian : InEnglish).IsChecked = true;
        RestartRow.Visibility = S.Language == L.Code ? Visibility.Collapsed : Visibility.Visible;
        (S.FollowSystemTheme ? ThemeSystem : S.Theme == "dark" ? ThemeDark : ThemeLight).IsChecked = true;

        Ducks.IsChecked = S.DuckBackground;
        DuckCount.Text = Number(S.DuckCount);
        DuckOpacity.Text = Number(S.DuckOpacity);

        Autosave.IsChecked = S.AutosaveEnabled;
        AutosaveMs.Text = Number(S.AutosaveDebounceMs);
        EnterContinues.IsChecked = S.EnterContinues;
        KeepFound.IsChecked = S.KeepFound;
        HostMs.Text = Number(S.HostDebounceMs);

        Monitor.IsChecked = S.MonitorEnabled;
        MonitorSec.Text = Number(S.MonitorIntervalSec);
        ShowWorkMode();
        Threads.Text = Number(S.MaxThreads);
        Sockets.Text = Number(S.MaxSockets);
        PingCount.Text = Number(S.PingCount);
        PingMs.Text = Number(S.PingTimeoutMs);
        PortMs.Text = Number(S.PortTimeoutMs);
        Ports.Text = S.Ports;
        PortsInfo.Text = L.F($"{S.PortList().Count} porte. Separate da virgole o spazi.");
        DeadHosts.IsChecked = S.ScanDeadHosts;
        OfflinePorts.IsChecked = S.CheckPortsWhenOffline;

        Dns.IsChecked = S.ResolveDns;
        DnsServer.Text = S.DnsServer;
        NetBios.IsChecked = S.ProbeNetBios;
        Mdns.IsChecked = S.ProbeMdns;
        Ssdp.IsChecked = S.ProbeSsdp;
        Banners.IsChecked = S.ProbeBanners;
        Snmp.IsChecked = S.ProbeSnmp;
        Community.Text = S.SnmpCommunity;
        SnmpVersionBox.ItemsSource = SnmpVersions.Select(item => item.Label).ToList();
        SnmpAuthBox.ItemsSource = SnmpAuths.Select(item => SnmpCredentials.Label(item)).ToList();
        SnmpPrivBox.ItemsSource = SnmpPrivs.Select(item => SnmpCredentials.Label(item)).ToList();
        SnmpVersionBox.SelectedIndex = Math.Max(0, Array.FindIndex(SnmpVersions, item => item.Value == S.SnmpVersion));
        SnmpAuthBox.SelectedIndex = Math.Max(0, Array.IndexOf(SnmpAuths, SnmpCredentials.ParseAuth(S.SnmpAuthProtocol)));
        SnmpPrivBox.SelectedIndex = Math.Max(0, Array.IndexOf(SnmpPrivs, SnmpCredentials.ParsePriv(S.SnmpPrivProtocol)));
        SnmpUser.Text = S.SnmpUser;
        SnmpAuthPwd.Password = S.SnmpAuthPassword;
        SnmpPrivPwd.Password = S.SnmpPrivPassword;
        SnmpContext.Text = S.SnmpContext;
        ShowSnmpV3();
        ShowAccess();
        Shares.IsChecked = S.ProbeShares;
        Wmi.IsChecked = S.ProbeWmi;
        CheckUpdates.IsChecked = S.CheckUpdates;
        ShowUpdate();
        ShowOui();

        ShowFollowers();
        DataFolder.Text = AppPaths.Folder;
    }

    // ------------------------------------------------------------------ aspetto

    /// <summary>La lingua scelta si salva subito; i testi cambiano quando DuckNote riparte.</summary>
    private void OnLanguage(object sender, RoutedEventArgs e)
    {
        if (_loading || InItalian is null)
        {
            return;
        }

        S.Language = InItalian.IsChecked == true ? L.Italian : L.English;
        S.LanguageAsked = true;
        S.Save();
        Fx.Reveal(RestartRow, S.Language != L.Code);
    }

    /// <summary>Si chiude come sempre, salvando, e si riapre (un aggiornamento pronto s'installa intanto).</summary>
    private void OnRestart(object sender, RoutedEventArgs e)
    {
        if (!Updates.AppUpdates.Session.IsReady || !Updates.AppUpdates.Session.InstallNow())
        {
            Relaunch.Wanted = true;
        }

        Shell()?.Close();
    }

    private void OnTheme(object sender, RoutedEventArgs e)
    {
        if (_loading || ThemeLight is null || ThemeDark is null)
        {
            return;
        }

        S.FollowSystemTheme = ThemeSystem.IsChecked == true;
        S.Theme = ThemeDark.IsChecked == true ? "dark" : ThemeLight.IsChecked == true ? "light" : ThemeManager.SystemTheme();
        S.Save();
        ThemeManager.Set(S.ThemePreference);
    }

    private void OnDucks(object sender, RoutedEventArgs e)
    {
        S.DuckBackground = Ducks.IsChecked == true;
        ShowFollowers();
        S.Save();
        Shell()?.RebuildDucks();
    }

    private void OnDuckNumbers(object sender, RoutedEventArgs e)
    {
        S.DuckCount = Read(DuckCount, S.DuckCount, 0, 200);
        S.DuckOpacity = Read(DuckOpacity, S.DuckOpacity, 0, 100);
        S.Save();
        Shell()?.RebuildDucks();
    }

    // ------------------------------------------------------------------ interruttori e numeri

    /// <summary>Le righe che valgono solo con un interruttore acceso.</summary>
    private void ShowFollowers()
    {
        Follow(AutosaveRow, Autosave.IsChecked == true);
        Follow(MonitorRow, Monitor.IsChecked == true);
        Follow(DnsRow, Dns.IsChecked == true);
        Follow(DuckCountRow, Ducks.IsChecked == true);
        Follow(DuckOpacityRow, Ducks.IsChecked == true);
    }

    /// <summary>Il modo di lavorare scelto; ognuno ha la sua spiegazione nella riga.</summary>
    private void ShowWorkMode()
    {
        bool was = _loading;
        _loading = true;
        WorkNotes.IsChecked = S.WorkMode == WorkModes.Notes;
        WorkManual.IsChecked = S.WorkMode == WorkModes.Manual;
        WorkMonitor.IsChecked = S.WorkMode == WorkModes.Monitor;
        Monitor.IsChecked = S.MonitorEnabled;
        _loading = was;
        ShowFollowers();
    }

    private void OnWorkMode(object sender, RoutedEventArgs e)
    {
        if (_loading || sender is not RadioButton { IsChecked: true } chosen)
        {
            return;
        }

        string mode = chosen == WorkNotes ? WorkModes.Notes : chosen == WorkManual ? WorkModes.Manual : WorkModes.Monitor;
        _ws.SetWorkMode(mode);
        ShowWorkMode();
        _ws.Say($"{WorkModes.Label(mode)}: {WorkModes.Describe(mode)}");
    }

    private void OnSwitch(object sender, RoutedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        ShowFollowers();
        S.AutosaveEnabled = Autosave.IsChecked == true;
        S.EnterContinues = EnterContinues.IsChecked == true;

        // acceso a mano con i controlli manuali: e' una scelta di monitorare
        if (Monitor.IsChecked == true && !_ws.AutomaticAllowed)
        {
            _ws.SetWorkMode(WorkModes.Monitor);
            ShowWorkMode();
        }

        S.MonitorEnabled = Monitor.IsChecked == true;
        S.ScanDeadHosts = DeadHosts.IsChecked == true;
        S.CheckPortsWhenOffline = OfflinePorts.IsChecked == true;
        S.ResolveDns = Dns.IsChecked == true;
        S.ProbeNetBios = NetBios.IsChecked == true;
        S.ProbeMdns = Mdns.IsChecked == true;
        S.ProbeSsdp = Ssdp.IsChecked == true;
        S.ProbeBanners = Banners.IsChecked == true;
        S.ProbeSnmp = Snmp.IsChecked == true;
        S.ProbeShares = Shares.IsChecked == true;
        S.ProbeWmi = Wmi.IsChecked == true;
        S.CheckUpdates = CheckUpdates.IsChecked == true;
        S.Save();
        _ws.StartTimers();
        Shell()?.ShowMonitor();
    }

    private void OnKeepFound(object sender, RoutedEventArgs e) => _ws.SetKeepFound(KeepFound.IsChecked == true);

    private void OnNumbers(object sender, RoutedEventArgs e)
    {
        S.AutosaveDebounceMs = Read(AutosaveMs, S.AutosaveDebounceMs, 200, 60000);
        S.HostDebounceMs = Read(HostMs, S.HostDebounceMs, 500, 30000);
        S.MonitorIntervalSec = Read(MonitorSec, S.MonitorIntervalSec, 10, 86400);
        S.MaxThreads = Read(Threads, S.MaxThreads, 1, 1024);
        S.MaxSockets = Read(Sockets, S.MaxSockets, 16, 4096);
        S.PingCount = Read(PingCount, S.PingCount, 1, 10);
        S.PingTimeoutMs = Read(PingMs, S.PingTimeoutMs, 100, 10000);
        S.PortTimeoutMs = Read(PortMs, S.PortTimeoutMs, 50, 10000);
        S.Save();
        _ws.StartTimers();
        Shell()?.ShowMonitor();
    }

    private void OnPorts(object sender, RoutedEventArgs e)
    {
        S.Ports = Ports.Text.Trim();
        S.Save();
        PortsInfo.Text = L.F($"{S.PortList().Count} porte. Separate da virgole o spazi.");
    }

    private void OnTexts(object sender, RoutedEventArgs e)
    {
        S.DnsServer = DnsServer.Text.Trim();
        S.SnmpCommunity = Community.Text.Trim().Length > 0 ? Community.Text.Trim() : "public";
        S.SnmpUser = SnmpUser.Text.Trim();
        S.SnmpAuthPassword = SnmpAuthPwd.Password;
        S.SnmpPrivPassword = SnmpPrivPwd.Password;
        S.SnmpContext = SnmpContext.Text.Trim();
        S.Save();

        // i protocolli v3 trovati con le credenziali di prima non valgono piu'; la mappa sa se c'e' l'utente v3
        _ws.SnmpDefaultEdited();
    }

    /// <summary>Le versioni di SNMP come le scrive l'impostazione e come si leggono.</summary>
    private static readonly (string Value, string Label)[] SnmpVersions = [("2c", L.T("1 e 2c (community)")), ("3", L.T("3 (utente)")), ("3+2c", L.T("3, poi 2c"))];

    private static readonly SnmpAuth[] SnmpAuths = [SnmpAuth.Auto, SnmpAuth.Md5, SnmpAuth.Sha1, SnmpAuth.Sha224, SnmpAuth.Sha256, SnmpAuth.Sha384, SnmpAuth.Sha512];

    private static readonly SnmpPriv[] SnmpPrivs = [SnmpPriv.Auto, SnmpPriv.None, SnmpPriv.Des, SnmpPriv.Aes128, SnmpPriv.Aes192, SnmpPriv.Aes256, SnmpPriv.Aes192Cisco, SnmpPriv.Aes256Cisco];

    /// <summary>Versione, autenticazione o cifratura scelte da un menu.</summary>
    private void OnSnmpChoice(object sender, SelectionChangedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        S.SnmpVersion = SnmpVersions[Math.Max(0, SnmpVersionBox.SelectedIndex)].Value;
        S.SnmpAuthProtocol = SnmpCredentials.Name(SnmpAuths[Math.Max(0, SnmpAuthBox.SelectedIndex)]);
        S.SnmpPrivProtocol = SnmpCredentials.Name(SnmpPrivs[Math.Max(0, SnmpPrivBox.SelectedIndex)]);
        S.Save();
        _ws.SnmpDefaultEdited();
        ShowSnmpV3();
    }

    /// <summary>La community serve con v1 e v2c, l'utente solo con la versione 3.</summary>
    private void ShowSnmpV3()
    {
        Fx.Reveal(SnmpCommunityRows, S.SnmpVersion != "3");
        Fx.Reveal(SnmpV3Rows, S.SnmpVersion != "2c", 280);
    }

    // ------------------------------------------------------------------ accessi

    /// <summary>L'elenco degli accessi: uno per riga, col tipo, il riassunto e a chi vale.</summary>
    private void ShowAccess()
    {
        if (AccessList is null)
        {
            return;
        }

        AccessList.Children.Clear();
        bool locked = _ws.IsLocked;
        foreach (AccessProfile profile in locked ? [] : S.AccessProfiles)
        {
            FrameworkElement row = AccessRow(profile);
            AccessList.Children.Add(row);

            // quello appena scritto arriva da solo; l'elenco si rifa' due volte (anche per l'avviso
            // della nota), quindi vale per un attimo e non per una chiamata
            if (ReferenceEquals(profile, _written) && DateTime.UtcNow - _writtenAt < TimeSpan.FromMilliseconds(600))
            {
                Fx.Arrive(row);
            }

            AccessList.Children.Add(new System.Windows.Shapes.Rectangle { Style = (Style)FindResource("SetSep") });
        }

        int count = S.AccessProfiles.Count;
        AccessCount.Text = locked ? L.T("Cassaforte chiusa") : Views.AccessDialog.Count(count);
        AccessNote.Text = locked
            ? L.T("Sblocca la nota per vedere e modificare gli accessi: le loro credenziali stanno nella cassaforte.")
            : count == 0
                ? L.T("Tutti gli apparati usano l'SNMP predefinito. Aggiungi un accesso per SNMP v3 o v1, una community diversa, l'API di UniFi o di MikroTik.")
                : L.T("SNMP v1, v2c o v3, oppure l'API di UniFi e MikroTik: per router, firewall, switch, access point e NAS.");
        BtnAddAccess.IsEnabled = !locked && count < AccessProfiles.Most;
    }

    /// <summary>L'accesso appena aggiunto o modificato, e quando.</summary>
    private AccessProfile? _written;
    private DateTime _writtenAt;

    private FrameworkElement AccessRow(AccessProfile profile)
    {
        DockPanel row = new() { Style = (Style)FindResource("SetRow") };
        Button edit = new() { Content = L.T("Modifica"), Style = (Style)FindResource("SoftBtn"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0) };
        edit.Click += (_, _) => EditAccess(profile);
        System.Windows.Automation.AutomationProperties.SetName(edit, L.F($"Modifica l'accesso {profile.Name}"));
        DockPanel.SetDock(edit, Dock.Right);
        row.Children.Add(edit);

        (string chip, string ink, string glyph) = profile.Kind switch
        {
            AccessProfile.UniFi => ("ChipBlue", "Blue", "\uE943"),
            AccessProfile.MikroTik => ("ChipPurple", "Purple", "\uE943"),
            _ => ("ChipOrange", "Orange", "\uE8D7")
        };
        TextBlock icon = new() { Text = glyph, Style = (Style)FindResource("Icon"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        icon.SetResourceReference(TextBlock.ForegroundProperty, ink);
        Border badge = new()
        {
            Style = (Style)FindResource(chip),
            Width = 30,
            Height = 30,
            CornerRadius = new CornerRadius(15),
            Padding = new Thickness(0),
            Margin = new Thickness(0, 0, 12, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = icon
        };
        DockPanel.SetDock(badge, Dock.Left);
        row.Children.Add(badge);

        StackPanel text = new() { Style = (Style)FindResource("SetText") };
        text.Children.Add(new TextBlock { Text = profile.Name, Style = (Style)FindResource("SetLabel") });
        text.Children.Add(new TextBlock { Text = Describe(profile), Style = (Style)FindResource("SetNote"), TextWrapping = TextWrapping.Wrap });
        row.Children.Add(text);
        return row;
    }

    /// <summary>"SNMPv3 · SHA/AES-128 · vale per 10.0.0.0/24 e sw-*", "API UniFi · 192.168.1.1 · solo dove lo scegli sulla mappa".</summary>
    internal static string Describe(AccessProfile profile)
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

    private void OnAddAccess(object sender, RoutedEventArgs e) => EditAccess(null);

    /// <summary>La finestra dell'accesso: nuovo (null) o da modificare; al ritorno si salva, le letture ripartono.</summary>
    private void EditAccess(AccessProfile? profile)
    {
        if (_ws.IsLocked)
        {
            ShowAccess();
            return;
        }

        List<AccessProfile> others = [.. S.AccessProfiles.Where(one => !ReferenceEquals(one, profile))];
        string before = profile?.Name.Trim() ?? string.Empty;
        if (Views.AccessDialog.Ask(Window.GetWindow(this), profile, others, _ws.Snmp) is not { } choice || _ws.IsLocked)
        {
            return;
        }

        int index = profile is null ? -1 : S.AccessProfiles.IndexOf(profile);
        (_written, _writtenAt) = (choice.Removed ? null : choice.Profile, DateTime.UtcNow);

        if (choice.Removed)
        {
            S.AccessProfiles.Remove(choice.Profile);
            Toast.Info(L.T("Accesso eliminato"), L.F($"«{choice.Profile.Name}» non c'è più: gli apparati che lo usavano tornano all'SNMP predefinito o all'accesso del loro indirizzo."));
        }
        else if (index >= 0)
        {
            S.AccessProfiles[index] = choice.Profile;
        }
        else
        {
            S.AccessProfiles.Add(choice.Profile);
            Toast.Success(L.T("Accesso aggiunto"), L.F($"«{choice.Profile.Name}» si sceglie sulla scheda degli apparati della mappa{(choice.Profile.HostPatterns().Count > 0 ? L.T(" e vale da solo per gli indirizzi che hai scritto") : string.Empty)}."));
        }

        _ws.AccessEdited();

        // rinominato: gli apparati delle mappe che lo usavano seguono il nome nuovo
        if (!choice.Removed && before.Length > 0 && !string.Equals(before, choice.Profile.Name.Trim(), StringComparison.Ordinal))
        {
            _ws.RenameAccess(before, choice.Profile.Name.Trim());
        }

        ShowAccess();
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
            Fx.Shake(field);
        }

        return value;
    }

    private static string Number(int value) => value.ToString(CultureInfo.CurrentCulture);

    // ------------------------------------------------------------------ aggiornamenti

    private void ShowUpdate()
    {
        UpdateSession updates = Updates.AppUpdates.Session;
        UpdateVersion.Text = $"DuckNote {UpdateFeed.Describe(Updates.AppUpdates.Current)}";
        Fx.Reword(UpdateText, updates.Message.Length > 0 ? updates.Message : L.T("Non ancora controllato in questo avvio."));
        BtnUpdate.IsEnabled = !updates.IsChecking;
        BtnUpdate.Content = updates.IsChecking ? L.T("Controllo...")
            : updates.IsReady ? L.T("Riavvia e aggiorna")
            : updates.CanOpenDownloaded ? L.T("Apri l'aggiornamento")
            : updates.Available is not null ? L.T("Apri la pagina")
            : L.T("Controlla adesso");
        ShowDot(SettingsSections.Updates, updates.Available is not null || updates.IsReady || updates.CanOpenDownloaded);
    }

    private async void OnUpdate(object sender, RoutedEventArgs e)
    {
        UpdateSession updates = Updates.AppUpdates.Session;

        if (updates.IsReady)
        {
            if (updates.InstallNow())
            {
                Window.GetWindow(this)?.Close();
            }

            return;
        }

        if (updates.CanOpenDownloaded)
        {
            // aperto l'aggiornamento, DuckNote si chiude (salvando): si puo' sostituire
            if (updates.OpenDownloaded())
            {
                Window.GetWindow(this)?.Close();
            }

            return;
        }

        if (updates.Available is { } release)
        {
            App.OpenPage(release.Page);
            return;
        }

        await updates.CheckAsync();
    }

    // ------------------------------------------------------------------ produttori

    private void ShowOui()
    {
        OuiInfo.Text = File.Exists(AppPaths.Oui)
            ? L.F(CultureInfo.CurrentCulture, $"{_ws.Session.Vendors:N0} produttori, oui.txt del {File.GetLastWriteTime(AppPaths.Oui):d}.")
            : L.F(CultureInfo.CurrentCulture, $"{_ws.Session.Vendors:N0} produttori dalla tabella integrata.");
    }

    private async void OnOui(object sender, RoutedEventArgs e)
    {
        await Busy.Run(BtnOui, L.T("Scaricamento..."), async () =>
        {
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
                Toast.Success(L.T("Produttori aggiornati"), OuiInfo.Text);
            }
            catch (Exception problem) when (problem is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException)
            {
                Toast.Error(L.T("Aggiornamento non riuscito"), problem.Message);
            }
        });
    }

    // ------------------------------------------------------------------ informazioni

    /// <summary>
    /// Le informazioni: la versione (installata o portabile), il sistema, il runtime, il
    /// motore della mappa, cosa c'e' nella nota, la cassaforte, l'ultimo salvataggio; e quanto
    /// occupa la cartella dei dati, contata in background.
    /// </summary>
    private async void ShowFacts()
    {
        string? exe = Environment.ProcessPath;
        bool installed = exe is not null && File.Exists(Path.Combine(Path.GetDirectoryName(exe) ?? string.Empty, "unins000.exe"));
        string commit = Updates.AppUpdates.Commit.Length > 0 ? $" (commit {Updates.AppUpdates.Commit})" : string.Empty;
        FactVersion.Text = $"{UpdateFeed.Describe(Updates.AppUpdates.Current)}{commit}, {(installed ? L.T("installata") : L.T("portabile"))}";
        FactSystem.Text = AppFacts.System();
        FactRuntime.Text = AppFacts.Runtime();
        FactEngine.Text = EngineVersion();
        NoteFacts note = AppFacts.Note(_ws.Book.Sheets.Count, _ws.Book.Map, _ws.Book.Calendar, _ws.Book.Groups);
        FactNote.Text = note.Text;
        FactHosts.Text = L.F($"{AppFacts.Count(_ws.NoteHostCount, L.T("indirizzo"), L.T("indirizzi"))} nelle pagine · {AppFacts.Count(_ws.MonitoredCount, L.T("controllato"), L.T("controllati"))} dal monitoraggio");
        FactVault.Text = _ws.Vault.IsOpen
            ? L.F($"attiva: la nota è cifrata sul disco con {(_ws.Vault.Kdf?.Algorithm == DuckNote.Core.Crypto.KdfAlgorithm.LegacyDuck ? L.T("la derivazione storica (formato 2)") : "Argon2id")}")
            : L.T("non attiva: la nota è in chiaro nella cartella dei dati");
        FactSaved.Text = SaveStatus.Of(_ws.HasUnsaved || _ws.IsWriting, _ws.LastSaved, _ws.SaveProblem, _ws.Settings.AutosaveEnabled).Text;
        DataSize.Text = L.T("Si conta quanto occupa…");
        (long Bytes, int Files) folder = await Task.Run(() => AppFacts.Folder(AppPaths.Folder));
        DataSize.Text = AppFacts.FolderText(folder);
    }

    /// <summary>La versione di WebView2, il motore con cui si aprono la mappa e il calendario.</summary>
    private static string EngineVersion()
    {
        try
        {
            return $"WebView2 {Microsoft.Web.WebView2.Core.CoreWebView2Environment.GetAvailableBrowserVersionString()}";
        }
        catch (Exception problem) when (problem is Microsoft.Web.WebView2.Core.WebView2RuntimeNotFoundException or DllNotFoundException or System.Runtime.InteropServices.COMException)
        {
            return L.T("WebView2 non trovato: la mappa e il calendario non si aprono");
        }
    }

    /// <summary>Le informazioni negli appunti, per una segnalazione: senza percorsi ne' nomi.</summary>
    private void OnCopyFacts(object sender, RoutedEventArgs e)
    {
        string text = string.Join(Environment.NewLine,
            $"DuckNote {FactVersion.Text}",
            L.F($"Sistema: {FactSystem.Text}"),
            $"Runtime: {FactRuntime.Text}",
            L.F($"Motore web: {FactEngine.Text}"),
            L.F($"Nella nota: {FactNote.Text.Replace(Environment.NewLine, " · ", StringComparison.Ordinal)}"),
            L.F($"Indirizzi: {FactHosts.Text}"),
            L.F($"Cassaforte: {FactVault.Text}"));

        try
        {
            Clipboard.SetText(text);
            _ws.Say(L.T("Informazioni copiate: versione, sistema e contenuto, senza percorsi né nomi."));
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            _ws.Say(L.T("Gli appunti sono occupati da un altro programma: riprova."));
        }
    }

    private async void ShowFingerprint()
    {
        string? path = Environment.ProcessPath;
        FingerprintPath.Text = path ?? string.Empty;

        if (path is null)
        {
            Fingerprint.Text = L.T("non disponibile");
            return;
        }

        if (string.IsNullOrEmpty(Fingerprint.Text))
        {
            Fingerprint.Text = L.T("Si calcola…");
        }

        try
        {
            Fingerprint.Text = await AppFacts.Sum(path);
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
            Fingerprint.Text = L.T("non leggibile: ") + problem.Message;
        }
    }

    private void OnOpenFolder(object sender, RoutedEventArgs e)
    {
        try
        {
            AppPaths.Ensure();
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{AppPaths.Folder}\"") { UseShellExecute = true });
        }
        catch (Exception problem) when (problem is System.ComponentModel.Win32Exception or IOException)
        {
            _ws.Say(L.T("La cartella non si apre: ") + problem.Message);
        }
    }

    private void OnWipe(object sender, RoutedEventArgs e)
    {
        if (!DuckDialog.Confirm(Window.GetWindow(this), L.T("Cancellare tutti i dati?"),
                L.F($"Ogni file in {AppPaths.Folder} viene sovrascritto e rimosso: nota, copie, impostazioni, scansioni e cassaforte. Non si torna indietro."),
                L.T("Cancella tutto"), danger: true))
        {
            return;
        }

        _ws.Wipe();
        Application.Current.Shutdown();
    }

    private MainWindow? Shell() => Window.GetWindow(this) as MainWindow;
}
