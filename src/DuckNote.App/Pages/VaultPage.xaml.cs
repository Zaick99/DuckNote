using System.Diagnostics;
using System.Globalization;
using System.Security;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using DuckNote.App.Dialogs;
using DuckNote.App.Ui;
using DuckNote.App.Vault;
using DuckNote.Core.Crypto;
using DuckNote.Notes.Status;

namespace DuckNote.App.Pages;

/// <summary>
/// La cassaforte. In chiaro e' una scelta a due voci ben visibili («Scrivi in chiaro», «Proteggi
/// con password») e poi due passi, password e conferma: prima di «Attiva cifratura» si dice che
/// la password non si recupera. Cifrata e aperta mostra separati lo stato sul disco (formato,
/// derivazione) e quello in memoria, il blocco automatico, «Blocca ora», le copie e i limiti.
/// </summary>
public partial class VaultPage : UserControl, IDuckPage
{
    private readonly Workspace _ws;
    private readonly Wizard _wizard;
    private bool _forging;

    public VaultPage(Workspace ws)
    {
        _ws = ws;
        InitializeComponent();
        PasswordEye.Give(Pwd, Pwd2);

        _wizard = new Wizard(Stepper,
        [
            new WizardStep(L.T("Scelta"), StepChoice),
            new WizardStep("Password", StepPassword),
            new WizardStep(L.T("Conferma"), StepConfirm)
        ]);
        _wizard.Changed += OnStep;
        _wizard.CanLeave = CanLeave;

        SumCost.Text = Passwords.Cost(KdfParameters.Default);

        ws.VaultChanged += () => Dispatcher.BeginInvoke(ShowState);
        ws.Saved += () => Dispatcher.BeginInvoke(ShowSave);
        ws.Unsaved += () => Dispatcher.BeginInvoke(ShowSave);
        ShowState();
        _wizard.Go(0, animate: false);
    }

    /// <summary>Come sta la cassaforte, in una riga: le Impostazioni la mostrano sotto il titolo.</summary>
    public string Summary => HeadSub.Text;

    public event Action? SummaryChanged;

    /// <summary>Ospitata dalle Impostazioni: niente intestazione propria, niente margini.</summary>
    public bool Embedded
    {
        set
        {
            Head.Visibility = value ? Visibility.Collapsed : Visibility.Visible;
            Root.Margin = value ? new Thickness(0) : new Thickness(20, 2, 20, 16);

            // la colonna e' quella delle altre sezioni: qui niente margini propri ai lati
            Root.ColumnDefinitions[0].Width = Root.ColumnDefinitions[2].Width = new GridLength(value ? 0 : 1, value ? GridUnitType.Pixel : GridUnitType.Star);
        }
    }

    public void OnShown()
    {
        ShowState();

        if (!_ws.Vault.IsOpen)
        {
            Control first = _wizard.Index switch
            {
                1 => Pwd,
                2 => Understood,
                _ => BtnProtect
            };
            Dispatcher.BeginInvoke(() => first.Focus(), DispatcherPriority.Input);
        }
    }

    /// <summary>Il primo avvio: la scelta si propone da sola.</summary>
    public void Offer()
    {
        ShowState();
        _wizard.Go(0, animate: false);
        Dispatcher.BeginInvoke(() => BtnProtect.Focus(), DispatcherPriority.Input);
    }

    /// <summary>Lo stato mostrato l'ultima volta: quando cambia (cifratura attivata o tolta) i pannelli si danno il cambio animati.</summary>
    private bool? _shownOn;

    private void ShowState()
    {
        bool on = _ws.Vault.IsOpen;
        bool changed = _shownOn is { } before && before != on && IsLoaded;
        _shownOn = on;

        if (changed)
        {
            // stessa cella: quello di prima scivola via, quello nuovo arriva
            Fx.Carousel(on ? PanelOff : PanelOn, on ? PanelOn : PanelOff, forward: on);
        }
        else
        {
            Fx.Reset(on ? PanelOn : PanelOff);
            PanelOn.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            PanelOff.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        }
        HeadSub.Text = on
            ? L.T("Cifrata e aperta: sul disco è cifrata, qui si legge finché non la blocchi.")
            : L.T("In chiaro: la nota si legge dalla cartella dei dati. Una password la protegge.");
        SummaryChanged?.Invoke();
        LockMinutes.Text = _ws.Settings.AutoLockMinutes.ToString(CultureInfo.CurrentCulture);

        if (on)
        {
            KdfParameters kdf = _ws.Vault.Kdf ?? KdfParameters.Default;
            DiskText.Text = L.F($"store.bin, formato {(kdf.Algorithm == KdfAlgorithm.LegacyDuck ? 2 : 3)}. {Passwords.Cost(kdf)}.");
            LegacyPanel.Visibility = System.IO.File.Exists(VaultSession.LegacyCopy) ? Visibility.Visible : Visibility.Collapsed;
            ShowSave();
        }
    }

