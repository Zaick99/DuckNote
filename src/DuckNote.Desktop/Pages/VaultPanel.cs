using System.Diagnostics;
using System.Globalization;
using System.Security;
using System.Security.Cryptography;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using DuckNote.App.Vault;
using DuckNote.Core.Crypto;
using DuckNote.Core.Vault;
using DuckNote.Desktop.Ui;
using DuckNote.Desktop.Views;
using DuckNote.Notes.Status;

namespace DuckNote.Desktop.Pages;

/// <summary>
/// La cassaforte, scheda delle Impostazioni. Senza cifratura e' una scelta a due voci ben visibili
/// («Scrivi in chiaro», «Proteggi con password») e poi due passi: password e conferma, con la
/// spiegazione che la password non si recupera prima di «Attiva cifratura». Con la cifratura
/// attiva mostra separati lo stato sul disco (cifrata, formato, derivazione) e quello in memoria
/// (aperta finche' non la blocchi), il blocco automatico, «Blocca ora» e i limiti.
/// </summary>
public sealed class VaultPanel : UserControl
{
    private static readonly string[] StepNames = [L.T("Scelta"), "Password", L.T("Conferma")];

    private readonly Workspace _ws;
    private readonly Func<Task> _flush;
    private readonly Func<Task> _lock;
    private readonly Action _later;

    private readonly ScrollViewer _on;
    private readonly TextBox _lockMinutes = Kit.Number(70, "15");

    private readonly Grid _off;
    private readonly StackPanel _stepper = new() { Orientation = Orientation.Horizontal, Spacing = 6 };
    private readonly Control[] _steps;
    private int _index;

    private readonly TextBox _pwd = Secret.Field();
    private readonly TextBox _pwd2 = Secret.Field();
    private readonly StrengthBar _strength = new() { Margin = new Thickness(2, 8, 0, 0) };
    private readonly Border _pwdProblem;
    private readonly TextBlock _pwdProblemText = new() { TextWrapping = TextWrapping.Wrap };
    private readonly OnOff _understood;
    private readonly StackPanel _forging;
    private readonly TextBlock _forgingText = new() { VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 560 };
    private readonly Grid _nav;
    private readonly Button _back;
    private readonly Button _next;
    private readonly Button _protect;
    private readonly TextBlock _nextText = new() { Text = L.T("Avanti"), VerticalAlignment = VerticalAlignment.Center };
    private readonly Glyph _nextGlyph = new() { Kind = "right", Width = 11, Height = 11, VerticalAlignment = VerticalAlignment.Center };
    private bool _working;

