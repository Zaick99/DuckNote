using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using DuckNote.App.Scanning;
using DuckNote.App.Storage;
using DuckNote.Desktop.Theme;
using DuckNote.Notes.Settings;

namespace DuckNote.Desktop;

public sealed class App : Application
{
    private OnlyOne? _single;
    private Workspace? _ws;

    private AppSettings? _settings;

    /// <summary>
    /// Prima di tutto il resto: la copia vecchia (dopo un cambio di lingua o di spazio) esce e
    /// lascia le sue impostazioni, e la lingua si sceglie prima che lo XAML legga i suoi testi.
    /// </summary>
    public override void Initialize()
    {
        Relaunch.WaitForPrevious(Environment.GetCommandLineArgs());
        _settings = AppSettings.Load();
        L.Use(_settings.Language);
        L.UseCulture();
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // i risultati delle scansioni si consegnano sul thread della finestra
            UiThread.Use(() => Dispatcher.UIThread.CheckAccess(), work => Dispatcher.UIThread.InvokeAsync(work).GetTask());

            Dispatcher.UIThread.UnhandledException += OnUiException;
            TaskScheduler.UnobservedTaskException += (_, a) => a.SetObserved();

            AppSettings settings = _settings ?? AppSettings.Load();
            Palette.Initialize(settings.ThemePreference);
            // il tocco dei pulsanti del kit Duck, come Fx.RegisterPress nella versione WPF
            Ui.Press.Register();
            Ui.Motion.RegisterMenus();

            _single = OnlyOne.Claim();

            if (_single is null)
            {
                desktop.MainWindow = Views.Message.Window(
                    L.T("DuckNote è già aperto"),
                    L.T("Una copia sola per volta: due copie scriverebbero la stessa cassaforte, e chiudere a chiave l'una lascerebbe aperta l'altra."),
                    () => desktop.Shutdown());
                base.OnFrameworkInitializationCompleted();
                return;
            }

            _ws = new Workspace(settings);
            MainWindow window = new(_ws);
            Ui.WindowMemory.Attach(window, settings);

            desktop.MainWindow = window;
            desktop.Exit += (_, _) =>
            {
                _ws.Shutdown();
                _single.Dispose();
                // una versione nuova pronta e non ancora installata: adesso, a nota salvata
                Updates.AppUpdates.Session.InstallOnExit();
                Relaunch.OnExit();
            };
        }

        base.OnFrameworkInitializationCompleted();
    }

    private bool _reporting;
    private string? _reported;
    private DateTime _reportedAt;

    /// <summary>
    /// Un errore non previsto non chiude DuckNote: si salva la nota e si dice cos'e' successo, come
    /// nella versione Windows. Uno per volta, e quello appena letto non si ripete per un minuto.
    /// </summary>
    private async void OnUiException(object? sender, DispatcherUnhandledExceptionEventArgs e)
    {
        // senza una finestra non c'e' a chi dirlo: meglio chiudersi che restare accesi e invisibili
        if (ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime { MainWindow: { IsVisible: true } window })
        {
            return;
        }

        e.Handled = true;
        Exception ex = e.Exception.GetBaseException();
        string kind = $"{ex.GetType().Name}|{ex.Message}";

        if (_reporting || (kind == _reported && DateTime.UtcNow - _reportedAt < TimeSpan.FromMinutes(1)))
        {
            return;
        }

        _reporting = true;
        _reported = kind;

        try
        {
            bool saved = false;

            try
            {
                saved = _ws?.SaveNote(force: true) ?? false;
            }
            catch (Exception)
            {
                saved = false;
            }

            string where = (ex.StackTrace ?? string.Empty).Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Contains("DuckNote.", StringComparison.Ordinal)) ?? string.Empty;
            string body = $"{ex.Message}\n\n{ex.GetType().Name}{(where.Length > 0 ? "\n" + where : string.Empty)}\n\n" +
                          (saved ? L.T("La nota è stata salvata.") : L.T("La nota potrebbe non essere stata salvata: prima di riaprire, tieni da parte la copia .bak."));

            await Views.Message.Tell(window, L.T("Errore inatteso"), body);
        }
        catch (Exception problem)
        {
            System.Diagnostics.Trace.WriteLine($"errore: {problem.Message}");
        }
        finally
        {
            _reporting = false;
            _reportedAt = DateTime.UtcNow;
        }
    }
}
