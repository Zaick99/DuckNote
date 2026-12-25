using System.Diagnostics;
using System.Globalization;
using System.Security;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using DuckNote.App.Theme;
using DuckNote.App.Ui;
using DuckNote.App.Vault;
using DuckNote.Core.Crypto;

namespace DuckNote.App.Views;

/// <summary>
/// La schermata di sblocco. Mentre la chiave si forgia gira un indicatore di caricamento. Una
/// password sbagliata si vede e si legge: la schermata trema, quello che si era scritto si
/// cancella da solo e la riga che lo dice resta li'.
/// </summary>
public partial class LockScreen : UserControl
{
    private Workspace? _ws;
    private bool _working;

    public LockScreen() => InitializeComponent();

    /// <summary>La cassaforte si e' aperta: la finestra puo' scoprirsi.</summary>
    public event Action? Opened;

    public void Attach(Workspace ws) => _ws = ws;

    /// <summary>Gli angoli della finestra (arrotondati, dritti se massimizzata o col vetro di Win10).</summary>
    public CornerRadius Corners
    {
        set => Back.CornerRadius = value;
    }

    public void Present()
    {
        Visibility = Visibility.Visible;
        _working = false;
        Form.Visibility = Visibility.Visible;
        Form.IsEnabled = true;
        Work.Visibility = Visibility.Collapsed;
        Message.Visibility = Visibility.Collapsed;
        Loading.Visibility = Visibility.Collapsed;
        PwdLabel.SetResourceReference(TextBlock.ForegroundProperty, "LabelTertiary");
        Pwd.Clear();
        Reveal(false);
        string notice = _ws?.LockNotice ?? string.Empty;
        Notice.Text = notice;
        Notice.Visibility = notice.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        Notice.SetResourceReference(TextBlock.ForegroundProperty, _ws is { LockWarns: true } ? "Orange" : "LabelTertiary");

        BeginAnimation(OpacityProperty, Motion.Slide(0, 1, 240, Motion.Ease()));
        Fx.Entrance(Stage);
        Dispatcher.BeginInvoke(() => Pwd.Focus(), DispatcherPriority.Input);
    }

    private void OnEye(object sender, RoutedEventArgs e) => Reveal(Plain.Visibility != Visibility.Visible, focus: true);

    /// <summary>La password coi puntini, o in chiaro per rileggerla. Bloccando e aprendo torna coi puntini.</summary>
    private void Reveal(bool on, bool focus = false)
    {
        Plain.Text = on ? Pwd.Password : string.Empty;
        Plain.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        Pwd.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        EyeIcon.Text = on ? "\uED1A" : "\uE7B3";
        string words = on ? L.T("Nascondi la password") : L.T("Mostra la password");
        Eye.ToolTip = words;
        System.Windows.Automation.AutomationProperties.SetName(Eye, words);

        if (focus)
        {
            Control box = on ? Plain : Pwd;
            box.Focus();
            Plain.CaretIndex = Plain.Text.Length;
        }
    }

    private void OnTypedPlain(object sender, TextChangedEventArgs e)
    {
        if (Plain.Visibility == Visibility.Visible && Pwd.Password != Plain.Text)
        {
            Pwd.Password = Plain.Text;
        }
    }