    public VaultPanel(Workspace ws, Func<Task> flush, Func<Task> lockNow, Action later)
    {
        _ws = ws;
        _flush = flush;
        _lock = lockNow;
        _later = later;

        // ------------------------------------------------------------ cifratura attiva
        _lockMinutes.LostFocus += (_, _) => OnLockMinutes();
        _lockMinutes.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                OnLockMinutes();
            }
        };
        AutomationProperties.SetName(_lockMinutes, L.T("Blocca dopo quanti minuti di inattività"));

        _on = new ScrollViewer { IsVisible = false };

        // ------------------------------------------------------------ procedura
        _pwd.TextChanged += (_, _) =>
        {
            _strength.Show(_pwd);
            _pwdProblem!.IsVisible = false;
        };
        _pwd.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                _pwd2.Focus();
            }
        };
        _pwd2.KeyDown += async (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                await OnNext();
            }
        };
        AutomationProperties.SetName(_pwd, L.T("Nuova password"));
        AutomationProperties.SetName(_pwd2, L.T("Ripeti la password"));

        _pwdProblemText.Bind(TextBlock.ForegroundProperty, _pwdProblemText.GetResourceObservable("Red"));
        AutomationProperties.SetLiveSetting(_pwdProblemText, AutomationLiveSetting.Assertive);
        _pwdProblem = new Border { Child = _pwdProblemText, Padding = new Thickness(14, 10), CornerRadius = new CornerRadius(10), Margin = new Thickness(0, 12, 0, 0), IsVisible = false };
        _pwdProblem.Bind(Border.BackgroundProperty, _pwdProblem.GetResourceObservable("RedSoft"));

        _understood = Kit.Switch(false, _ => { });
        AutomationProperties.SetName(_understood, L.T("Ho capito: se perdo la password la nota è persa"));
        _forgingText.Classes.Add("muted");
        _forging = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            Spacing = 12,
            Margin = new Thickness(0, 18, 0, 0),
            IsVisible = false,
            Children = { new WaitRing { Width = 26, Height = 26, Thickness = 3.5, VerticalAlignment = VerticalAlignment.Center }, _forgingText }
        };

        // 1. la scelta: due voci, tutte e due visibili, nessuna nascosta dietro a "Piu' tardi"
        Button plain = Kit.Labelled("Soft", "unlock", L.T("Scrivi in chiaro"), 34);
        plain.Click += (_, _) => OnPlain();
        _protect = Kit.Labelled("Primary", "lock", L.T("Proteggi con password"), 34);
        _protect.Click += (_, _) => Go(1);

        Control choice = Step("art/lock.png", L.T("Come vuoi tenere la nota?"),
            L.T("Puoi cambiare idea quando vuoi, da Impostazioni › Cassaforte."),
            Choices(
                Option("unlock", "LabelSecondary", VaultWords.Plain,
                    L.T("Nessuna password. La nota è un file leggibile nella cartella dei dati: comodo, ma chi usa questo computer, o ne apre i backup, la può leggere."),
                    plain),
                Option("lock", "Accent", L.T("Cifrata, con una password"),
                    L.T("Nota, ultima scansione, host messi da parte e impostazioni riservate in un solo contenitore cifrato. A ogni apertura serve la password, e se la perdi la nota non si recupera."),
                    _protect)));

        Control password = Step("art/password.png", L.T("Scegli la password"),
            L.T("Almeno otto caratteri. Quattro parole a caso reggono secoli contro chi prova a indovinare; «Estate2026!» qualche minuto. Puoi incollarla da un gestore di password."),
            Kit.Header("Password"),
            Kit.Group(new StackPanel
            {
                Margin = new Thickness(16, 14),
                Children =
                {
                    Kit.Texts(L.T("Nuova password"), null),
                    Spaced(PasswordEye.Over(_pwd, _pwd2), 8),
                    _strength,
                    Spaced(Kit.Sep(), 14, 14),
                    Kit.Texts(L.T("Ripeti la password"), null),
                    Spaced(_pwd2, 8)
                }
            }),
            _pwdProblem);

        TextBlock cipher = new() { Text = "AES-256 + HMAC-SHA256", FontFamily = Mono, FontSize = 11.5 };
        cipher.Classes.Add("caption");
        Control confirm = Step("art/vault.png", L.T("Attiva la cifratura"),
            L.T("La chiave si ricava dalla password in un paio di secondi: è lento apposta, e lo sarà per chiunque provi a indovinarla."),
            Kit.Header(L.T("Prima di attivare"), first: true),
            Kit.Box("warning", "Red",
                L.T("Nessun recupero. Non c'è una chiave di riserva né una porta di servizio: se perdi la password, la nota e tutto quello che sta nella cassaforte sono persi. Conservala in un gestore di password.")),
            Kit.Header(L.T("Come funziona")),
            Kit.Group(
                Kit.IconRow("key", "Accent", L.T("La password non diventa la chiave"),
                    L.T("Argon2id e PBKDF2 ne ricavano una chiave che apre soltanto la chiave vera, casuale.")),
                Kit.IconRow("lock", "Accent", L.T("La chiave non resta in giro"),
                    L.T("Resta in memoria finché la nota è aperta; «Blocca ora» o il blocco automatico la tolgono.")),
                Kit.Row(L.T("Derivazione"), Passwords.Cost(KdfParameters.Default), null),
                Kit.Row(L.T("Contenuto"), null, cipher)),
            Spaced(Kit.Group(Kit.Row(L.T("Ho capito: se perdo la password la nota è persa"), L.T("Serve la conferma per attivare."), _understood, "Red")), 12),
            _forging);

        _steps = [choice, password, confirm];
        Grid stepHost = new() { ClipToBounds = true };
        stepHost.Children.AddRange(_steps);

        _back = Kit.Labelled("Quiet", "left", L.T("Indietro"), 34);
        _back.HorizontalAlignment = HorizontalAlignment.Left;
        _back.Click += (_, _) =>
        {
            if (!_working && _index > 0)
            {
                Go(_index - 1);
            }
        };
        _next = new Button
        {
            Theme = Themes.Of("Primary"),
            Height = 34,
            Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7, Children = { _nextText, _nextGlyph } }
        };
        _next.Click += async (_, _) => await OnNext();

        _nav = new Grid { Margin = new Thickness(0, 14, 0, 0) };
        _nav.Children.Add(_back);
        _nav.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Children = { _next } });

        Border stepperWell = new() { Padding = new Thickness(14, 8), Margin = new Thickness(0, 6, 0, 16), HorizontalAlignment = HorizontalAlignment.Center, Child = _stepper };
        stepperWell.Classes.Add("well");

        _off = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), MaxWidth = 780 };
        _off.Children.Add(stepperWell);
        Grid.SetRow(stepHost, 1);
        _off.Children.Add(stepHost);
        Grid.SetRow(_nav, 2);
        _off.Children.Add(_nav);

        Content = new Grid { Children = { _on, _off } };

        ws.VaultChanged += () => Dispatcher.UIThread.Post(ShowState);
        ws.Saved += () => Dispatcher.UIThread.Post(ShowSaveRow);
        ws.Unsaved += () => Dispatcher.UIThread.Post(ShowSaveRow);
        ShowState();
        Go(0, animate: false);
    }

    /// <summary>Come sta la cassaforte, in una riga: le Impostazioni la mostrano sotto il titolo.</summary>
    public string Summary { get; private set; } = string.Empty;

    public event Action? SummaryChanged;

    public void OnShown()
    {
        ShowState();

        if (!_ws.Vault.IsOpen)
        {
            Dispatcher.UIThread.Post(() => (_index == 1 ? _pwd : _index == 0 ? _protect : (Control)_understood).Focus(), DispatcherPriority.Input);
        }
    }

    /// <summary>Il primo avvio: la scelta si propone da sola.</summary>
    public void Offer()
    {
        ShowState();
        Go(0, animate: false);
        Dispatcher.UIThread.Post(() => _protect.Focus(), DispatcherPriority.Input);
    }

    private TextBlock? _saveRow;

    /// <summary>Lo stato mostrato l'ultima volta: quando cambia (cifratura attivata o tolta) il pannello cambia animato.</summary>
    private bool? _shownOn;

    private void ShowState()
    {
        bool on = _ws.Vault.IsOpen;
        bool changed = _shownOn is { } before && before != on && TopLevel.GetTopLevel(this) is not null;
        _shownOn = on;

        if (changed)
        {
            // il pannello di prima esce scendendo, quello nuovo entra salendo un poco
            Control leaving = on ? _off : _on;
            Control coming = on ? _on : _off;
            Motion.Hide(leaving, fall: 8, ms: 160, done: () => Motion.Show(coming, rise: 14, ms: 320));
        }
        else
        {
            Motion.Settle(_on);
            Motion.Settle(_off);
            _on.IsVisible = on;
            _off.IsVisible = !on;
        }

        Summary = on
            ? L.T("Cifrata e aperta: sul disco è cifrata, qui si legge finché non la blocchi.")
            : L.T("In chiaro: la nota si legge dalla cartella dei dati. Una password la protegge.");
        SummaryChanged?.Invoke();
        _lockMinutes.Text = _ws.Settings.AutoLockMinutes.ToString(CultureInfo.CurrentCulture);

        if (on)
        {
            _on.Content = OpenPanel();
        }
    }

    /// <summary>La cassaforte aperta: stato (disco e memoria separati), blocco, copie, limiti.</summary>
    private Control OpenPanel()
    {
        KdfParameters kdf = _ws.Vault.Kdf ?? KdfParameters.Default;
        bool legacy = kdf.Algorithm == KdfAlgorithm.LegacyDuck;
        string lockKey = OperatingSystem.IsMacOS() ? "⌘L" : "Ctrl+L";

        Button lockButton = Kit.Labelled("Primary", "lock", L.T("Blocca ora"), 32);
        ToolTip.SetTip(lockButton, L.F($"Blocca ora ({lockKey})"));
        lockButton.Click += async (_, _) => await _lock();
        Button change = Kit.Labelled("Soft", "key", L.T("Cambia password"));
        change.Margin = new Thickness(8, 0, 0, 0);
        change.Click += async (_, _) => await OnChangePassword();
        Button decrypt = new() { Theme = Themes.Of("Danger"), Content = L.T("Togli la cifratura…") };
        decrypt.Click += async (_, _) => await OnDecrypt();

        _saveRow = Kit.Note(string.Empty);
        ShowSaveRow();

        // la casella dei minuti e' sempre la stessa: la scheda si ricostruisce, lei si stacca
        // dalla riga di prima (un controllo ha un solo genitore)
        if (_lockMinutes.Parent is Panel previous)
        {
            previous.Children.Remove(_lockMinutes);
        }

        List<Control> left =
        [
            Kit.Header(L.T("Stato"), first: true),
            Kit.Group(
                Kit.Row(VaultWords.Open, L.T("Sul disco la nota è sempre cifrata; aperta vuol dire che la chiave è in memoria e qui si legge."), Kit.Chip(VaultWords.Open.ToUpperInvariant(), "Green")),
                Kit.Row(L.T("Sul disco"), L.F($"store.bin, formato {(legacy ? 2 : 3)}. {Passwords.Cost(kdf)}."), Kit.Chip(L.T("CIFRATA"), "Green")),
                Kit.Row(L.T("In memoria"), L.T("La chiave resta finché non blocchi: allora la nota esce dalla memoria e per riaprirla serve la password."), Kit.Chip(L.T("APERTA"), "Orange")),
                Row(L.T("Ultimo salvataggio"), _saveRow)),
            Kit.Header(L.T("Blocco")),
            Kit.Group(
                Kit.Row(L.T("Blocca dopo (minuti di inattività)"), L.F($"0 non blocca mai. {lockKey} blocca subito."), _lockMinutes),
                Kit.Block(L.T("Blocca ora"), L.T("La nota si salva, la chiave lascia la memoria e per riaprirla serve di nuovo la password."),
                    new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0), Children = { lockButton, change } }))
        ];

        if (File.Exists(VaultSession.LegacyCopy))
        {
            Button forget = Kit.Labelled("Soft", "trash", L.T("Elimina la copia"));
            forget.Click += async (_, _) => await OnForgetLegacy();
            left.Add(Kit.Header(L.T("Copia del formato precedente")));
            left.Add(Kit.Group(Kit.Block("store.bin.v2",
                L.T("La cassaforte com'era prima di passare al formato 3, con la stessa password. La aprono solo DuckNote 0.0.26 e precedenti: per tornare a una di quelle versioni rinominala in store.bin (le modifiche fatte da allora non ci sono). Questa versione e le prossime usano store.bin."),
                new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0), Children = { forget } })));
        }

        left.Add(Kit.Header(L.T("Zona pericolosa")));
        left.Add(Danger(Kit.Group(Kit.Row(L.T("Togli la cifratura"), L.T("La nota torna in chiaro su disco e il contenitore viene coperto e rimosso."), decrypt))));

        StackPanel right = Kit.Stack(
            Kit.Header(L.T("Cosa protegge"), first: true),
            Kit.Box("shield", "Green",
                L.T("Nota, nota precedente, ultima scansione, host messi da parte e impostazioni riservate (ultimo intervallo, community SNMP, server DNS) stanno in store.bin, cifrati con AES-256 e autenticati con HMAC-SHA256. Il contenuto è riempito a passi di 4 KiB, così la misura del file non dice quanto hai scritto. Mentre la cassaforte esiste niente viene scritto in chiaro, nemmeno le copie di recupero.")),
            Kit.Header(L.T("Cosa non protegge")),
            Kit.Box("warning", "Red",
                L.T("La sessione aperta: finché la nota è aperta, chi usa il computer la legge (per questo c'è il blocco). Quello che copi negli appunti. I file che esporti (CSV, SVG, PNG): sono copie in chiaro fuori dalla cassaforte. Le copie in chiaro fatte prima di attivarla (istantanee di Time Machine o del disco, cartelle sincronizzate). Un malware o un keylogger nel tuo account, un eseguibile sostituito, lo schermo guardato. Se perdi la password la nota è persa: non c'è recupero.")),
            Kit.Header(L.T("Copie di sicurezza")),
            Kit.Box("info", "Blue",
                L.T("store.bin.bak è la versione di prima dell'ultimo salvataggio, cifrata come la nota: se il contenitore si rovina, la schermata di sblocco propone di ripristinarla. Cambiando password anche la copia passa alla nuova, e la chiave dei dati cambia: la vecchia password non apre più niente di quello che DuckNote tiene.")));

        return Kit.Columns(Kit.Stack([.. left]), right);
    }

    /// <summary>La riga «Ultimo salvataggio»: le stesse parole dell'indicatore in alto.</summary>
    private void ShowSaveRow()
    {
        if (_saveRow is null)
        {
            return;
        }

        SaveStatus status = SaveStatus.Of(_ws.HasUnsaved || _ws.IsWriting, _ws.LastSaved, _ws.SaveProblem, _ws.Settings.AutosaveEnabled, OperatingSystem.IsMacOS() ? "⌘S" : "Ctrl+S");
        _saveRow.Text = status.Tone == SaveTone.Failed ? L.F($"Non riuscito. {status.Detail}") : $"{status.Text}. {status.Detail}";
    }

    private static Grid Row(string label, Control under)
    {
        StackPanel texts = Kit.Texts(label, null);
        texts.Children.Add(under);
        Grid row = new() { Margin = new Thickness(16, 11) };
        row.Children.Add(texts);
        return row;
    }

    // ------------------------------------------------------------------ procedura

    private void Go(int index, bool animate = true)
    {
        int from = _index;
        _index = index;

        bool slide = animate && from != index && from >= 0 && from < _steps.Length;

        for (int i = 0; i < _steps.Length; i++)
        {
            // il passo che lascia resta in vista finche' non e' scivolato via
            if (!(slide && i == from))
            {
                if (!slide)
                {
                    Motion.Settle(_steps[i]);
                }

                _steps[i].IsVisible = i == index;
            }
        }

        if (slide)
        {
            Motion.Carousel(_steps[from], _steps[index], index > from ? 1 : -1);
        }

        // nella scelta i due pulsanti sono le voci: niente Avanti sotto
        Motion.Appear(_nav, index > 0, 8, 240);
        _back.IsVisible = index > 0;
        bool last = index == _steps.Length - 1;
        _nextText.Text = last ? L.T("Attiva cifratura") : L.T("Avanti");
        _nextGlyph.Kind = last ? "lock" : "right";
        _forging.IsVisible = false;
        _pwdProblem.IsVisible = false;
        ShowStepper(slide ? index - from : 0);

        if (index == 1)
        {
            Dispatcher.UIThread.Post(() => _pwd.Focus(), DispatcherPriority.Input);
        }
        else if (index == 2)
        {
            Dispatcher.UIThread.Post(() => _understood.Focus(), DispatcherPriority.Input);
        }
    }

    /// <summary>
    /// I passi in alto: fatti in verde con la spunta, il corrente d'accento, i prossimi grigi.
    /// moved: di quanti passi ci si e' spostati (0: niente animazione); andando avanti il tratto
    /// verso il passo nuovo si riempie, e il pallino del passo corrente si accende con un rimbalzo.
    /// </summary>
    private void ShowStepper(int moved = 0)
    {
        _stepper.Children.Clear();
        AutomationProperties.SetName(_stepper, L.F($"Passo {_index + 1} di {StepNames.Length}: {StepNames[_index]}"));

        for (int i = 0; i < StepNames.Length; i++)
        {
            if (i > 0)
            {
                Border line = new() { Width = 26, Height = 2, CornerRadius = new CornerRadius(1), VerticalAlignment = VerticalAlignment.Center };
                line.Bind(Border.BackgroundProperty, line.GetResourceObservable(i <= _index ? "Accent" : "Separator"));
                _stepper.Children.Add(line);

                if (moved > 0 && i == _index)
                {
                    Motion.Fill(line);
                }
            }

            bool done = i < _index;
            bool current = i == _index;
            string tone = done ? "Green" : current ? "Accent" : "LabelTertiary";

            Control mark = done
                ? new Glyph { Kind = "check", Width = 10, Height = 10, Thickness = 2, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
                : new TextBlock { Text = (i + 1).ToString(CultureInfo.InvariantCulture), FontSize = 11, FontWeight = FontWeight.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };

            if (mark is Glyph glyph)
            {
                glyph.Bind(Glyph.ForegroundProperty, glyph.GetResourceObservable(done ? "Green" : "AccentText"));
            }
            else if (mark is TextBlock number)
            {
                number.Bind(TextBlock.ForegroundProperty, number.GetResourceObservable(current ? "AccentText" : "LabelSecondary"));
            }

            Border dot = new() { Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Child = mark };
            dot.Bind(Border.BackgroundProperty, dot.GetResourceObservable(done ? "GreenSoft" : current ? "Accent" : "BgPressed"));

            TextBlock name = new() { Text = StepNames[i], FontSize = 12, FontWeight = current ? FontWeight.SemiBold : FontWeight.Normal, VerticalAlignment = VerticalAlignment.Center };
            name.Bind(TextBlock.ForegroundProperty, name.GetResourceObservable(current ? "Label" : tone == "Green" ? "LabelSecondary" : "LabelSecondary"));

            _stepper.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7, Children = { dot, name } });

            if (moved != 0 && current)
            {
                Motion.Pop(dot);
            }
        }
    }

    private bool CanLeave()
    {
        if (_index != 1)
        {
            return true;
        }

        using SecureString first = Secret.From(_pwd);
        using SecureString second = Secret.From(_pwd2);

        if (first.Length < Passwords.Shortest)
        {
            Problem(L.T("Almeno otto caratteri: sotto questa soglia la chiave non protegge nulla."), _pwd);
            return false;
        }

        if (!Passwords.Same(first, second))
        {
            _pwd2.Text = string.Empty;
            Problem(L.T("Le due password non coincidono."), _pwd2);
            return false;
        }

        return true;
    }

    private void Problem(string message, TextBox field)
    {
        _pwdProblemText.Text = message;
        Motion.Show(_pwdProblem, rise: 6, ms: 220);
        Kit.Shake(field);
        field.Focus();
    }

    /// <summary>«Scrivi in chiaro»: niente cifratura, si torna al foglio col cursore nel testo.</summary>
    private void OnPlain()
    {
        _ws.Settings.SecurityPrompted = true;
        _ws.Settings.Save();
        _ws.Say(L.T("La nota resta in chiaro. Puoi proteggerla quando vuoi, da Impostazioni › Cassaforte."));
        _later();
    }

    private async Task OnNext()
    {
        if (_working)
        {
            return;
        }

        if (_index < _steps.Length - 1)
        {
            if (CanLeave())
            {
                Go(_index + 1);
            }

            return;
        }

        if (_understood.IsChecked != true)
        {
            Kit.Shake(_understood);
            _understood.Focus();
            return;
        }

        await Forge();
    }

    /// <summary>Ricava la chiave fuori dal thread della finestra e crea la cassaforte con la nota dentro.</summary>
    private async Task Forge()
    {
        _working = true;
        _next.IsEnabled = false;
        _back.IsEnabled = false;
        Motion.Show(_forging, rise: 6, ms: 240);

        byte[] salt = VaultSession.FreshSalt();
        Stopwatch clock = Stopwatch.StartNew();
        DispatcherTimer tick = new() { Interval = TimeSpan.FromMilliseconds(100) };
        tick.Tick += (_, _) => _forgingText.Text = L.F(CultureInfo.CurrentCulture,
            $"Attivazione: la chiave si ricava dalla password, {clock.Elapsed.TotalSeconds:N1} s. {Passwords.Cost(KdfParameters.Default)}.");
        tick.Start();

        try
        {
            // la nota com'e' nell'editor entra nella cassaforte: prima la si prende dal foglio
            await _flush();
            byte[] key;

            using (SecureString password = Secret.From(_pwd))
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

            _pwd.Text = string.Empty;
            _pwd2.Text = string.Empty;
            _understood.IsChecked = false;
            Go(0, animate: false);
            ShowState();

            // attivata: si torna al foglio, col cursore dov'era
            string lockKey = OperatingSystem.IsMacOS() ? "⌘L" : "Ctrl+L";
            Notices.Current?.Success(L.T("Cifratura attiva"), L.F($"La nota è cifrata e aperta: i file in chiaro sono stati coperti e rimossi. Per chiuderla, Blocca ora ({lockKey})."));
            _later();
        }
        catch (Exception problem) when (problem is CryptographicException or IOException or UnauthorizedAccessException or OutOfMemoryException)
        {
            // l'indicatore si ferma prima del messaggio: dietro a un errore non deve sembrare
            // che il lavoro continui
            tick.Stop();
            _forging.IsVisible = false;

            if (TopLevel.GetTopLevel(this) is Window owner)
            {
                await Message.Tell(owner, L.T("Cifratura non attivata"), L.T("La nota resta com'era, in chiaro. Dettaglio: ") + problem.Message);
            }
        }
        finally
        {
            tick.Stop();
            _working = false;
            _next.IsEnabled = true;
            _back.IsEnabled = true;
            _forging.IsVisible = false;
        }
    }

    // ------------------------------------------------------------------ cassaforte aperta

    private async Task OnChangePassword()
    {
        if (TopLevel.GetTopLevel(this) is not Window owner || await PasswordDialog.Ask(owner) is not { } forged)
        {
            return;
        }

        try
        {
            _ws.ChangePassword(forged.Key, forged.Kdf, forged.Salt);
            Notices.Current?.Success(L.T("Password cambiata"), L.T("La cassaforte e la sua copia di sicurezza si aprono solo con la nuova password."));
        }
        catch (Exception problem) when (problem is CryptographicException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Notices.Current?.Error(L.T("Password non cambiata"), L.T("La cassaforte si apre ancora con quella di prima. Dettaglio: ") + problem.Message);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(forged.Key);
        }
    }

    private async Task OnForgetLegacy()
    {
        if (TopLevel.GetTopLevel(this) is not Window owner
            || !await Message.Ask(owner, L.T("Eliminare la copia del formato precedente?"),
                L.T("store.bin.v2 serve solo per tornare a DuckNote 0.0.26 o precedenti. Viene coperta e cancellata; la cassaforte di adesso non cambia."), L.T("Elimina la copia")))
        {
            return;
        }

        try
        {
            VaultSession.ForgetLegacyCopy();
            Notices.Current?.Success(L.T("Copia eliminata"), L.T("Resta solo la cassaforte nel formato 3."));
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
            Notices.Current?.Error(L.T("Copia non eliminata"), problem.Message);
        }

        ShowState();
    }

    private async Task OnDecrypt()
    {
        if (TopLevel.GetTopLevel(this) is not Window owner
            || !await Message.Ask(owner, L.T("Togliere la cifratura?"), L.T("La nota torna in chiaro su disco e il contenitore viene coperto e rimosso."), L.T("Togli la cifratura"), danger: true))
        {
            return;
        }

        await _flush();

        if (_ws.Decrypt())
        {
            Notices.Current?.Warning(L.T("Cifratura tolta"), L.T("La nota è di nuovo in chiaro su disco."));
            ShowState();
            Go(0, animate: false);
            return;
        }

        Notices.Current?.Error(L.T("Non riuscito"), L.T("Il contenitore resta com'era: la nota è al sicuro."));
    }

    private void OnLockMinutes()
    {
        int minutes = int.TryParse(_lockMinutes.Text, NumberStyles.Integer, CultureInfo.CurrentCulture, out int typed)
            ? Math.Clamp(typed, 0, 1440)
            : _ws.Settings.AutoLockMinutes;

        _lockMinutes.Text = minutes.ToString(CultureInfo.CurrentCulture);

        if (minutes != _ws.Settings.AutoLockMinutes)
        {
            _ws.Settings.AutoLockMinutes = minutes;
            _ws.Settings.Save();
            _ws.StartTimers();
            _ws.Say(minutes == 0 ? L.T("Blocco automatico spento.") : L.F($"Blocco automatico dopo {minutes} minuti fermi."));
        }
    }

    // ------------------------------------------------------------------ pezzi

    /// <summary>Le due voci della scelta, una accanto all'altra (una sotto l'altra se manca spazio).</summary>
    private static Control Choices(Control first, Control second)
    {
        Grid grid = new() { ColumnDefinitions = new ColumnDefinitions("*,14,*"), Margin = new Thickness(0, 8, 0, 0) };
        grid.Children.Add(first);
        Grid.SetColumn(second, 2);
        grid.Children.Add(second);
        return grid;
    }

    /// <summary>Una voce della scelta: icona, titolo, che cosa comporta, e il pulsante che la sceglie.</summary>
    private static Border Option(string icon, string tone, string title, string text, Button button)
    {
        Glyph glyph = new() { Kind = icon, Width = 20, Height = 20, HorizontalAlignment = HorizontalAlignment.Left };
        glyph.Bind(Glyph.ForegroundProperty, glyph.GetResourceObservable(tone));
        TextBlock heading = new() { Text = title, FontSize = 15, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 10, 0, 0), TextWrapping = TextWrapping.Wrap };
        heading.Bind(TextBlock.ForegroundProperty, heading.GetResourceObservable("Label"));
        TextBlock words = new() { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 14), LineHeight = 18 };
        words.Classes.Add("muted");
        button.HorizontalAlignment = HorizontalAlignment.Left;
        AutomationProperties.SetHelpText(button, text);

        DockPanel inside = new() { LastChildFill = false };
        DockPanel.SetDock(button, Dock.Bottom);
        inside.Children.Add(button);
        StackPanel top = new() { Children = { glyph, heading, words } };
        DockPanel.SetDock(top, Dock.Top);
        inside.Children.Add(top);

        Border card = new() { Child = inside, Padding = new Thickness(18, 16) };
        card.Classes.Add("card");
        return card;
    }

    private static Control Step(string art, string title, string text, params Control[] body)
    {
        TextBlock heading = new() { Text = title, FontSize = 19, FontWeight = FontWeight.Bold };
        heading.Bind(TextBlock.ForegroundProperty, heading.GetResourceObservable("Label"));
        AutomationProperties.SetHeadingLevel(heading, 2);
        TextBlock words = new() { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
        words.Classes.Add("muted");

        Grid head = new() { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Margin = new Thickness(4, 0, 0, 4) };
        head.Children.Add(Art.Picture(art, 72));
        StackPanel texts = new() { Margin = new Thickness(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Children = { heading, words } };
        Grid.SetColumn(texts, 1);
        head.Children.Add(texts);

        StackPanel stack = new() { Margin = new Thickness(0, 0, 6, 8), Children = { head } };
        stack.Children.AddRange(body);
        return new ScrollViewer { Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }

    private static T Spaced<T>(T control, double top, double bottom = 0) where T : Control
    {
        control.Margin = new Thickness(control.Margin.Left, top, control.Margin.Right, bottom);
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