    /// <summary>La riga «Ultimo salvataggio»: le stesse parole dell'indicatore in alto.</summary>
    private void ShowSave()
    {
        SaveStatus status = SaveStatus.Of(_ws.HasUnsaved || _ws.IsWriting, _ws.LastSaved, _ws.SaveProblem, _ws.Settings.AutosaveEnabled);
        SaveText.Text = status.Tone == SaveTone.Failed ? L.F($"Non riuscito. {status.Detail}") : $"{status.Text}. {status.Detail}";
    }

    // ------------------------------------------------------------------ procedura

    private void OnStep(int index)
    {
        // nella scelta i due pulsanti sono le voci: niente Avanti sotto
        Fx.Appear(NavBar, index > 0, 8, 240);
        BtnBack.Visibility = index == 0 ? Visibility.Hidden : Visibility.Visible;
        TxtNext.Text = _wizard.IsLast ? L.T("Attiva cifratura") : L.T("Avanti");
        NextIcon.Text = _wizard.IsLast ? "" : "";
        Forging.Visibility = Visibility.Collapsed;
        PwdProblem.Visibility = Visibility.Collapsed;

        if (index == 1)
        {
            Dispatcher.BeginInvoke(() => Pwd.Focus(), DispatcherPriority.Input);
        }
        else if (index == 2)
        {
            Dispatcher.BeginInvoke(() => Understood.Focus(), DispatcherPriority.Input);
        }
    }

    private bool CanLeave(int index)
    {
        if (index != 1)
        {
            return true;
        }

        using SecureString first = Pwd.SecurePassword;
        using SecureString second = Pwd2.SecurePassword;

        if (first.Length < Passwords.Shortest)
        {
            Problem(L.T("Almeno otto caratteri: sotto questa soglia la chiave non protegge nulla."), Pwd);
            return false;
        }

        if (!Passwords.Same(first, second))
        {
            Problem(L.T("Le due password non coincidono."), Pwd2);
            Pwd2.Clear();
            return false;
        }

        return true;
    }

    private void Problem(string message, Control field)
    {
        PwdProblemText.Text = message;
        PwdProblem.Visibility = Visibility.Visible;
        Fx.Arrive(PwdProblem);
        Fx.Shake(field);
        field.Focus();
    }

    private void OnPwdChanged(object sender, RoutedEventArgs e)
    {
        if (Strength is null)
        {
            return;
        }

        using SecureString typed = Pwd.SecurePassword;
        Strength.Show(typed);
        PwdProblem.Visibility = Visibility.Collapsed;
    }

