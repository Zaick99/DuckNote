using System.Diagnostics;
using System.Globalization;
using System.Security;
using System.Security.Cryptography;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using DuckNote.App.Vault;
using DuckNote.Core.Crypto;
using DuckNote.Desktop.Ui;

namespace DuckNote.Desktop.Views;

/// <summary>
/// La schermata di sblocco: copre tutta la finestra con un colore solo. Mentre la chiave si
/// forgia (Argon2id, qualche secondo) gira un indicatore; una password sbagliata si vede, non si
/// legge: la scheda trema, l'etichetta diventa rossa e quello che si era scritto si cancella.
/// </summary>
public sealed class LockScreen : UserControl
{
    private readonly TextBox _password = new() { PasswordChar = '●', PlaceholderText = "Password", Width = 280, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly TextBlock _label = new() { Text = "PASSWORD", FontSize = 11, FontWeight = FontWeight.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 18, 0, 6) };
    private readonly TextBlock _message = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap, MaxWidth = 340, TextAlignment = TextAlignment.Center, IsVisible = false, Margin = new Thickness(0, 10, 0, 0) };
    private readonly TextBlock _work = new() { FontSize = 12, TextAlignment = TextAlignment.Center, IsVisible = false, Margin = new Thickness(0, 12, 0, 0) };
    // perche' e' bloccata e che cosa aspetta (una modifica in una copia di recupero)
    private readonly TextBlock _notice = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap, MaxWidth = 360, TextAlignment = TextAlignment.Center, IsVisible = false, Margin = new Thickness(0, 8, 0, 0) };
    private readonly Button _open = new() { Content = "Apri", Width = 120, Margin = new Thickness(0, 14, 0, 0), HorizontalAlignment = HorizontalAlignment.Center };
    private readonly StackPanel _stage = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    // un caricamento classico: la barra che scorre mentre la chiave si forgia
    private readonly WaitRing _spinner = new() { Width = 40, Height = 40, Thickness = 4, IsVisible = false, Margin = new Thickness(0, 18, 0, 0), HorizontalAlignment = HorizontalAlignment.Center };

    private Workspace? _ws;
    private bool _working;

    public LockScreen()
    {
        Border back = new();
        back.Bind(Border.BackgroundProperty, back.GetResourceObservable("BgWindow"));

        Image art = new() { Width = 118, Height = 118, Margin = new Thickness(0, 0, 0, 14) };

        try
        {
            art.Source = new Bitmap(AssetLoader.Open(new Uri("avares://DuckNote/Assets/art/lock.png")));
        }
        catch (Exception problem) when (problem is IOException or FileNotFoundException)
        {
            art.IsVisible = false;
        }

        TextBlock title = Dialog.Tinted(new TextBlock { Text = "La nota è bloccata", FontSize = 20, FontWeight = FontWeight.Bold, HorizontalAlignment = HorizontalAlignment.Center }, "Label");
        TextBlock sub = Dialog.Tinted(new TextBlock { Text = "È cifrata sul disco: serve la password per aprirla.", FontSize = 12.5, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 0) }, "LabelSecondary");
        Avalonia.Automation.AutomationProperties.SetName(_password, "Password della cassaforte");
        Avalonia.Automation.AutomationProperties.SetLiveSetting(_message, Avalonia.Automation.AutomationLiveSetting.Assertive);
        Dialog.Tinted(_label, "LabelTertiary");
        Dialog.Tinted(_message, "Red");
        Dialog.Tinted(_work, "LabelSecondary");
        _open.Theme = Dialog.Theme("Primary");

        _stage.Children.AddRange([art, title, sub, _notice, _label, _password, _open, _spinner, _work, _message]);
        _stage.RenderTransform = new TranslateTransform();

        Content = new Panel { Children = { back, _stage } };

        _password.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                OnOpen();
                e.Handled = true;
            }
        };
        _open.Click += (_, _) => OnOpen();
    }

    /// <summary>La cassaforte si e' aperta: la finestra puo' scoprirsi.</summary>
    public event Action? Opened;

    public void Attach(Workspace ws) => _ws = ws;

    public void Present()
    {
        IsVisible = true;
        _working = false;
        _password.IsEnabled = true;
        _open.IsEnabled = true;
        _work.IsVisible = false;
        _message.IsVisible = false;
        Spin(false);
        Dialog.Tinted(_label, "LabelTertiary");
        _password.Text = string.Empty;
        string notice = _ws?.LockNotice ?? string.Empty;
        _notice.Text = notice;
        _notice.IsVisible = notice.Length > 0;
        Dialog.Tinted(_notice, notice.Contains("copia di recupero", StringComparison.Ordinal) ? "Orange" : "LabelTertiary");
        Motion.Tween((this, "fade"), 0, 1, 260, t => Opacity = t);
        Dispatcher.UIThread.Post(() => _password.Focus(), DispatcherPriority.Input);
    }

    private async void OnOpen()
    {
        if (_working || _ws is null)
        {
            return;
        }

        string typed = _password.Text ?? string.Empty;

        if (typed.Length == 0)
        {
            Fail("Serve la password.");
            return;
        }

        if (VaultSession.Header() is not { } header)
        {
            Fail("store.bin non è una cassaforte che questa versione sa leggere: potrebbe essere troncato o di una versione più nuova di DuckNote. Non è stato scritto né cancellato niente; accanto c'è la copia store.bin.bak.");
            return;
        }

        _working = true;
        Spin(true);

        using SecureString password = new();

        foreach (char c in typed)
        {
            password.AppendChar(c);
        }

        password.MakeReadOnly();
        string cost = Passwords.Cost(header.Kdf);
        Stopwatch clock = Stopwatch.StartNew();
        DispatcherTimer tick = new() { Interval = TimeSpan.FromMilliseconds(90) };
        tick.Tick += (_, _) => _work.Text = string.Create(CultureInfo.CurrentCulture, $"Apertura della cassaforte, {clock.Elapsed.TotalSeconds:N1} s.\n{cost}.");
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
            Fail(string.Create(CultureInfo.CurrentCulture,
                $"Memoria insufficiente: per aprire la cassaforte servono circa {header.Kdf.MemoryKib / 1024} MiB liberi. Chiudi qualche programma e riprova."));
        }
        catch (Exception problem) when (problem is CryptographicException or IOException)
        {
            Spin(false);
            Fail("Apertura non riuscita: " + problem.Message);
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
            Fail("La password è giusta, ma il contenuto della cassaforte è danneggiato e non c'è una copia di sicurezza da cui ripristinarlo. Non è stato scritto né cancellato niente: conserva una copia della cartella dei dati.");
            return;
        }

        if (TopLevel.GetTopLevel(this) is not Window owner
            || !await Message.Ask(owner, "Contenuto danneggiato",
                "La password è giusta, ma il contenuto della cassaforte non supera il controllo di integrità. C'è una copia di sicurezza (store.bin.bak), la versione di prima dell'ultimo salvataggio: vuoi ripristinarla? Il contenitore danneggiato non si cancella, resta accanto come store.bin.danneggiato.",
                "Ripristina la copia"))
        {
            Fail("Non è stato scritto né cancellato niente. Puoi riprovare quando vuoi.");
            return;
        }

        Spin(true);
        _work.Text = "Apertura della copia di sicurezza...";

        try
        {
            byte[] key = await VaultSession.DeriveAsync(password, header.Salt, header.Kdf);

            if (!_ws.RestoreBackup(key))
            {
                Spin(false);
                Fail("Anche la copia di sicurezza non si apre (danneggiata, o di un'altra password). Non è stato scritto né cancellato niente.");
                return;
            }

            if (_ws.Vault.NeedsUpgrade)
            {
                _ = _ws.UpgradeVaultAsync(PasswordBytes.FromSecureString(password), PasswordBytes.FromSecureString(password));
            }

            Welcome();
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or CryptographicException or OutOfMemoryException)
        {
            Spin(false);
            Fail("Ripristino non riuscito: " + problem.Message + " Il contenitore danneggiato resta com'era.");
        }
    }

    private void Spin(bool on)
    {
        _password.IsEnabled = !on;
        _open.IsEnabled = !on;
        Motion.Appear(_message, false);
        Motion.Appear(_work, on);
        Motion.Appear(_spinner, on, 0, 240);
    }

    private void Deny()
    {
        Shake();
        Dialog.Tinted(_label, "Red");

        DispatcherTimer backspace = new() { Interval = TimeSpan.FromMilliseconds(32) };
        backspace.Tick += (_, _) =>
        {
            string typed = _password.Text ?? string.Empty;

            if (typed.Length == 0)
            {
                backspace.Stop();
                _password.Focus();
                return;
            }

            _password.Text = typed[..^1];
        };
        backspace.Start();

        DispatcherTimer calm = new() { Interval = TimeSpan.FromMilliseconds(900) };
        calm.Tick += (_, _) =>
        {
            calm.Stop();
            Dialog.Tinted(_label, "LabelTertiary");
        };
        calm.Start();
    }

    private void Fail(string message)
    {
        _message.Text = message;
        Motion.Appear(_message);
        Shake();
        _password.Text = string.Empty;
        _password.Focus();
    }

    private void Shake()
    {
        if (_stage.RenderTransform is not TranslateTransform shift)
        {
            return;
        }

        Motion.Tween((_stage, "shake"), 0, 1, 420, t => shift.X = Math.Sin(t * Math.PI * 6) * 9 * (1 - t), () => shift.X = 0);
    }

    /// <summary>Aperta: la schermata svanisce.</summary>
    private void Welcome()
    {
        _work.Text = "Apertura della nota...";
        Motion.Tween((this, "fade"), Opacity, 0, 260, t => Opacity = t, () =>
        {
            IsVisible = false;
            Opacity = 1;
            Spin(false);
        });
        Opened?.Invoke();
    }
}
