using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DuckNote.App.Dialogs;
using DuckNote.App.Scanning;
using DuckNote.App.Theme;
using DuckNote.App.Ui;
using DuckNote.Notes.Settings;
using DuckNote.Scan.Api;
using DuckNote.Scan.Snmp;

namespace DuckNote.App.Views;

/// <summary>Cosa ha scelto la finestra dell'accesso: l'accesso salvato, o da eliminare.</summary>
public sealed record AccessChoice(AccessProfile Profile, bool Removed);

/// <summary>
/// Un accesso agli apparati della mappa: il nome, SNMP (versione, community o utente v3) o l'API
/// della marca (la console UniFi con la chiave, un router MikroTik con utente e password), gli
/// indirizzi a cui vale da solo, e la prova su un apparato vero. I campi del tipo non scelto non
/// si salvano: niente credenziali dimenticate in giro.
/// </summary>
public partial class AccessDialog : Window
{
    /// <summary>Le versioni di SNMP come le scrive l'accesso e come si leggono.</summary>
    internal static readonly (string Value, string Label)[] Versions =
        [("2c", "2c (e 1, se l'apparato parla solo quello)"), ("1", "Solo 1 (apparati vecchi)"), ("3", "3 (utente)"), ("3+2c", "3, poi 2c")];

    internal static readonly SnmpAuth[] Auths = [SnmpAuth.Auto, SnmpAuth.Md5, SnmpAuth.Sha1, SnmpAuth.Sha224, SnmpAuth.Sha256, SnmpAuth.Sha384, SnmpAuth.Sha512];

    internal static readonly SnmpPriv[] Privs = [SnmpPriv.Auto, SnmpPriv.None, SnmpPriv.Des, SnmpPriv.Aes128, SnmpPriv.Aes192, SnmpPriv.Aes256, SnmpPriv.Aes192Cisco, SnmpPriv.Aes256Cisco];

    private readonly AccessProfile? _original;
    private readonly IReadOnlyList<AccessProfile> _others;
    private readonly SnmpReader _reader;
    private readonly Dictionary<string, string> _certificates;
    private CancellationTokenSource? _testing;
    private AccessChoice? _choice;