    private void OnPwdKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            OnNext(sender, e);
        }
    }

    private void OnBack(object sender, RoutedEventArgs e)
    {
        if (!_forging)
        {
            _wizard.Back();
        }
    }

    private void OnProtect(object sender, RoutedEventArgs e) => _wizard.Go(1);

    /// <summary>«Scrivi in chiaro»: niente cifratura, si torna al foglio col cursore nel testo.</summary>
    private void OnPlain(object sender, RoutedEventArgs e)
    {
        _ws.Settings.SecurityPrompted = true;
        _ws.Settings.Save();
        _ws.Say(L.T("La nota resta in chiaro. Puoi proteggerla quando vuoi, da Impostazioni › Cassaforte."));
        BackToSheet();
    }

    private void BackToSheet()
    {
        if (Window.GetWindow(this) is MainWindow shell)
        {
            shell.Navigate("notes");
        }
    }

    private async void OnNext(object sender, RoutedEventArgs e)
    {
        if (_forging)
        {
            return;
        }

        if (!_wizard.IsLast)
        {
            _wizard.Next();
            return;
        }

        if (Understood.IsChecked != true)
        {
            Fx.Shake(Understood);
            Understood.Focus();
            return;
        }

        await Forge();
    }

    /// <summary>Ricava la chiave fuori dal thread della finestra e crea la cassaforte con la nota dentro.</summary>
    private async Task Forge()
    {
        _forging = true;
        BtnNext.IsEnabled = false;
        BtnBack.IsEnabled = false;
        Forging.Visibility = Visibility.Visible;
        Fx.Arrive(Forging);

        byte[] salt = VaultSession.FreshSalt();
        Stopwatch clock = Stopwatch.StartNew();
        DispatcherTimer tick = new() { Interval = TimeSpan.FromMilliseconds(100) };
        tick.Tick += (_, _) => ForgingText.Text = L.F(CultureInfo.CurrentCulture,
            $"Attivazione: la chiave si ricava dalla password, {clock.Elapsed.TotalSeconds:N1} s. {Passwords.Cost(KdfParameters.Default)}.");
        tick.Start();

        try
        {
            byte[] key;

            using (SecureString password = Pwd.SecurePassword)
            {
                key = await VaultSession.DeriveAsync(password, salt, KdfParameters.Default);
            }

            try
            {
                _ws.Encrypt(key, KdfParameters.Default, salt);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(key);
            }

            Pwd.Clear();
            Pwd2.Clear();
            Understood.IsChecked = false;
            _wizard.Go(0, animate: false);
            ShowState();

            // attivata: si torna al foglio, col cursore dov'era
            Toast.Success(L.T("Cifratura attiva"), L.T("La nota è cifrata e aperta: i file in chiaro sono stati coperti e rimossi. Per chiuderla, Blocca ora (Ctrl+L)."));
            BackToSheet();
        }
        catch (Exception problem) when (problem is CryptographicException or System.IO.IOException or UnauthorizedAccessException or OutOfMemoryException)
        {
            // l'indicatore si ferma prima del messaggio: dietro a un errore non deve sembrare
            // che il lavoro continui
            tick.Stop();
            Forging.Visibility = Visibility.Collapsed;
            DuckDialog.Error(Window.GetWindow(this), L.T("Cifratura non attivata"),
                L.T("La nota resta com'era, in chiaro. Dettaglio: ") + problem.Message);
        }
        finally
        {
            tick.Stop();
            _forging = false;
            BtnNext.IsEnabled = true;
            BtnBack.IsEnabled = true;
            Forging.Visibility = Visibility.Collapsed;
        }
    }

    // ------------------------------------------------------------------ cifrata e aperta

    private void OnLockNow(object sender, RoutedEventArgs e) => _ws.Lock(L.T("a mano"));

    private void OnChangePassword(object sender, RoutedEventArgs e)
    {
        if (Views.PasswordDialog.Ask(Window.GetWindow(this)) is not { } forged)
        {
            return;
        }

        try
        {
            _ws.ChangePassword(forged.Key, forged.Kdf, forged.Salt);
            Toast.Success(L.T("Password cambiata"), L.T("La cassaforte e la sua copia di sicurezza si aprono solo con la nuova password."));
        }
        catch (Exception problem) when (problem is CryptographicException or System.IO.IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Toast.Error(L.T("Password non cambiata"), L.T("La cassaforte si apre ancora con quella di prima. Dettaglio: ") + problem.Message);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(forged.Key);
        }
    }

    private void OnForgetLegacy(object sender, RoutedEventArgs e)
    {
        if (!DuckDialog.Confirm(Window.GetWindow(this), L.T("Eliminare la copia del formato precedente?"),
                L.T("store.bin.v2 serve solo per tornare a DuckNote 0.0.26 o precedenti. Viene coperta e cancellata; la cassaforte di adesso non cambia."), L.T("Elimina la copia")))
        {
            return;
        }

        try
        {
            VaultSession.ForgetLegacyCopy();
            Toast.Success(L.T("Copia eliminata"), L.T("Resta solo la cassaforte nel formato 3."));
        }
        catch (Exception problem) when (problem is System.IO.IOException or UnauthorizedAccessException)
        {
            Toast.Error(L.T("Copia non eliminata"), problem.Message);
        }

        ShowState();
    }

    private void OnDecrypt(object sender, RoutedEventArgs e)
    {
        if (!DuckDialog.Confirm(Window.GetWindow(this), L.T("Togliere la cifratura?"),
                L.T("La nota torna in chiaro su disco e il contenitore viene coperto e rimosso."), L.T("Togli la cifratura"), danger: true))
        {
            return;
        }

        if (_ws.Decrypt())
        {
            Toast.Warning(L.T("Cifratura tolta"), L.T("La nota è di nuovo in chiaro su disco."));
            ShowState();
            _wizard.Go(0, animate: false);
            return;
        }

        Toast.Error(L.T("Non riuscito"), L.T("Il contenitore resta com'era: la nota è al sicuro."));
    }

    private void OnLockMinutes(object sender, RoutedEventArgs e)
    {
        int minutes = int.TryParse(LockMinutes.Text, NumberStyles.Integer, CultureInfo.CurrentCulture, out int typed)
            ? Math.Clamp(typed, 0, 1440)
            : _ws.Settings.AutoLockMinutes;

        LockMinutes.Text = minutes.ToString(CultureInfo.CurrentCulture);

        if (minutes != _ws.Settings.AutoLockMinutes)
        {
            _ws.Settings.AutoLockMinutes = minutes;
            _ws.Settings.Save();
            _ws.StartTimers();
            _ws.Say(minutes == 0 ? L.T("Blocco automatico spento.") : L.F($"Blocco automatico dopo {minutes} minuti fermi."));
        }
    }
}
