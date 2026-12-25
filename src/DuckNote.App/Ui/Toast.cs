using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using DuckNote.App.Theme;

namespace DuckNote.App.Ui;

/// <summary>Una scelta del menu Azioni, disponibile anche col tasto destro.</summary>
public sealed record ToastAction(string Label, Action Run);

/// <summary>
/// Notifiche non bloccanti in basso a destra (al posto dei popup di conferma per gli esiti
/// positivi): entrano in dissolvenza, restano qualche secondo (si fermano col mouse sopra).
/// </summary>
public static class Toast
{
    private static Panel? _host;

    public static void Attach(Panel host)
    {
        if (_host == host) return;
        Clear();
        _host = host;
    }

    /// <summary>Al blocco della nota spariscono subito anche i menu e gli avvisi in dissolvenza.</summary>
    public static void Clear()
    {
        _pending = null;
        _queue.Clear();
        foreach (var notice in _active.ToArray()) notice.Dismiss();
    }

    public static void Success(string title, string text, Action? open = null, string? tab = null) => Show("ChipGreen", "Green", "", title, text, open, tab: tab);
    public static void Info(string title, string text, Action? open = null, string? tab = null) => Show("ChipBlue", "Blue", "", title, text, open, tab: tab);
    public static void Warning(string title, string text, Action? open = null, string? tab = null) => Show("ChipOrange", "Orange", "", title, text, open, tab: tab);

    public static void Error(string title, string text, Action? open = null, string? tab = null) => Show("ChipRed", "Red", "", title, text, open, tab: tab);

    /// <summary>Il tipo di avviso, dall'icona (o dal tono).</summary>
    public static string Kind(string glyph, string fg) => glyph switch
    {
        "" => L.T("Promemoria"),
        "" => L.T("Calendario"),
        _ => fg switch
        {
            "Green" => L.T("Fatto"),
            "Orange" => L.T("Attenzione"),
            "Red" => L.T("Errore"),
            _ => L.T("Avviso")
        }
    };

    private sealed record Notice(string? Key, bool Sticky, Border Card, Func<bool> Fading, Action Dismiss)
    {
        public bool InUse => Card.IsMouseOver || Card.IsKeyboardFocusWithin || Card.ContextMenu?.IsOpen == true;
    }

    private static readonly List<Notice> _active = [];
    private static (string? Key, Action Show)? _pending;

    /// <summary>Quante schede insieme; di quelle che restano una in meno, cosi' c'e' sempre posto per un esito di passaggio.</summary>
    private const int Most = 4;

    /// <summary>Gli avvisi che restano e non hanno ancora posto: entrano, in ordine, quando se ne chiude uno.</summary>
    private static readonly List<(string? Key, Action Show)> _queue = [];

    // Aspetta la fine del cambio di fuoco o di menu. Un ritiro nel frattempo annulla la richiesta.
    private static void RetryPending()
    {
        if (_pending is not null) _host?.Dispatcher.InvokeAsync(() => _pending?.Show());

        if (_queue.Count > 0)
        {
            _host?.Dispatcher.InvokeAsync(() =>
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
    public static void Withdraw(Func<string, bool> settled)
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

    public static void Show(string chip, string fg, string glyph, string title, string text, Action? open = null, bool sticky = false, string? tab = null, IReadOnlyList<ToastAction>? more = null, string? key = null, Action? closed = null, bool choices = false, int seconds = 0)
    {
        if (_host is not { } host) return;

        // A parità di chiave non interrompere un'interazione già in corso.
        var previous = key is null ? null : _active.Find(n => n.Key == key);
        if (previous is not null && !previous.Fading() && previous.InUse) return;

        _queue.RemoveAll(late => key is not null && late.Key == key);

        // un avviso che resta non ne caccia un altro che resta: aspetta che se ne chiuda uno
        if (sticky && previous is null && _active.Count(n => n.Sticky && !n.Fading()) >= Most - 1)
        {
            _queue.Add((key, () => Show(chip, fg, glyph, title, text, open, sticky, tab, more, key, closed, choices, seconds)));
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
                _pending = (key, () => Show(chip, fg, glyph, title, text, open, sticky, tab, more, key, closed, choices, seconds));
                return;
            }
        }
        previous?.Dismiss();

        Application app = Application.Current;
        TextBlock symbol = new() { Text = glyph, Style = (Style)app.FindResource("Icon"), FontSize = 13, HorizontalAlignment = HorizontalAlignment.Center };
        symbol.SetResourceReference(TextBlock.ForegroundProperty, fg);
        Border mark = new()
        {
            Style = (Style)app.FindResource(chip), Width = 20, Height = 20, CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(0), Padding = new Thickness(0), Child = symbol
        };

        TextBlock kind = new()
        {
            Text = tab ?? Kind(glyph, fg), FontSize = 12, FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(7, 0, 7, 0), TextTrimming = TextTrimming.CharacterEllipsis
        };
        kind.SetResourceReference(TextBlock.ForegroundProperty, "Label");
        TextBlock time = new()
        {
            Text = DateTime.Now.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture),
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0), FontSize = 12
        };
        time.SetResourceReference(TextBlock.ForegroundProperty, "LabelSecondary");
        Button close = new() { Style = (Style)app.FindResource("Toolbtn"), Focusable = true, Content = new TextBlock { Text = "\uE711", Style = (Style)app.FindResource("Icon"), FontSize = 11 } };
        AutomationProperties.SetName(close, L.T("Chiudi avviso"));
        close.ToolTip = L.T("Chiudi");
        Grid header = new() { Margin = new Thickness(4, 0, 0, 0) };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition());
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(kind, 1);
        Grid.SetColumn(time, 2);
        Grid.SetColumn(close, 4);
        header.Children.Add(mark);
        header.Children.Add(kind);
        header.Children.Add(time);

