using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Primitives.PopupPositioning;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace DuckNote.Desktop.Ui;

/// <summary>Una scelta del menu Azioni, disponibile anche col tasto destro.</summary>
public sealed record NoticeAction(string Label, Action Run);

/// <summary>
/// Gli avvisi della finestra: l'ultimo evento in basso a sinistra (compare, resta il tempo di
/// leggerlo, se ne va) e le notifiche in basso a destra (esiti, errori, con un'azione se serve).
/// Sono finestrelle a parte (Popup), non pezzi della finestra: sopra al foglio della nota, che
/// e' un WebView, un pezzo della finestra non si vedrebbe.
/// </summary>
public sealed class Notices
{
    private readonly Popup _pillPopup;
    private readonly Border _pill;
    private readonly TextBlock _pillText;
    private readonly DispatcherTimer _pillRest = new();
    private DateTime _pillSince;

    private readonly Popup _toastPopup;
    private readonly StackPanel _toasts = new() { Spacing = 8, Width = 340 };

    /// <summary>Gli avvisi della finestra principale, per le pagine che hanno un esito da dire.</summary>
    public static Notices? Current { get; private set; }

    public Notices(Panel host, Control anchor)
    {
        Current = this;
        _pillText = new TextBlock { FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 600 };
        _pillText.Bind(TextBlock.ForegroundProperty, _pillText.GetResourceObservable("LabelSecondary"));
        _pill = new Border
        {
            CornerRadius = new CornerRadius(13),
            Padding = new Thickness(12, 5, 13, 6),
            BorderThickness = new Thickness(1),
            Child = _pillText,
            BoxShadow = BoxShadows.Parse("0 3 14 0 #29000000"),
            Margin = new Thickness(6, 6, 6, 12),
            IsHitTestVisible = false
        };
        _pill.Bind(Border.BackgroundProperty, _pill.GetResourceObservable("BgElevated"));
        _pill.Bind(Border.BorderBrushProperty, _pill.GetResourceObservable("Separator"));

        _pillPopup = Corner(anchor, PopupAnchor.BottomLeft, PopupGravity.TopRight, 16, -6, _pill);
        _toastPopup = Corner(anchor, PopupAnchor.BottomRight, PopupGravity.TopLeft, -10, -6, new Border { Padding = new Thickness(8, 8, 8, 12), Child = _toasts });

        host.Children.Add(_pillPopup);
        host.Children.Add(_toastPopup);

        // Il Popup è una finestra a sé. Tab entra dal bordo giusto e ne esce senza
        // ricominciare dal primo pulsante né portare via il fuoco quando appare.
        Button? Edge(bool last)
        {
            var buttons = _toasts.GetVisualDescendants().OfType<Button>()
                .Where(b => b.IsEffectivelyEnabled && b.IsEffectivelyVisible && b.Focusable);
            return last ? buttons.LastOrDefault() : buttons.FirstOrDefault();
        }

        _toastPopup.GotFocus += (_, e) =>
        {
            if (e.Source == _toastPopup) Edge(e.KeyModifiers.HasFlag(KeyModifiers.Shift))?.Focus(NavigationMethod.Tab);
        };
        _toasts.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Tab) return;
            bool back = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
            if (e.Source != Edge(!back)) return;
            var focus = TopLevel.GetTopLevel(_toastPopup)?.FocusManager;
            var direction = back ? NavigationDirection.Previous : NavigationDirection.Next;
            e.Handled = focus?.TryMoveFocus(direction, new FindNextElementOptions { FocusedElement = _toastPopup }) == true;
        };

        // Lascia spazio al margine dei due popup anche alla larghezza minima della finestra.
        void FitStatus() => _pill.MaxWidth = _toastPopup.IsOpen
            ? Math.Max(0, anchor.Bounds.Width - _toasts.Width - 56)
            : double.PositiveInfinity;
        anchor.SizeChanged += (_, _) => FitStatus();
        _toastPopup.Opened += (_, _) => { _toastPopup.Focusable = true; FitStatus(); };
        _toastPopup.Closed += (_, _) => { _toastPopup.Focusable = false; FitStatus(); };

        _pillRest.Tick += (_, _) => HideStatus();
    }

    private static Popup Corner(Control anchor, PopupAnchor corner, PopupGravity gravity, double x, double y, Control child)
    {
        Popup popup = new()
        {
            PlacementTarget = anchor,
            Placement = PlacementMode.AnchorAndGravity,
            PlacementAnchor = corner,
            PlacementGravity = gravity,
            HorizontalOffset = x,
            VerticalOffset = y,
            IsLightDismissEnabled = false,
            Child = child
        };
        // Sui desktop senza trasparenza non lasciare una cornice bianca nel tema scuro.
        popup.Opened += (_, _) =>
        {
            if (TopLevel.GetTopLevel(child) is PopupRoot root)
                root.Bind(TopLevel.TransparencyBackgroundFallbackProperty, root.GetResourceObservable("BgContent"));
        };
        return popup;
    }

    /// <summary>Le finestrelle si chiudono (finestra ridotta a icona, nota bloccata).</summary>
    public void Close()
    {
        _pillRest.Stop();
        Motion.Stop((_pill, "show"));
        _pillPopup.IsOpen = false;
        _pillText.Text = null;
        _pending = null;
        _queue.Clear();
        foreach (var notice in _active.ToArray()) notice.Dismiss();
        _toastPopup.IsOpen = false;
    }

    // ------------------------------------------------------------------ l'ultimo evento

    public void Status(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            HideStatus();
            return;
        }

        _pillText.Text = text;
        _pillSince = DateTime.UtcNow;
        _pillPopup.IsOpen = true;
        Motion.Show(_pill, 8, 240);

        _pillRest.Stop();
        _pillRest.Interval = TimeSpan.FromMilliseconds(Math.Clamp(2200 + text.Length * 45, 3200, 9000));
        _pillRest.Start();
    }

    public void HideStatus()
    {
        _pillRest.Stop();
        Motion.Hide(_pill, 8, 160, () => _pillPopup.IsOpen = false);
    }

    /// <summary>Si riprende a scrivere: l'avviso, se lo si e' avuto davanti abbastanza, lascia libero il foglio.</summary>
    public void Typing()
    {
        if (_pillPopup.IsOpen && (DateTime.UtcNow - _pillSince).TotalMilliseconds > 1500)
        {
            HideStatus();
        }
    }

    // ------------------------------------------------------------------ notifiche

    public void Success(string title, string text, Action? open = null, string? tab = null) => Toast("check", "Green", title, text, open, tab: tab);

    public void Info(string title, string text, Action? open = null, string? tab = null) => Toast("info", "Blue", title, text, open, tab: tab);

    public void Warning(string title, string text, Action? open = null, string? tab = null) => Toast("warning", "Orange", title, text, open, tab: tab);

    public void Error(string title, string text, Action? open = null, string? tab = null) => Toast("error", "Red", title, text, open, tab: tab);

    /// <summary>Il tipo di avviso, dall'icona (o dal tono).</summary>
    public static string Kind(string icon, string tone) => icon switch
    {
        "bell" => L.T("Promemoria"),
        "calendar" => L.T("Calendario"),
        "check" => L.T("Fatto"),
        "warning" => L.T("Attenzione"),
        "error" => L.T("Errore"),
        _ => tone switch
        {
            "Green" => L.T("Fatto"),
            "Orange" => L.T("Attenzione"),
            "Red" => L.T("Errore"),
            _ => L.T("Avviso")
        }
    };

    private sealed record Notice(string? Key, bool Sticky, Border Card, Func<bool> Fading, Action Dismiss)
    {
        public bool InUse => Card.IsPointerOver || Card.IsKeyboardFocusWithin || Card.ContextMenu?.IsOpen == true;
    }

    private readonly List<Notice> _active = [];
    private (string? Key, Action Show)? _pending;

    /// <summary>Quante schede insieme; di quelle che restano una in meno, cosi' c'e' sempre posto per un esito di passaggio.</summary>
    private const int Most = 3;

    /// <summary>Gli avvisi che restano e non hanno ancora posto: entrano, in ordine, quando se ne chiude uno.</summary>
    private readonly List<(string? Key, Action Show)> _queue = [];

    // Aspetta la fine del cambio di fuoco o di menu. Un ritiro nel frattempo annulla la richiesta.
    private void RetryPending()
    {
        if (_pending is not null) Dispatcher.UIThread.Post(() => _pending?.Show());

        if (_queue.Count > 0)
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (_queue.Count > 0 && _active.Count(n => n.Sticky && !n.Fading()) < Most - 1)
                {
                    (_, Action show) = _queue[0];
                    _queue.RemoveAt(0);
                    show();
                }
            });
        }
    }

    /// <summary>
    /// Via gli avvisi delle cose sistemate: un promemoria la cui volta e' stata fatta (dal
    /// calendario, dal foglio, da un altro avviso) o tolta non resta sullo schermo.
    /// </summary>
    public void Withdraw(Func<string, bool> settled)
    {
        if (_pending?.Key is { } waiting && settled(waiting)) _pending = null;
        _queue.RemoveAll(late => late.Key is { } key && settled(key));
        foreach (var notice in _active.ToArray())
        {
            if (notice.Key is { } key && settled(key))
            {
                notice.Dismiss();
            }
        }
    }

    public void Toast(string icon, string tone, string title, string text, Action? open = null, bool sticky = false, string? tab = null, IReadOnlyList<NoticeAction>? more = null, string? key = null, Action? closed = null, bool choices = false, int seconds = 0)
    {
        // A parità di chiave non interrompere un'interazione già in corso.
        var previous = key is null ? null : _active.Find(n => n.Key == key);
        if (previous is not null && !previous.Fading() && previous.InUse) return;

        _queue.RemoveAll(late => key is not null && late.Key == key);

        // un avviso che resta non ne caccia un altro che resta: aspetta che se ne chiuda uno
        if (sticky && previous is null && _active.Count(n => n.Sticky && !n.Fading()) >= Most - 1)
        {
            _queue.Add((key, () => Toast(icon, tone, title, text, open, sticky, tab, more, key, closed, choices, seconds)));
            return;
        }

        if (!sticky) _pending = null;
        if (previous is null && _active.Count >= Most)
        {
            previous = _active.FindLast(n => n.Fading())
                ?? _active.FindLast(n => !n.Sticky && !n.InUse);
            if (previous is null)
            {
                // Tutte occupate: conserva solo l'ultima richiesta, senza creare scheda o timer.
                _pending = (key, () => Toast(icon, tone, title, text, open, sticky, tab, more, key, closed, choices, seconds));
                return;
            }
        }
        previous?.Dismiss();

        Glyph glyph = new() { Kind = icon, Width = 14, Height = 14, Thickness = 1.7 };
        glyph.Bind(Glyph.ForegroundProperty, glyph.GetResourceObservable(tone));
        Border mark = new() { Width = 20, Height = 20, CornerRadius = new CornerRadius(6), Child = glyph };
        mark.Bind(Border.BackgroundProperty, mark.GetResourceObservable(tone + "Soft"));

        TextBlock kind = new()
        {
            Text = tab ?? Kind(icon, tone), FontSize = 12, FontWeight = FontWeight.SemiBold,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(7, 0), TextTrimming = TextTrimming.CharacterEllipsis
        };
        kind.Bind(TextBlock.ForegroundProperty, kind.GetResourceObservable("Label"));
        TextBlock time = new()
        {
            Text = DateTime.Now.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture),
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0), FontSize = 12
        };
        time.Bind(TextBlock.ForegroundProperty, time.GetResourceObservable("LabelSecondary"));
        Button close = new() { Theme = Themes.Of("Tool"), Focusable = true, Content = new Glyph { Kind = "close", Width = 12, Height = 12 } };
        AutomationProperties.SetName(close, L.T("Chiudi avviso"));
        ToolTip.SetTip(close, L.T("Chiudi"));
        Grid header = new() { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto,Auto"), Margin = new Thickness(4, 0, 0, 0) };
        Grid.SetColumn(kind, 1);
        Grid.SetColumn(time, 2);
        Grid.SetColumn(close, 4);
        header.Children.Add(mark);
        header.Children.Add(kind);
        header.Children.Add(time);

        TextBlock head = new()
        {
            Text = title, FontSize = 13, FontWeight = FontWeight.SemiBold,
            TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 2
        };
        head.Bind(TextBlock.ForegroundProperty, head.GetResourceObservable("Label"));
        TextBlock words = new()
        {
            Text = text, FontSize = 12.5, IsVisible = !string.IsNullOrWhiteSpace(text),
            TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = sticky || seconds > 0 ? 9 : 4
        };
        words.Bind(TextBlock.ForegroundProperty, words.GetResourceObservable("LabelSecondary"));
        StackPanel body = new() { Margin = new Thickness(4, 2, 4, 4), Spacing = 2, Children = { head, words } };
        StackPanel content = new() { Children = { header } };
        Border card = new()
        {
            Padding = new Thickness(8, 5, 8, 6), CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1), Child = content, BoxShadow = BoxShadows.Parse("0 3 10 0 #24000000")
        };
        card.Bind(Border.BackgroundProperty, card.GetResourceObservable("BgElevated"));
        card.Bind(Border.BorderBrushProperty, card.GetResourceObservable("Separator"));

        DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(seconds > 0 ? seconds : open is null ? 5 : 8) };
        bool gone = false;
        Notice notice = new(key, sticky, card, () => gone, Remove);
        void UpdateTimer()
        {
            if (sticky || gone || notice.InUse)
                timer.Stop();
            else
                timer.Start();
            if (!gone) RetryPending();
        }

        void Stop()
        {
            gone = true;
            timer.Stop();
            card.IsEnabled = false;
            card.ContextMenu?.Close();
        }

        void Remove()
        {
            if (!gone) Stop();
            Motion.Stop(card);
            _active.RemoveAll(n => n.Card == card);
            _toasts.Children.Remove(card);
            if (_toasts.Children.Count == 0) _toastPopup.IsOpen = false;
            RetryPending();
        }

        // Un'azione può ritirare questo stesso avviso o aprirne un altro anche prima di tornare.
        void Finish(Action? run = null)
        {
            if (gone) return;
            Stop();
            Motion.Tween(card, card.Opacity, 0, 140, t => card.Opacity = t, Remove);
            run?.Invoke();
            closed?.Invoke();
        }

        // Tre bersagli distinti: nessun clic sul menu o sulla X può aprire l'evento.
        if (more is { Count: > 0 } && !choices)
        {
            Button actions = new()
            {
                Theme = Themes.Of("Tool"), Focusable = true, Content = L.T("Azioni ▾"), FontSize = 12,
                FontWeight = FontWeight.SemiBold, Padding = new Thickness(7, 0)
            };
            AutomationProperties.SetName(actions, L.T("Azioni"));
            Grid.SetColumn(actions, 3);
            header.Children.Add(actions);
            ContextMenu menu = new() { Placement = PlacementMode.TopEdgeAlignedRight, PlacementTarget = actions };
            foreach (NoticeAction choice in more)
            {
                MenuItem item = new() { Header = choice.Label };
                item.Click += (_, _) => Finish(choice.Run);
                menu.Items.Add(item);
            }
            card.ContextMenu = menu;
            actions.Click += (_, _) => { if (!gone) menu.Open(card); };
            menu.Opened += (_, _) => timer.Stop();
            menu.Closed += (_, _) => UpdateTimer();
        }
        header.Children.Add(close);
        close.Click += (_, _) => Finish();

        if (open is null)
        {
            content.Children.Add(body);
        }
        else
        {
            Button link = new()
            {
                Theme = Themes.Of("Tool"), Focusable = true, Content = body, Height = double.NaN,
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch
            };
            AutomationProperties.SetName(link, L.F($"Apri: {title}"));
            AutomationProperties.SetHelpText(link, text);
            link.Click += (_, _) => Finish(open);
            content.Children.Add(link);
        }

        // una domanda: le risposte in vista, una per pulsante
        if (choices && more is { Count: > 0 })
        {
            WrapPanel answers = new() { Margin = new Thickness(4, 4, 0, 4) };
            foreach (NoticeAction choice in more)
            {
                Button answer = new()
                {
                    Theme = Themes.Of("Soft"), Focusable = true, Content = choice.Label, FontSize = 12, Height = 28,
                    Padding = new Thickness(11, 0), Margin = new Thickness(0, 0, 6, 4)
                };
                answer.Click += (_, _) => Finish(choice.Run);
                answers.Children.Add(answer);
            }
            content.Children.Add(answers);
        }

        _active.Insert(0, notice);
        _toasts.Children.Insert(0, card);
        _toastPopup.IsOpen = true;
        Motion.Tween(card, 0, 1, 180, t => card.Opacity = t);
        card.PointerExited += (_, _) => UpdateTimer();
        card.LostFocus += (_, _) => UpdateTimer();
        if (!sticky)
        {
            timer.Tick += (_, _) => { if (notice.InUse) timer.Stop(); else Finish(); };
            card.PointerEntered += (_, _) => timer.Stop();
            card.GotFocus += (_, _) => timer.Stop();
            UpdateTimer();
        }
    }
}