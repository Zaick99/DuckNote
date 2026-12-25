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
using DuckNote.Notes.Maps;
using DuckNote.Notes.Settings;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using CalendarWeb = DuckNote.Notes.Calendar.CalendarPage;
using MapWeb = DuckNote.Notes.Maps.MapPage;

namespace DuckNote.App.Pages;

/// <summary>
/// Il calendario della nota: la pagina web del calendario (DuckNote.Notes/Web, la stessa del Mac)
/// in un WebView2 "di composizione", come la mappa (si vede anche nella finestra trasparente).
/// Il calendario vero sta nel Workspace: la pagina manda i cambiamenti (op) e riceve il calendario
/// aggiornato (dc.data), gli host e gli apparati della mappa per i legami, il tema. Un legame
/// cliccato apre la pagina Rete o la mappa.
/// </summary>
public sealed class CalendarPage : UserControl, IDuckPage
{
    private const string Address = "https://ducknote.invalid/calendario";

    private readonly Workspace _ws;
    private readonly SafeWebView _web = new() { Focusable = true };
    private readonly EngineNotice _missing = new();
    private readonly DispatcherTimer _hosts = new() { Interval = TimeSpan.FromMilliseconds(600) };

    /// <summary>Quello che si e' chiesto prima che la pagina fosse pronta (una voce da scrivere, un giorno da mostrare).</summary>
    private readonly List<string> _waiting = [];

    private bool _starting;
    private bool _ready;
    private bool _front;

    public CalendarPage(Workspace ws)
    {
        _ws = ws;
        _web.CreationProperties = new CoreWebView2CreationProperties
        {
            UserDataFolder = AppPaths.WebEngine,
            IsInPrivateModeEnabled = true,
            Language = System.Globalization.CultureInfo.CurrentCulture.Name
        };
        _web.SetResourceReference(BackgroundProperty, "BgContent");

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

        ws.NoteReplaced += () => Dispatcher.BeginInvoke(Load);
        ws.CalendarChanged += () => Dispatcher.BeginInvoke(PushData);
        ws.HostsChanged += () =>
        {
            if (_front && !_hosts.IsEnabled)
            {
                _hosts.Start();
            }
        };
        ThemeManager.Changed += _ => PushTheme();

        Loaded += async (_, _) => await Start();
    }

    /// <summary>Un tasto della finestra premuto nel calendario (F9, Ctrl+L...): lo gestisce la finestra.</summary>
    public event Action<string>? WindowKey;

    /// <summary>Un legame con un host: lo si vede nella pagina Rete.</summary>
    public event Action<string>? HostWanted;

    /// <summary>Un legame con un apparato: lo si vede sulla mappa (identificativo dell'apparato o indirizzo).</summary>
    public event Action<string>? DeviceWanted;

    /// <summary>«Apri intervento» su una voce: il suo foglio (nuovo da modello, o quello che ha).</summary>
    public event Action<string>? InterventionWanted;

    /// <summary>Un'attivita' nata da una riga: il suo foglio, col cursore sulla riga.</summary>
    public event Action<string>? RowWanted;

    public void OnShown()
    {
        _front = true;

        if (_ready)
        {
            // la pagina la fa entrare gia' la finestra (Fx.PageIn): qui solo la cascata, se aspettava
            Enter();
            PushHosts();
            PushDevices();
            // i fogli degli interventi rinominati nel frattempo
            Call($"dc.sheets({Js(_ws.InterventionSheets())})");
            _web.Focus();
            Call("dc.focus()");
        }
        else if (!_starting && IsLoaded && _web.Problem is null)
        {
            _ = Start();
        }
    }

    private void Enter()
    {
        _web.Expect();
        Call("dc.shown(false)");
    }

    public void OnHidden()
    {
        _front = false;

        if (_ready)
        {
            Call("dc.hidden()");
        }
    }

