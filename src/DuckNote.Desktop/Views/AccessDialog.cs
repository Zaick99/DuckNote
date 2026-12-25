using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using DuckNote.App.Scanning;
using DuckNote.Desktop.Ui;
using DuckNote.Notes.Settings;
using DuckNote.Scan.Api;
using DuckNote.Scan.Snmp;

namespace DuckNote.Desktop.Views;

/// <summary>Cosa ha scelto la finestra dell'accesso: l'accesso salvato, o da eliminare.</summary>
public sealed record AccessChoice(AccessProfile Profile, bool Removed);

/// <summary>
/// Un accesso agli apparati della mappa, come nella versione WPF: il nome, SNMP (versione,
/// community o utente v3) o l'API della marca (la console UniFi con la chiave, un router MikroTik
/// con utente e password), gli indirizzi a cui vale da solo, e la prova su un apparato vero. I
/// campi del tipo non scelto non si salvano: niente credenziali dimenticate in giro.
/// </summary>
public static class AccessDialog
{
    internal static readonly (string Value, string Label)[] Versions =
        [("2c", "2c (e 1, se l'apparato parla solo quello)"), ("1", "Solo 1 (apparati vecchi)"), ("3", "3 (utente)"), ("3+2c", "3, poi 2c")];

    internal static readonly SnmpAuth[] Auths = [SnmpAuth.Auto, SnmpAuth.Md5, SnmpAuth.Sha1, SnmpAuth.Sha224, SnmpAuth.Sha256, SnmpAuth.Sha384, SnmpAuth.Sha512];

    internal static readonly SnmpPriv[] Privs = [SnmpPriv.Auto, SnmpPriv.None, SnmpPriv.Des, SnmpPriv.Aes128, SnmpPriv.Aes192, SnmpPriv.Aes256, SnmpPriv.Aes192Cisco, SnmpPriv.Aes256Cisco];

    /// <summary>"3 accessi" per le Impostazioni.</summary>
    public static string Count(int count) => count switch
    {
        0 => "Nessun accesso",
        1 => "1 accesso",
        _ => string.Create(CultureInfo.CurrentCulture, $"{count} accessi")
    };