    private void OnTyped(object sender, RoutedEventArgs e)
    {
        if (Plain.Visibility == Visibility.Visible && Plain.Text != Pwd.Password)
        {
            Plain.Text = Pwd.Password;
        }
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            OnOpen(sender, e);
        }
    }

    private async void OnOpen(object sender, RoutedEventArgs e)
    {
        if (_working || _ws is null)
        {
            return;
        }

        using SecureString password = Pwd.SecurePassword;

        if (password.Length == 0)
        {
            Fail(L.T("Serve la password."));
            return;
        }

        if (VaultSession.Header() is not { } header)
        {
            Fail(L.T("store.bin non è una cassaforte che questa versione sa leggere: potrebbe essere troncato o di una versione più nuova di DuckNote. Non è stato scritto né cancellato niente; accanto c'è la copia store.bin.bak."));
            return;
        }

        _working = true;
        Spin(true);

        string cost = Passwords.Cost(header.Kdf);
        Stopwatch clock = Stopwatch.StartNew();
        DispatcherTimer tick = new() { Interval = TimeSpan.FromMilliseconds(90) };
        tick.Tick += (_, _) => Work.Text = L.F(CultureInfo.CurrentCulture,
            $"Apertura della cassaforte, {clock.Elapsed.TotalSeconds:N1} s.\n{cost}.");
        tick.Start();

        try
        {
            byte[] key = await VaultSession.DeriveAsync(password, header.Salt, header.Kdf);
            UnlockResult result;

            try
            {
                result = _ws.Unlock(key);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(key);
            }

            if (result == UnlockResult.Damaged)
            {
                tick.Stop();
                await OfferBackup(password);
                return;
            }

            if (result != UnlockResult.WrongPassword)
            {
                // il formato 2 passa al 3 dopo lo sblocco, con calma: la nota si apre subito
                if (_ws.Vault.NeedsUpgrade)
                {
                    _ = _ws.UpgradeVaultAsync(PasswordBytes.FromSecureString(password), PasswordBytes.FromSecureString(password));
                }

                Welcome();
                return;
            }

            Spin(false);
            Deny();
        }
        catch (OutOfMemoryException)
        {
            Spin(false);
            Fail(L.F(CultureInfo.CurrentCulture,
                $"Memoria insufficiente: per aprire la cassaforte servono circa {header.Kdf.MemoryKib / 1024} MiB liberi. Chiudi qualche programma e riprova."));
        }
        catch (Exception problem) when (problem is CryptographicException or System.IO.IOException)
        {
            Spin(false);
            Fail(L.T("Apertura non riuscita: ") + problem.Message);
        }
        finally
        {
            tick.Stop();
            _working = false;
        }
    }

    /// <summary>
    /// La password e' giusta ma il contenuto non supera il controllo di integrita': si propone la
    /// copia di sicurezza (store.bin.bak). Il contenitore danneggiato non si cancella mai.
    /// </summary>
    private async Task OfferBackup(SecureString password)
    {
        Spin(false);

        if (_ws is null || VaultSession.BackupHeader() is not { } header)
        {
            Fail(L.T("La password è giusta, ma il contenuto della cassaforte è danneggiato e non c'è una copia di sicurezza da cui ripristinarlo. Non è stato scritto né cancellato niente: conserva una copia della cartella dei dati."));
            return;
        }

        if (!Dialogs.DuckDialog.Confirm(Window.GetWindow(this), L.T("Contenuto danneggiato"),
                L.T("La password è giusta, ma il contenuto della cassaforte non supera il controllo di integrità. C'è una copia di sicurezza (store.bin.bak), la versione di prima dell'ultimo salvataggio: vuoi ripristinarla? Il contenitore danneggiato non si cancella, resta accanto come store.bin.danneggiato."),
                L.T("Ripristina la copia")))
        {
            Fail(L.T("Non è stato scritto né cancellato niente. Puoi riprovare quando vuoi."));
            return;
        }

        Spin(true);
        Work.Text = L.T("Apertura della copia di sicurezza...");

        try
        {
            byte[] key = await VaultSession.DeriveAsync(password, header.Salt, header.Kdf);

            if (!_ws.RestoreBackup(key))
            {
                Spin(false);
                Fail(L.T("Anche la copia di sicurezza non si apre (danneggiata, o di un'altra password). Non è stato scritto né cancellato niente."));
                return;
            }

            if (_ws.Vault.NeedsUpgrade)
            {
                _ = _ws.UpgradeVaultAsync(PasswordBytes.FromSecureString(password), PasswordBytes.FromSecureString(password));
            }

            Welcome();
        }
        catch (Exception problem) when (problem is System.IO.IOException or UnauthorizedAccessException or CryptographicException or OutOfMemoryException)
        {
            Spin(false);
            Fail(L.T("Ripristino non riuscito: ") + problem.Message + L.T(" Il contenitore danneggiato resta com'era."));
        }
    }

    private void Spin(bool on)
    {
        Reveal(false);
        Form.IsEnabled = !on;
        Message.Visibility = Visibility.Collapsed;
        Fx.Appear(Work, on);
        Form.Visibility = on ? Visibility.Hidden : Visibility.Visible;
        Fx.Appear(Loading, on, 0, 240);
    }

    private void Deny()
    {
        Fx.Shake(Stage);
        PwdLabel.SetResourceReference(TextBlock.ForegroundProperty, "Red");

        // detto in chiaro, e resta: chi in quel momento guardava altrove lo legge dopo
        Message.Text = L.T("Password sbagliata: riprova.") + "\n" + (Keyboard.IsKeyToggled(Key.CapsLock)
            ? L.T("Il Bloc Maiusc è acceso.")
            : L.T("Se sei sicuro delle parole, guarda il Bloc Maiusc e la lingua della tastiera."));
        Fx.Appear(Message);

        // quel che si era scritto si cancella da se', un carattere alla volta
        DispatcherTimer backspace = new() { Interval = TimeSpan.FromMilliseconds(32) };
        backspace.Tick += (_, _) =>
        {
            string typed = Pwd.Password;

            if (typed.Length == 0)
            {
                backspace.Stop();
                Pwd.Focus();
                return;
            }

            Pwd.Password = typed[..^1];
        };
        backspace.Start();

        DispatcherTimer calm = new() { Interval = TimeSpan.FromMilliseconds(900) };
        calm.Tick += (_, _) =>
        {
            calm.Stop();
            PwdLabel.SetResourceReference(TextBlock.ForegroundProperty, "LabelTertiary");
        };
        calm.Start();
    }

    private void Fail(string message)
    {
        Message.Text = message;
        Fx.Appear(Message);
        Fx.Shake(Stage);
        Reveal(false);
        Pwd.Clear();
        Pwd.Focus();
    }

    /// <summary>Aperta: il caricamento si ferma e la schermata svanisce.</summary>
    private void Welcome()
    {
        Work.Text = L.T("Apertura della nota...");

        DoubleAnimation fade = Motion.Slide(1, 0, 260, Motion.Ease(mode: EasingMode.EaseIn));
        fade.Completed += (_, _) =>
        {
            Visibility = Visibility.Collapsed;
            Loading.Visibility = Visibility.Collapsed;
            BeginAnimation(OpacityProperty, null);
            Opacity = 1;
        };
        BeginAnimation(OpacityProperty, fade);
        Opened?.Invoke();
    }
}