    /// <summary>Una voce nuova gia' avviata, da Rete o dalla mappa: { kind, title, date, link }.</summary>
    public void Compose(object seed) => Later($"dc.compose({Js(seed)})");

    /// <summary>Un giorno, e la voce "id@giorno" se c'e' (da un avviso).</summary>
    public void Show(DateOnly day, string? key = null) =>
        Later($"dc.show({Js(day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture))}, {Js(key)})");

    /// <summary>La nota si chiude a chiave: via il calendario dalla pagina, subito.</summary>
    public void Forget() => Call("dc.clear()");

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
                ? core.Environment.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes(CalendarWeb.Html(DuckNote.Notes.WebBoot.Theme(ThemeManager.Effective)))), 200, "OK", "Content-Type: text/html; charset=utf-8")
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
            // il motore si e' fermato: si ricarica la pagina, il calendario e' al sicuro nella nota
            _ready = false;
            _web.CoreWebView2?.Navigate(Address);
        });

        core.Navigate(Address);
    }

    private void ShowMissing(Exception problem)
    {
        _ready = false;
        _web.Visibility = Visibility.Collapsed;
        _missing.Show(problem, L.T("Il calendario non è partito"), L.T("I promemoria suonano lo stesso, e il calendario salvato nella nota resta com'è."));
    }

    // ------------------------------------------------------------------ verso la pagina

    private void Later(string script)
    {
        if (_ready)
        {
            Call(script);
        }
        else
        {
            _waiting.Add(script);
        }
    }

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
            System.Diagnostics.Debug.WriteLine($"calendario: {problem.Message}");
        }
    }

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

    private static string Js(object? value) => JsonSerializer.Serialize(value);

    private void PushTheme() => Call($"dc.theme({Js(MapWeb.ThemeCss(ThemeManager.Effective))}, {Js(ThemeManager.Effective == "dark")})");

    private void PushHosts()
    {
        if (_ready && !_ws.IsLocked)
        {
            Call($"dc.hosts({Js(MapFeed.Hosts(_ws.Session, _ws.Groups))})");
        }
    }

    private void PushDevices()
    {
        if (_ready && !_ws.IsLocked)
        {
            Call($"dc.devices({Js(NetworkMap.DeviceList(_ws.Book.Map))})");
        }
    }

    private void PushData()
    {
        if (_ready && !_ws.IsLocked)
        {
            Call($"dc.data({_ws.Calendar.Json()})");
            Call($"dc.sheets({Js(_ws.InterventionSheets())})");
        }
    }

    /// <summary>Il calendario della nota nella pagina (all'apertura, allo sblocco, al blocco).</summary>
    private void Load()
    {
        if (!_ready)
        {
            return;
        }

        if (_ws.IsLocked)
        {
            Call("dc.clear()");
            return;
        }

        string options = Js(new Dictionary<string, object?>
        {
            ["readonly"] = _ws.IsDamaged,
            ["hosts"] = MapFeed.Hosts(_ws.Session, _ws.Groups),
            ["devices"] = NetworkMap.DeviceList(_ws.Book.Map),
            ["sheets"] = _ws.InterventionSheets(),
            ["view"] = DuckNote.Notes.Calendar.CalendarPrefs.View(_ws.Settings),
            ["holidays"] = DuckNote.Notes.Calendar.CalendarPrefs.Holidays(_ws.Settings, L.System)
        });

        Call($"dc.load({_ws.Calendar.Json()}, {options})");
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
                // la pagina sa se si vede: la cascata dell'apertura aspetta che si veda
                Call("dc.hidden()");
                Load();

                if (_front)
                {
                    Enter();
                }

                foreach (string script in _waiting)
                {
                    Call(script);
                }

                _waiting.Clear();
                break;

            case "op" when message["op"] is JsonObject change:
                if (!_ws.ChangeCalendar(change))
                {
                    PushData();
                }

                break;

            case "painted":
                _web.Unveil();
                break;

            case "activity":
                _ws.Activity();
                break;

            case "key" when message["key"]?.GetValue<string>() is { } key:
                WindowKey?.Invoke(key);
                break;

            case "reveal" when message["host"]?.GetValue<string>() is { Length: > 0 } host:
                HostWanted?.Invoke(host);
                break;

            case "node":
                string node = message["node"]?.GetValue<string>() ?? string.Empty;
                string address = message["host"]?.GetValue<string>() ?? string.Empty;

                if (node.Length > 0 || address.Length > 0)
                {
                    DeviceWanted?.Invoke(node.Length > 0 ? node : address);
                }

                break;

            case "intervention" when message["id"]?.GetValue<string>() is { Length: > 0 } item:
                InterventionWanted?.Invoke(item);
                break;

            case "row" when message["id"]?.GetValue<string>() is { Length: > 0 } task:
                RowWanted?.Invoke(task);
                break;

            case "prefs":
                if (DuckNote.Notes.Calendar.CalendarPrefs.Apply(_ws.Settings, message))
                {
                    _ws.Settings.Save();
                }

                break;

            case "import" when message["format"]?.GetValue<string>() == "ics":
                _ = ImportCalendar();
                break;

            case "export" when message["format"]?.GetValue<string>() == "ics":
                ExportCalendar(message["details"] is JsonValue details && details.GetValue<bool>());
                break;
        }
    }

    /// <summary>
    /// Un file .ics di un altro calendario: si legge qui e si manda alla pagina, che dice cosa sta
    /// per entrare e chiede. Quello che c'e' gia' non raddoppia.
    /// </summary>
    private async Task ImportCalendar()
    {
        if (_ws.IsLocked || _ws.IsDamaged)
        {
            return;
        }

        Microsoft.Win32.OpenFileDialog pick = new() { Title = L.T("Importa un calendario"), Filter = "iCalendar|*.ics;*.ical" };

        if (pick.ShowDialog(Window.GetWindow(this)) != true)
        {
            return;
        }

        string name = Path.GetFileName(pick.FileName);

        try
        {
            DuckNote.Notes.Calendar.IcsReading? read = await Task.Run(() => DuckNote.Notes.Calendar.AgendaIcsReader.Open(pick.FileName));

            if (read is null)
            {
                Toast.Error(L.T("Importazione non riuscita"), L.F($"«{name}» non è un calendario .ics."));
            }
            else if (!_ws.IsLocked)
            {
                Call($"dc.imported({read.Json(name)})");
            }
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
            Toast.Error(L.T("Importazione non riuscita"), problem.Message);
        }
    }

    /// <summary>
    /// Il calendario in un file .ics per un altro calendario. Riservato (di serie): date, ore,
    /// ripetizioni e promemoria, con il tipo al posto del titolo; con i dettagli anche titoli e appunti.
    /// </summary>
    private void ExportCalendar(bool details)
    {
        if (_ws.IsLocked || _ws.IsDamaged)
        {
            return;
        }

        string text = DuckNote.Notes.Calendar.AgendaIcs.Write(_ws.Calendar, details, DateTime.UtcNow);
        Microsoft.Win32.SaveFileDialog pick = new()
        {
            Title = ExportNotice.Title(L.T("Esporta il calendario"), DuckNote.App.Vault.VaultSession.Exists),
            Filter = "iCalendar|*.ics",
            FileName = details ? L.T("Calendario DuckNote") : L.T("Calendario DuckNote (riservato)"),
            DefaultExt = ".ics"
        };

        if (pick.ShowDialog(Window.GetWindow(this)) != true)
        {
            return;
        }

        try
        {
            File.WriteAllText(pick.FileName, text, new UTF8Encoding(false));
            Toast.Success(L.T("Calendario esportato"), ExportNotice.Done(Path.GetFileName(pick.FileName), DuckNote.App.Vault.VaultSession.Exists));
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
            Toast.Error(L.T("Esportazione non riuscita"), problem.Message);
        }
    }
}