    /// <summary>
    /// La finestra per un accesso nuovo (profile null, preset per partire gia' impostati) o da
    /// modificare; null se si annulla.
    /// </summary>
    public static async Task<AccessChoice?> Ask(Window? owner, AccessProfile? profile, IReadOnlyList<AccessProfile> others, SnmpReader reader, string suggestedHost = "", AccessProfile? preset = null)
    {
        if (owner is null)
        {
            return null;
        }

        AccessChoice? choice = null;
        bool editing = profile is not null;
        // un accesso nuovo puo' arrivare gia' impostato (dalla scheda della mappa: tipo, versione, nome)
        AccessProfile shown = profile?.Copy() ?? preset?.Copy() ?? new AccessProfile();
        Dictionary<string, string> certificates = new(shown.Certificates, StringComparer.Ordinal);
        CancellationTokenSource? testing = null;
        Window window = Dialog.Make(editing ? "Modifica l'accesso" : "Nuovo accesso", 620);
        FontFamily mono = Application.Current?.TryFindResource("Mono", out object? found) == true && found is FontFamily family ? family : FontFamily.Default;

        TextBox Field(string text, string hint, int most, bool code = true, bool secret = false)
        {
            TextBox box = new() { Text = text, PlaceholderText = hint, MaxLength = most, Height = 34 };
            if (code)
            {
                box.FontFamily = mono;
            }

            if (secret)
            {
                box.PasswordChar = '●';
                box.RevealPassword = false;
            }

            return box;
        }

        ComboBox Pick(string name, IEnumerable<string> items, int index)
        {
            ComboBox box = new() { ItemsSource = items.ToList(), SelectedIndex = Math.Max(0, index), HorizontalAlignment = HorizontalAlignment.Stretch, Height = 34 };
            Avalonia.Automation.AutomationProperties.SetName(box, name);
            return box;
        }

        // due campi affiancati che si dividono la larghezza (a stella)
        Grid Pair(string leftLabel, Control left, string rightLabel, Control right, string columns = "*,14,*")
        {
            Grid grid = new() { ColumnDefinitions = new ColumnDefinitions(columns) };
            StackPanel first = new() { Children = { Dialog.Label(leftLabel), left } };
            StackPanel second = new() { Children = { Dialog.Label(rightLabel), right } };
            grid.Children.Add(first);
            Grid.SetColumn(second, 2);
            grid.Children.Add(second);
            return grid;
        }

        TextBox name = Field(shown.Name, "Switch del piano terra, Console UniFi…", 60, code: false);
        Avalonia.Automation.AutomationProperties.SetName(name, "Nome dell'accesso");

        RadioButton kindSnmp = new() { Theme = Themes.Of("Segment"), GroupName = "accesskind", Content = "SNMP", Height = 28, Padding = new Thickness(12, 0) };
        RadioButton kindUniFi = new() { Theme = Themes.Of("Segment"), GroupName = "accesskind", Content = "API UniFi", Height = 28, Padding = new Thickness(12, 0) };
        RadioButton kindMikroTik = new() { Theme = Themes.Of("Segment"), GroupName = "accesskind", Content = "API MikroTik", Height = 28, Padding = new Thickness(12, 0) };
        Border kinds = Segments.Well(new Thickness(0), kindSnmp, kindUniFi, kindMikroTik);
        kinds.HorizontalAlignment = HorizontalAlignment.Left;

        // SNMP
        ComboBox version = Pick("Versione SNMP", Versions.Select(item => item.Label), Array.FindIndex(Versions, item => item.Value == shown.SnmpVersion));
        TextBox community = Field(shown.Community, "public", 128);
        TextBox user = Field(shown.User, "utente", 128);
        TextBox context = Field(shown.Context, "quasi sempre vuoto", 64);
        ComboBox auth = Pick("Autenticazione SNMPv3", Auths.Select(SnmpCredentials.Label), Array.IndexOf(Auths, SnmpCredentials.ParseAuth(shown.AuthProtocol)));
        TextBox authPwd = Field(shown.AuthPassword, string.Empty, 256, code: false, secret: true);
        ComboBox priv = Pick("Cifratura SNMPv3", Privs.Select(SnmpCredentials.Label), Array.IndexOf(Privs, SnmpCredentials.ParsePriv(shown.PrivProtocol)));
        TextBox privPwd = Field(shown.PrivPassword, "la stessa dell'autenticazione", 256, code: false, secret: true);
        Avalonia.Automation.AutomationProperties.SetName(authPwd, "Password di autenticazione SNMPv3");
        Avalonia.Automation.AutomationProperties.SetName(privPwd, "Password di cifratura SNMPv3");
        StackPanel communityRow = new() { Children = { Dialog.Label("COMMUNITY"), community } };
        Grid versionRow = new() { ColumnDefinitions = new ColumnDefinitions("*,14,*") };
        versionRow.Children.Add(new StackPanel { Children = { Dialog.Label("VERSIONE"), version } });
        Grid.SetColumn(communityRow, 2);
        versionRow.Children.Add(communityRow);
        StackPanel v3 = new()
        {
            Children =
            {
                Pair("UTENTE", user, "CONTESTO", context),
                Pair("AUTENTICAZIONE", auth, "PASSWORD", authPwd),
                Pair("CIFRATURA", priv, "PASSWORD DI CIFRATURA", privPwd),
                Dialog.Caption("Automatica: DuckNote prova i tipi più comuni. Password di cifratura vuota: la stessa dell'autenticazione. Sugli apparati UniFi: SHA e AES-128.")
            }
        };
        StackPanel snmpPanel = new() { Children = { versionRow, v3 } };

        // API UniFi
        TextBox console = Field(shown.Kind == AccessProfile.UniFi ? shown.Address : string.Empty, "192.168.1.1 (vuoto: l'apparato stesso)", 260);
        TextBox site = Field(shown.Site, "default", 128);
        TextBox key = Field(shown.ApiKey, string.Empty, 512, secret: true);
        Avalonia.Automation.AutomationProperties.SetName(key, "Chiave dell'API UniFi");
        StackPanel unifiPanel = new()
        {
            Children =
            {
                Pair("CONSOLE", console, "SITO", site, "2*,14,*"),
                Dialog.Label("CHIAVE API"), key,
                Dialog.Caption("La chiave si crea in UniFi Network, Impostazioni › Control Plane › Integrations (UniFi Network 9 o successivo). Una console vale per tutti i suoi apparati: switch, access point, gateway.")
            }
        };

        // API MikroTik
        TextBox router = Field(shown.Kind == AccessProfile.MikroTik ? shown.Address : string.Empty, "vuoto: l'apparato stesso", 260);
        TextBox apiUser = Field(shown.ApiUser, "ducknote", 128);
        TextBox apiPwd = Field(shown.ApiPassword, string.Empty, 256, code: false, secret: true);
        Avalonia.Automation.AutomationProperties.SetName(apiPwd, "Password MikroTik");
        StackPanel mikrotikPanel = new()
        {
            Children =
            {
                Dialog.Label("ROUTER"), router,
                Pair("UTENTE", apiUser, "PASSWORD", apiPwd),
                Dialog.Caption("RouterOS 7 con il servizio www-ssl acceso (IP › Services). Basta un utente del gruppo read.")
            }
        };

        // il certificato: ricordato la prima volta, per indirizzo; da li' vale solo quello
        TextBlock certificateText = Dialog.Caption(string.Empty);
        Button forget = Dialog.Button("Dimentica i certificati", "Quiet", () => { });
        Grid certificateInside = new() { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        certificateInside.Children.Add(new StackPanel { Children = { Dialog.Tinted(new TextBlock { Text = "Certificati", FontWeight = FontWeight.SemiBold }, "Label"), certificateText } });
        forget.Margin = new Thickness(12, 0, 0, 0);
        forget.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(forget, 1);
        certificateInside.Children.Add(forget);
        Border certificateRow = new() { Child = certificateInside, Padding = new Thickness(12, 9), CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Margin = new Thickness(0, 14, 0, 0) };
        certificateRow.Bind(Border.BackgroundProperty, certificateRow.GetResourceObservable("BgFieldAlt"));
        certificateRow.Bind(Border.BorderBrushProperty, certificateRow.GetResourceObservable("Separator"));

        // a chi vale da solo
        TextBox hosts = new()
        {
            Text = string.Join('\n', shown.HostPatterns()),
            AcceptsReturn = true,
            TextWrapping = TextWrapping.NoWrap,
            Height = 92,
            VerticalContentAlignment = VerticalAlignment.Top,
            Padding = new Thickness(10, 8),
            PlaceholderText = "192.168.10.0/24\n10.0.0.1-50\nsw-*.example.local",
            FontFamily = mono
        };
        Avalonia.Automation.AutomationProperties.SetName(hosts, "Apparati a cui vale");
        TextBlock hostsText = Dialog.Caption(string.Empty);

        // la prova
        TextBox testHost = Field(suggestedHost.Trim().Length > 0 ? suggestedHost.Trim() : FirstAddress(shown), "l'indirizzo di un apparato", 253);
        Avalonia.Automation.AutomationProperties.SetName(testHost, "Indirizzo da provare");
        Button test = Dialog.Button("Prova", "Soft", () => { });
        test.Height = 34;
        test.Margin = new Thickness(10, 0, 0, 0);
        Grid testRow = new() { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        testRow.Children.Add(testHost);
        Grid.SetColumn(test, 1);
        testRow.Children.Add(test);
        TextBlock testText = new() { FontSize = 11.5, TextWrapping = TextWrapping.Wrap, IsVisible = false, Margin = new Thickness(2, 6, 0, 0) };

        TextBlock problem = Dialog.Tinted(new TextBlock { FontSize = 11.5, TextWrapping = TextWrapping.Wrap, IsVisible = false, Margin = new Thickness(2, 10, 0, 0) }, "Red");

        string Kind() => kindUniFi.IsChecked == true ? AccessProfile.UniFi : kindMikroTik.IsChecked == true ? AccessProfile.MikroTik : AccessProfile.Snmp;

        void ShowKind()
        {
            string kind = Kind();
            Motion.Appear(snmpPanel, kind == AccessProfile.Snmp, 8, 220);
            Motion.Appear(unifiPanel, kind == AccessProfile.UniFi, 8, 220);
            Motion.Appear(mikrotikPanel, kind == AccessProfile.MikroTik, 8, 220);
            Motion.Appear(certificateRow, kind != AccessProfile.Snmp, 8, 220);
        }

        void ShowVersion()
        {
            string value = Versions[Math.Max(0, version.SelectedIndex)].Value;
            Motion.Appear(communityRow, value != "3");
            Motion.Appear(v3, value is "3" or "3+2c", 8, 220);
        }

        void DescribeHosts()
        {
            int count = new AccessProfile { Hosts = hosts.Text ?? string.Empty }.HostPatterns().Count;
            hostsText.Text = count == 0
                ? "Vuoto: l'accesso vale solo per gli apparati a cui lo scegli sulla scheda della mappa."
                : $"Gli apparati di {(count == 1 ? "questa voce" : $"queste {count} voci")} lo usano da soli. Indirizzi, reti (/24), intervalli (10.0.0.1-50) e nomi con l'asterisco.";
        }

        void ShowCertificates(string? note = null)
        {
            if (certificates.Count == 0)
            {
                certificateText.Text = note ?? "Nessuno ancora. Il primo certificato fatto da sé che una console o un router presenta si ricorda, per il suo indirizzo; da lì vale solo quello, come con SSH.";
                Motion.Appear(forget, false);
                return;
            }

            IEnumerable<string> list = certificates.Take(3).Select(pair => $"{pair.Key} ({Short(pair.Value)})");
            string more = certificates.Count > 3 ? $" e altri {certificates.Count - 3}" : string.Empty;
            certificateText.Text = (note is null ? string.Empty : note + " ") + $"Ricordati: {string.Join(", ", list)}{more}. Se ne rinnovi uno, dimenticalo e si ricorda quello nuovo.";
            Motion.Appear(forget);
        }

        forget.Click += (_, _) =>
        {
            certificates.Clear();
            ShowCertificates("Dimenticati: alla prossima lettura si ricordano quelli che si vedono.");
        };

        AccessProfile Collect(bool forSave)
        {
            AccessProfile result = profile?.Copy() ?? new AccessProfile();
            string kind = Kind();
            result.Name = (name.Text ?? string.Empty).Trim();
            result.Kind = kind;
            result.SnmpVersion = Versions[Math.Max(0, version.SelectedIndex)].Value;
            result.Community = (community.Text ?? string.Empty).Trim();
            result.User = (user.Text ?? string.Empty).Trim();
            result.AuthProtocol = SnmpCredentials.Name(Auths[Math.Max(0, auth.SelectedIndex)]);
            result.AuthPassword = authPwd.Text ?? string.Empty;
            result.PrivProtocol = SnmpCredentials.Name(Privs[Math.Max(0, priv.SelectedIndex)]);
            result.PrivPassword = privPwd.Text ?? string.Empty;
            result.Context = (context.Text ?? string.Empty).Trim();
            result.Address = kind == AccessProfile.UniFi ? (console.Text ?? string.Empty).Trim() : kind == AccessProfile.MikroTik ? (router.Text ?? string.Empty).Trim() : string.Empty;
            result.ApiKey = (key.Text ?? string.Empty).Trim();
            result.Site = (site.Text ?? string.Empty).Trim();
            result.ApiUser = (apiUser.Text ?? string.Empty).Trim();
            result.ApiPassword = apiPwd.Text ?? string.Empty;
            result.Certificates = new Dictionary<string, string>(certificates, StringComparer.Ordinal);
            result.Hosts = string.Join("\n", new AccessProfile { Hosts = hosts.Text ?? string.Empty }.HostPatterns());

            if (!forSave)
            {
                return result;
            }

            if (kind == AccessProfile.Snmp)
            {
                result.Address = result.ApiKey = result.Site = result.ApiUser = result.ApiPassword = string.Empty;
                result.Certificates = new Dictionary<string, string>(StringComparer.Ordinal);
            }
            else
            {
                result.Community = result.User = result.AuthPassword = result.PrivPassword = result.Context = string.Empty;
                result.SnmpVersion = "2c";
                result.AuthProtocol = result.PrivProtocol = "auto";
                if (kind == AccessProfile.UniFi)
                {
                    result.ApiUser = result.ApiPassword = string.Empty;
                }
                else
                {
                    result.ApiKey = result.Site = string.Empty;
                }
            }

            return result.Sane();
        }

        void Refuse(string text, Control field)
        {
            problem.Text = text;
            Motion.Appear(problem);
            field.Focus();
            Kit.Shake(field);
            problem.BringIntoView();
        }

        async void Test()
        {
            string host = (testHost.Text ?? string.Empty).Trim();
            AccessProfile candidate = Collect(forSave: false);
            if (host.Length == 0 && candidate.IsApi && candidate.Address.Length > 0)
            {
                host = ApiHttp.HostOf(candidate.Address);
                testHost.Text = host;
            }

            if (host.Length == 0)
            {
                Refuse("Scrivi l'indirizzo di un apparato da provare.", testHost);
                return;
            }

            testing?.Cancel();
            testing = new CancellationTokenSource();
            CancellationToken token = testing.Token;
            Motion.Appear(problem, false);
            Motion.Appear(testText);
            testText.Bind(TextBlock.ForegroundProperty, testText.GetResourceObservable("LabelSecondary"));
            testText.Text = $"Provo {host}…";
            test.IsEnabled = false;
            try
            {
                AccessTest result = await reader.TestAsync(host, candidate.ToDeviceAccess(), token);
                if (token.IsCancellationRequested)
                {
                    return;
                }

                (bool ok, string text) = MapFeed.TestText(host, result);
                testText.Text = text;
                testText.Bind(TextBlock.ForegroundProperty, testText.GetResourceObservable(ok ? "Green" : "Red"));
                Motion.Show(testText, 6, 200);

                if (result.Certificate.Length > 0 && !result.CertificateChanged && result.CertificateHost.Length > 0 && !certificates.ContainsKey(result.CertificateHost))
                {
                    certificates[result.CertificateHost] = ApiCertificateCheck.Normalize(result.Certificate);
                    ShowCertificates($"Visto adesso quello di {result.CertificateHost}: si ricorda con Salva.");
                }
                else if (result.CertificateChanged)
                {
                    ShowCertificates($"{result.CertificateHost} ora presenta {Short(result.Certificate)}, diverso da quello ricordato.");
                }
            }
            catch (Exception failure) when (failure is System.Net.Sockets.SocketException or InvalidOperationException or IOException or System.Net.Http.HttpRequestException)
            {
                testText.Text = "La prova non è riuscita: " + failure.Message;
                testText.Bind(TextBlock.ForegroundProperty, testText.GetResourceObservable("Red"));
            }
            catch (OperationCanceledException)
            {
            }
            finally
            {
                test.IsEnabled = true;
            }
        }

        test.Click += (_, _) => Test();
        testHost.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                Test();
                e.Handled = true;
            }
        };

        void Save()
        {
            AccessProfile result = Collect(forSave: true);
            if (AccessProfiles.Problem(result, others) is { } wrong)
            {
                string kind = Kind();
                Refuse(wrong, wrong.Contains("Vale per", StringComparison.Ordinal) ? hosts
                    : wrong.Contains("chiave", StringComparison.Ordinal) ? key
                    : wrong.Contains("indirizzo", StringComparison.Ordinal) ? (kind == AccessProfile.UniFi ? console : router)
                    : wrong.Contains("utente", StringComparison.OrdinalIgnoreCase) ? (kind == AccessProfile.MikroTik ? apiUser : user)
                    : name);
                return;
            }

            choice = new AccessChoice(result, Removed: false);
            window.Close();
        }

        name.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                Save();
                e.Handled = true;
            }
        };

        foreach (RadioButton kind in new[] { kindSnmp, kindUniFi, kindMikroTik })
        {
            kind.IsCheckedChanged += (_, _) =>
            {
                if (kind.IsChecked == true)
                {
                    ShowKind();
                }
            };
        }

        version.SelectionChanged += (_, _) => ShowVersion();
        hosts.TextChanged += (_, _) => DescribeHosts();
        (shown.Kind == AccessProfile.UniFi ? kindUniFi : shown.Kind == AccessProfile.MikroTik ? kindMikroTik : kindSnmp).IsChecked = true;
        ShowKind();
        ShowVersion();
        DescribeHosts();
        ShowCertificates();

        List<Control> buttons = [];
        Button? remove = null;
        if (profile is not null)
        {
            remove = Dialog.Button("Elimina l'accesso", "Danger", async () =>
            {
                if (await Message.Ask(window, $"Eliminare «{profile.Name}»?",
                        "Gli apparati che lo usano tornano all'accesso che vale per il loro indirizzo, o all'SNMP predefinito. Sulla mappa resta il nome finché non ne scegli un altro.", "Elimina", danger: true))
                {
                    choice = new AccessChoice(profile, Removed: true);
                    window.Close();
                }
            });
        }

        buttons.Add(Dialog.Button("Annulla", "Quiet", window.Close));
        buttons.Add(Dialog.Button(editing ? "Salva" : "Crea l'accesso", "Primary", Save));

        Grid head = new() { ColumnDefinitions = new ColumnDefinitions("*,14,Auto") };
        head.Children.Add(new StackPanel { Children = { Dialog.Label("NOME"), name } });
        StackPanel kindBlock = new() { Children = { Dialog.Label("TIPO"), kinds } };
        Grid.SetColumn(kindBlock, 2);
        head.Children.Add(kindBlock);

        StackPanel body = new()
        {
            Margin = new Thickness(0, 0, 6, 0),
            Children =
            {
                Dialog.Caption("Come DuckNote legge un apparato: SNMP o l'API della marca. Sulla mappa resta solo il nome dell'accesso; le credenziali stanno qui, cifrate con la cassaforte quando c'è."),
                head,
                snmpPanel,
                unifiPanel,
                mikrotikPanel,
                certificateRow,
                Dialog.Label("VALE PER, UNO PER RIGA"), hosts,
                hostsText,
                Dialog.Label("PROVA"), testRow,
                testText,
                problem
            }
        };

        // la finestra sta nello schermo: il resto scorre
        double most = Math.Max(320, (owner.Screens.ScreenFromWindow(owner)?.WorkingArea.Height ?? 900) / (owner.RenderScaling > 0 ? owner.RenderScaling : 1) - 240);
        ScrollViewer scroller = new() { Content = body, MaxHeight = most, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto };

        Grid bottom = new() { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        if (remove is not null)
        {
            remove.VerticalAlignment = VerticalAlignment.Bottom;
            bottom.Children.Add(remove);
        }

        StackPanel right = Dialog.Buttons([.. buttons]);
        Grid.SetColumn(right, 1);
        bottom.Children.Add(right);

        window.Content = new StackPanel
        {
            Margin = new Thickness(24, 22),
            Children =
            {
                Dialog.Heading(window.Title ?? string.Empty),
                scroller,
                bottom
            }
        };

        window.Closed += (_, _) => testing?.Cancel();
        window.Opened += (_, _) => name.Focus();
        await window.ShowDialog(owner);
        return choice;
    }

    private static string Short(string fingerprint)
    {
        string pretty = ApiCertificateCheck.Pretty(fingerprint);
        return pretty.Length > 17 ? pretty[..17] + "…" : pretty;
    }

    /// <summary>Il primo indirizzo da provare: quello della console o del router, o il primo singolo di "Vale per".</summary>
    private static string FirstAddress(AccessProfile profile)
    {
        if (profile.IsApi && profile.Address.Trim().Length > 0)
        {
            return ApiHttp.HostOf(profile.Address.Trim());
        }

        return profile.HostPatterns().FirstOrDefault(pattern => System.Net.IPAddress.TryParse(pattern, out _)) ?? string.Empty;
    }
}