    private AccessDialog(AccessProfile? profile, IReadOnlyList<AccessProfile> others, SnmpReader reader, string suggestedHost, AccessProfile? preset)
    {
        InitializeComponent();
        _original = profile;
        _others = others;
        _reader = reader;

        // un accesso nuovo puo' arrivare gia' impostato (dalla scheda della mappa: tipo, versione, nome)
        AccessProfile shown = profile?.Copy() ?? preset?.Copy() ?? new AccessProfile();
        _certificates = new Dictionary<string, string>(shown.Certificates, StringComparer.Ordinal);
        bool editing = profile is not null;
        Head.Text = editing ? "Modifica l'accesso" : "Nuovo accesso";
        BtnRemove.Visibility = editing ? Visibility.Visible : Visibility.Collapsed;
        BtnSave.Content = editing ? "Salva" : "Crea l'accesso";

        NameBox.Text = shown.Name;
        VersionBox.ItemsSource = Versions.Select(item => item.Label).ToList();
        VersionBox.SelectedIndex = Math.Max(0, Array.FindIndex(Versions, item => item.Value == shown.SnmpVersion));
        AuthBox.ItemsSource = Auths.Select(SnmpCredentials.Label).ToList();
        AuthBox.SelectedIndex = Math.Max(0, Array.IndexOf(Auths, SnmpCredentials.ParseAuth(shown.AuthProtocol)));
        PrivBox.ItemsSource = Privs.Select(SnmpCredentials.Label).ToList();
        PrivBox.SelectedIndex = Math.Max(0, Array.IndexOf(Privs, SnmpCredentials.ParsePriv(shown.PrivProtocol)));
        CommunityBox.Text = shown.Community;
        UserBox.Text = shown.User;
        ContextBox.Text = shown.Context;
        AuthPwd.Password = shown.AuthPassword;
        PrivPwd.Password = shown.PrivPassword;
        ConsoleBox.Text = shown.Kind == AccessProfile.UniFi ? shown.Address : string.Empty;
        RouterBox.Text = shown.Kind == AccessProfile.MikroTik ? shown.Address : string.Empty;
        SiteBox.Text = shown.Site;
        KeyPwd.Password = shown.ApiKey;
        ApiUserBox.Text = shown.ApiUser;
        ApiPwd.Password = shown.ApiPassword;
        HostsBox.Text = string.Join(Environment.NewLine, shown.HostPatterns());
        TestBox.Text = suggestedHost.Trim().Length > 0 ? suggestedHost.Trim() : FirstAddress(shown);
        (shown.Kind == AccessProfile.UniFi ? KindUniFi : shown.Kind == AccessProfile.MikroTik ? KindMikroTik : KindSnmp).IsChecked = true;
        ShowKind();
        ShowVersion();
        ShowCertificates();
        DescribeHosts();

        NameBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                OnSave(this, new RoutedEventArgs());
            }
        };

        TestBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                OnTest(this, new RoutedEventArgs());
            }
        };

        Loaded += (_, _) =>
        {
            // la finestra sta nello schermo: il resto scorre
            Body.MaxHeight = Math.Max(320, SystemParameters.WorkArea.Height - 220);
            Motion.OpenDialog(Root);
            NameBox.Focus();
        };

        Closed += (_, _) => _testing?.Cancel();

        MouseLeftButtonDown += (_, e) =>
        {
            if (e.ButtonState == MouseButtonState.Pressed && e.OriginalSource is not (TextBox or PasswordBox or ComboBox))
            {
                try
                {
                    DragMove();
                }
                catch (InvalidOperationException)
                {
                }
            }
        };
    }

    /// <summary>
    /// La finestra per un accesso nuovo (profile null, preset per partire gia' impostati) o da
    /// modificare; null se si annulla.
    /// </summary>
    public static AccessChoice? Ask(Window? owner, AccessProfile? profile, IReadOnlyList<AccessProfile> others, SnmpReader reader, string suggestedHost = "", AccessProfile? preset = null)
    {
        AccessDialog dialog = new(profile, others, reader, suggestedHost, preset);

        if (owner is { IsVisible: true })
        {
            dialog.Owner = owner;
        }

        return dialog.ShowDialog() == true ? dialog._choice : null;
    }

    private string Kind => KindUniFi.IsChecked == true ? AccessProfile.UniFi : KindMikroTik.IsChecked == true ? AccessProfile.MikroTik : AccessProfile.Snmp;

    private void OnKind(object sender, RoutedEventArgs e)
    {
        if (IsInitialized && SnmpPanel is not null)
        {
            ShowKind();
        }
    }

    private void ShowKind()
    {
        string kind = Kind;
        SnmpPanel.Visibility = kind == AccessProfile.Snmp ? Visibility.Visible : Visibility.Collapsed;
        UniFiPanel.Visibility = kind == AccessProfile.UniFi ? Visibility.Visible : Visibility.Collapsed;
        MikroTikPanel.Visibility = kind == AccessProfile.MikroTik ? Visibility.Visible : Visibility.Collapsed;
        CertificateRow.Visibility = kind == AccessProfile.Snmp ? Visibility.Collapsed : Visibility.Visible;
        HeadGlyph.Text = kind == AccessProfile.Snmp ? "" : "";
    }

    private void OnVersion(object sender, SelectionChangedEventArgs e)
    {
        if (IsInitialized && CommunityRow is not null)
        {
            ShowVersion();
        }
    }

    /// <summary>La community serve con v1 e v2c (e come riserva di "3, poi 2c"), l'utente con v3.</summary>
    private void ShowVersion()
    {
        string version = Versions[Math.Max(0, VersionBox.SelectedIndex)].Value;
        CommunityRow.Visibility = version == "3" ? Visibility.Hidden : Visibility.Visible;
        V3Rows.Visibility = version is "3" or "3+2c" ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnHosts(object sender, TextChangedEventArgs e)
    {
        if (IsInitialized && HostsText is not null)
        {
            DescribeHosts();
        }
    }

    private void DescribeHosts()
    {
        AccessProfile probe = new() { Hosts = HostsBox.Text };
        int count = probe.HostPatterns().Count;
        HostsText.Text = count == 0
            ? "Vuoto: l'accesso vale solo per gli apparati a cui lo scegli sulla scheda della mappa."
            : $"Gli apparati di {(count == 1 ? "questa voce" : $"queste {count} voci")} lo usano da soli. Indirizzi, reti (/24), intervalli (10.0.0.1-50) e nomi con l'asterisco.";
    }

    /// <summary>I certificati ricordati: per quali indirizzi, e l'inizio dell'impronta.</summary>
    private void ShowCertificates(string? note = null)
    {
        if (_certificates.Count == 0)
        {
            CertificateText.Text = note ?? "Nessuno ancora. Il primo certificato fatto da sé che una console o un router presenta si ricorda, per il suo indirizzo; da lì vale solo quello, come con SSH.";
            BtnForget.Visibility = Visibility.Collapsed;
            return;
        }

        IEnumerable<string> shown = _certificates.Take(3).Select(pair => $"{pair.Key} ({Short(pair.Value)})");
        string more = _certificates.Count > 3 ? $" e altri {_certificates.Count - 3}" : string.Empty;
        CertificateText.Text = (note is null ? string.Empty : note + " ") + $"Ricordati: {string.Join(", ", shown)}{more}. Se ne rinnovi uno, dimenticalo e si ricorda quello nuovo.";
        BtnForget.Visibility = Visibility.Visible;
    }

    private static string Short(string fingerprint)
    {
        string pretty = ApiCertificateCheck.Pretty(fingerprint);
        return pretty.Length > 17 ? pretty[..17] + "…" : pretty;
    }

    private void OnForget(object sender, RoutedEventArgs e)
    {
        _certificates.Clear();
        ShowCertificates("Dimenticati: alla prossima lettura si ricordano quelli che si vedono.");
    }

    /// <summary>L'accesso com'e' scritto adesso; forSave: senza le credenziali dell'altro tipo.</summary>
    private AccessProfile Collect(bool forSave)
    {
        AccessProfile profile = _original?.Copy() ?? new AccessProfile();
        string kind = Kind;
        profile.Name = NameBox.Text.Trim();
        profile.Kind = kind;
        profile.SnmpVersion = Versions[Math.Max(0, VersionBox.SelectedIndex)].Value;
        profile.Community = CommunityBox.Text.Trim();
        profile.User = UserBox.Text.Trim();
        profile.AuthProtocol = SnmpCredentials.Name(Auths[Math.Max(0, AuthBox.SelectedIndex)]);
        profile.AuthPassword = AuthPwd.Password;
        profile.PrivProtocol = SnmpCredentials.Name(Privs[Math.Max(0, PrivBox.SelectedIndex)]);
        profile.PrivPassword = PrivPwd.Password;
        profile.Context = ContextBox.Text.Trim();
        profile.Address = kind == AccessProfile.UniFi ? ConsoleBox.Text.Trim() : kind == AccessProfile.MikroTik ? RouterBox.Text.Trim() : string.Empty;
        profile.ApiKey = KeyPwd.Password.Trim();
        profile.Site = SiteBox.Text.Trim();
        profile.ApiUser = ApiUserBox.Text.Trim();
        profile.ApiPassword = ApiPwd.Password;
        profile.Certificates = new Dictionary<string, string>(_certificates, StringComparer.Ordinal);
        profile.Hosts = string.Join("\n", new AccessProfile { Hosts = HostsBox.Text }.HostPatterns());

        if (!forSave)
        {
            return profile;
        }

        if (kind == AccessProfile.Snmp)
        {
            profile.Address = profile.ApiKey = profile.Site = profile.ApiUser = profile.ApiPassword = string.Empty;
            profile.Certificates = new Dictionary<string, string>(StringComparer.Ordinal);
        }
        else
        {
            profile.Community = profile.User = profile.AuthPassword = profile.PrivPassword = profile.Context = string.Empty;
            profile.SnmpVersion = "2c";
            profile.AuthProtocol = profile.PrivProtocol = "auto";
            if (kind == AccessProfile.UniFi)
            {
                profile.ApiUser = profile.ApiPassword = string.Empty;
            }
            else
            {
                profile.ApiKey = profile.Site = string.Empty;
            }
        }

        return profile.Sane();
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

    private async void OnTest(object sender, RoutedEventArgs e)
    {
        string host = TestBox.Text.Trim();
        AccessProfile profile = Collect(forSave: false);
        if (host.Length == 0 && profile.IsApi && profile.Address.Length > 0)
        {
            host = ApiHttp.HostOf(profile.Address);
            TestBox.Text = host;
        }

        if (host.Length == 0)
        {
            Complain("Scrivi l'indirizzo di un apparato da provare.", TestBox);
            return;
        }

        _testing?.Cancel();
        _testing = new CancellationTokenSource();
        CancellationToken token = _testing.Token;
        Problem.Visibility = Visibility.Collapsed;
        TestText.Visibility = Visibility.Visible;
        TestText.SetResourceReference(TextBlock.ForegroundProperty, "LabelSecondary");
        TestText.Text = $"Provo {host}…";
        BtnTest.IsEnabled = false;
        try
        {
            AccessTest test = await _reader.TestAsync(host, profile.ToDeviceAccess(), token);
            if (token.IsCancellationRequested)
            {
                return;
            }

            (bool ok, string text) = MapFeed.TestText(host, test);
            TestText.Text = text;
            TestText.SetResourceReference(TextBlock.ForegroundProperty, ok ? "Green" : "Red");
            Fx.Pop(TestText);

            // il certificato fatto da se' visto con la prova: si ricorda (se Salva), come farebbe la lettura
            if (test.Certificate.Length > 0 && !test.CertificateChanged && test.CertificateHost.Length > 0 && !_certificates.ContainsKey(test.CertificateHost))
            {
                _certificates[test.CertificateHost] = ApiCertificateCheck.Normalize(test.Certificate);
                ShowCertificates($"Visto adesso quello di {test.CertificateHost}: si ricorda con Salva.");
            }
            else if (test.CertificateChanged)
            {
                ShowCertificates($"{test.CertificateHost} ora presenta {Short(test.Certificate)}, diverso da quello ricordato.");
            }
        }
        catch (Exception problem) when (problem is System.Net.Sockets.SocketException or InvalidOperationException or System.IO.IOException or System.Net.Http.HttpRequestException)
        {
            TestText.Text = "La prova non è riuscita: " + problem.Message;
            TestText.SetResourceReference(TextBlock.ForegroundProperty, "Red");
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            BtnTest.IsEnabled = true;
        }
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        AccessProfile profile = Collect(forSave: true);
        if (AccessProfiles.Problem(profile, _others) is { } wrong)
        {
            Complain(wrong, wrong.Contains("nome", StringComparison.OrdinalIgnoreCase) && !wrong.Contains("utente", StringComparison.OrdinalIgnoreCase) ? NameBox
                : wrong.Contains("Vale per", StringComparison.Ordinal) ? HostsBox
                : wrong.Contains("chiave", StringComparison.Ordinal) ? KeyPwd
                : wrong.Contains("indirizzo", StringComparison.Ordinal) ? (Kind == AccessProfile.UniFi ? ConsoleBox : RouterBox)
                : Kind == AccessProfile.MikroTik ? ApiUserBox : UserBox);
            return;
        }

        _choice = new AccessChoice(profile, Removed: false);
        Motion.CloseDialog(this, Root, true);
    }

    private void OnRemove(object sender, RoutedEventArgs e)
    {
        if (_original is null || !DuckDialog.Confirm(this, $"Eliminare «{_original.Name}»?",
                "Gli apparati che lo usano tornano all'accesso che vale per il loro indirizzo, o all'SNMP predefinito. Sulla mappa resta il nome finché non ne scegli un altro.", "Elimina", danger: true))
        {
            return;
        }

        _choice = new AccessChoice(_original, Removed: true);
        Motion.CloseDialog(this, Root, true);
    }

    private void OnCancel(object sender, RoutedEventArgs e) => Motion.CloseDialog(this, Root, false);

    private void Complain(string message, FrameworkElement field)
    {
        ProblemText.Text = message;
        Problem.Visibility = Visibility.Visible;
        field.Focus();
        Fx.Shake(field);
        Problem.BringIntoView();
    }

    /// <summary>"3 accessi" per le Impostazioni.</summary>
    public static string Count(int count) => count switch
    {
        0 => "Nessun accesso",
        1 => "1 accesso",
        _ => string.Create(CultureInfo.CurrentCulture, $"{count} accessi")
    };
}