        TextBlock head = new()
        {
            Text = title, FontSize = 13, FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, MaxHeight = 36
        };
        head.SetResourceReference(TextBlock.ForegroundProperty, "Label");
        TextBlock words = new()
        {
            Text = text, FontSize = 12.5, Margin = new Thickness(0, 2, 0, 0),
            Visibility = string.IsNullOrWhiteSpace(text) ? Visibility.Collapsed : Visibility.Visible,
            TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, MaxHeight = sticky || seconds > 0 ? 170 : 68
        };
        words.SetResourceReference(TextBlock.ForegroundProperty, "LabelSecondary");
        StackPanel body = new() { Margin = new Thickness(4, 2, 4, 4), Children = { head, words } };
        StackPanel content = new() { Children = { header } };
        Border card = new()
        {
            Padding = new Thickness(8, 5, 8, 6), CornerRadius = new CornerRadius(10),
            Width = 340, Margin = new Thickness(0, 0, 0, 8), BorderThickness = new Thickness(1), Child = content,
            Effect = new DropShadowEffect { BlurRadius = 12, ShadowDepth = 3, Direction = 270, Opacity = 0.14, Color = Colors.Black }
        };
        card.SetResourceReference(Border.BackgroundProperty, "BgElevated");
        card.SetResourceReference(Border.BorderBrushProperty, "Separator");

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
            if (card.ContextMenu is { } menu) menu.IsOpen = false;
        }

        void Remove()
        {
            if (!gone) Stop();
            card.BeginAnimation(UIElement.OpacityProperty, null);
            _active.RemoveAll(n => n.Card == card);
            host.Children.Remove(card);
            RetryPending();
        }

        // Un'azione può ritirare questo stesso avviso o aprirne un altro anche prima di tornare.
        void Finish(Action? run = null)
        {
            if (gone) return;
            Stop();
            if (Motion.Still)
            {
                Remove();
            }
            else
            {
                var fade = Motion.Slide(card.Opacity, 0, 140, Motion.Ease());
                fade.Completed += (_, _) => Remove();
                card.BeginAnimation(UIElement.OpacityProperty, fade);
            }
            run?.Invoke();
            closed?.Invoke();
        }

        // Tre bersagli distinti: nessun clic sul menu o sulla X può aprire l'evento.
        if (more is { Count: > 0 } && !choices)
        {
            Button actions = new()
            {
                Style = (Style)app.FindResource("Toolbtn"), Focusable = true, Content = L.T("Azioni ▾"), FontSize = 12,
                FontWeight = FontWeights.SemiBold, Padding = new Thickness(7, 0, 7, 0)
            };
            AutomationProperties.SetName(actions, L.T("Azioni"));
            Grid.SetColumn(actions, 3);
            header.Children.Add(actions);
            ContextMenu menu = new() { Placement = PlacementMode.Top, PlacementTarget = actions };
            foreach (ToastAction choice in more)
            {
                MenuItem item = new() { Header = choice.Label };
                item.Click += (_, _) => Finish(choice.Run);
                menu.Items.Add(item);
            }
            card.ContextMenu = menu;
            actions.Click += (_, _) => { if (!gone) menu.IsOpen = true; };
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
                Style = (Style)app.FindResource("Toolbtn"), Focusable = true, Content = body, Height = double.NaN, Padding = new Thickness(0),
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
            foreach (ToastAction choice in more)
            {
                Button answer = new()
                {
                    Style = (Style)app.FindResource("SoftBtn"), Focusable = true, Content = choice.Label, FontSize = 12, Height = 28,
                    Padding = new Thickness(11, 0, 11, 0), Margin = new Thickness(0, 0, 6, 4)
                };
                answer.Click += (_, _) => Finish(choice.Run);
                answers.Children.Add(answer);
            }
            content.Children.Add(answers);
        }

        _active.Insert(0, notice);
        host.Children.Insert(0, card);
        if (!Motion.Still) card.BeginAnimation(UIElement.OpacityProperty, Motion.Slide(0, 1, 180, Motion.Ease()));
        card.MouseLeave += (_, _) => UpdateTimer();
        card.IsKeyboardFocusWithinChanged += (_, _) => UpdateTimer();
        if (!sticky)
        {
            timer.Tick += (_, _) => { if (notice.InUse) timer.Stop(); else Finish(); };
            card.MouseEnter += (_, _) => timer.Stop();
            UpdateTimer();
        }
    }
}