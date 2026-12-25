using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using DuckNote.Desktop.Ui;
using DuckNote.Notes.Charts;
using DuckNote.Notes.Links;

namespace DuckNote.Desktop.Views;

/// <summary>La base dei dialoghi di DuckNote: una scheda col titolo, un corpo e i pulsanti in fondo.</summary>
internal static class Dialog
{
    public static Window Make(string title, double width)
    {
        Window window = new()
        {
            Title = title,
            Width = width,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            FontSize = 12.5
        };
        window.Bind(Window.BackgroundProperty, window.GetResourceObservable("BgElevated"));
        window.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                window.Close();
                e.Handled = true;
            }
        };
        return window;
    }

    public static ControlTheme? Theme(string key) => Themes.Of(key);

    public static TextBlock Heading(string text) => Tinted(new TextBlock { Text = text, FontSize = 15, FontWeight = FontWeight.Bold }, "Label");

    public static TextBlock Caption(string text) =>
        Tinted(new TextBlock { Text = text, FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) }, "LabelTertiary");

    public static TextBlock Label(string text) =>
        Tinted(new TextBlock { Text = text, FontSize = 11, FontWeight = FontWeight.SemiBold, Margin = new Thickness(2, 14, 0, 5) }, "LabelTertiary");

    public static T Tinted<T>(T block, string token) where T : TextBlock
    {
        block.Bind(TextBlock.ForegroundProperty, block.GetResourceObservable(token));
        return block;
    }

    public static Button Button(string text, string theme, Action click)
    {
        Button button = new() { Content = text, Theme = Theme(theme), MinWidth = 90 };
        button.Click += (_, _) => click();
        return button;
    }

    /// <summary>La risposta che risponde anche a Invio. Quelle che cancellano qualcosa no: Invio si preme senza leggere.</summary>
    public static Button Default(string text, Action click)
    {
        Button button = Button(text, "Primary", click);
        button.IsDefault = true;
        return button;
    }

    public static StackPanel Buttons(params Control[] buttons)
    {
        StackPanel row = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8, Margin = new Thickness(0, 20, 0, 0) };
        row.Children.AddRange(buttons);
        return row;
    }
}

/// <summary>Messaggi e domande sì/no.</summary>
public static class Message
{
    /// <summary>Una finestra con un messaggio sola (quando la finestra principale non c'e').</summary>
    public static Window Window(string title, string text, Action closed)
    {
        Window window = Dialog.Make(title, 420);
        window.ShowInTaskbar = true;
        window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        window.Content = new StackPanel
        {
            Margin = new Thickness(24, 22),
            Children =
            {
                Dialog.Heading(title),
                Dialog.Caption(text),
                Dialog.Buttons(Dialog.Default(L.T("Chiudi"), window.Close))
            }
        };
        window.Closed += (_, _) => closed();
        return window;
    }

    public static async Task<bool> Ask(Window? owner, string title, string text, string confirm, bool danger = false)
    {
        bool answer = false;
        Window window = Dialog.Make(title, 420);
        window.Content = new StackPanel
        {
            Margin = new Thickness(24, 22),
            Children =
            {
                Dialog.Heading(title),
                Dialog.Caption(text),
                Dialog.Buttons(
                    Dialog.Button(L.T("Annulla"), "Quiet", window.Close),
                    danger ? Dialog.Button(confirm, "Danger", Confirm) : Dialog.Default(confirm, Confirm))
            }
        };

        if (owner is { IsVisible: true })
        {
            await window.ShowDialog(owner);
        }
        else
        {
            TaskCompletionSource closed = new();
            window.Closed += (_, _) => closed.TrySetResult();
            window.Show();
            await closed.Task;
        }

        return answer;

        void Confirm()
        {
            answer = true;
            window.Close();
        }
    }

    public static async Task Tell(Window? owner, string title, string text)
    {
        Window window = Dialog.Make(title, 420);
        window.Content = new StackPanel
        {
            Margin = new Thickness(24, 22),
            Children = { Dialog.Heading(title), Dialog.Caption(text), Dialog.Buttons(Dialog.Default(L.T("Va bene"), window.Close)) }
        };

        if (owner is { IsVisible: true })
        {
            await window.ShowDialog(owner);
        }
    }
}

/// <summary>Cosa ha scelto la finestra del collegamento.</summary>
public sealed record LinkChoice(string Address, string Text, bool Removed);

/// <summary>
/// Il collegamento: il testo da un lato, l'indirizzo dall'altro, e il modo di toglierlo che
/// lascia il testo dov'e'. Si accettano solo http, https e mailto.
/// </summary>
public static class LinkDialog
{
    public static async Task<LinkChoice?> Ask(Window? owner, string shown, string address)
    {
        if (owner is null)
        {
            return null;
        }

        LinkChoice? choice = null;
        bool editing = address.Length > 0;
        Window window = Dialog.Make(editing ? L.T("Modifica il collegamento") : L.T("Aggiungi un collegamento"), 460);

        TextBox text = new() { Text = shown, PlaceholderText = L.T("Il testo da mostrare nella nota"), IsReadOnly = shown.Length > 0 };
        TextBox url = new() { Text = address, PlaceholderText = L.T("https://example.com oppure nome@example.com") };
        TextBlock problem = Dialog.Tinted(new TextBlock { FontSize = 11.5, TextWrapping = TextWrapping.Wrap, IsVisible = false, Margin = new Thickness(2, 6, 0, 0) }, "Red");

        void Save()
        {
            if (!text.IsReadOnly && (text.Text ?? string.Empty).Trim().Length == 0)
            {
                problem.Text = L.T("Scrivi il testo da mostrare nella nota.");
                Motion.Appear(problem);
                text.Focus();
                return;
            }

            if (WebAddress.Parse(url.Text) is not { } parsed)
            {
                problem.Text = (url.Text ?? string.Empty).Trim().Length == 0
                    ? L.T("Scrivi un indirizzo, oppure togli il collegamento.")
                    : L.T("Indirizzo non valido: si accettano http, https e mailto.");
                Motion.Appear(problem);
                url.Classes.Add("error");
                url.Focus();
                return;
            }

            choice = new LinkChoice(parsed.ToString(), (text.Text ?? string.Empty).Trim(), Removed: false);
            window.Close();
        }

        url.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                Save();
                e.Handled = true;
            }
        };

        List<Control> buttons = [];

        if (editing)
        {
            Button remove = Dialog.Button(L.T("Togli il collegamento"), "Quiet", () =>
            {
                choice = new LinkChoice(string.Empty, shown, Removed: true);
                window.Close();
            });
            remove.HorizontalAlignment = HorizontalAlignment.Left;
            buttons.Add(remove);
        }

        buttons.Add(Dialog.Button(L.T("Annulla"), "Quiet", window.Close));
        buttons.Add(Dialog.Button(L.T("Salva"), "Primary", Save));

        window.Content = new StackPanel
        {
            Margin = new Thickness(24, 22),
            Children =
            {
                Dialog.Heading(window.Title ?? string.Empty),
                Dialog.Caption(text.IsReadOnly ? L.T("Il collegamento si appoggia al testo scelto.") : L.T("Niente di selezionato: scrivi il testo da mostrare e il suo indirizzo.")),
                Dialog.Label(L.T("TESTO")), text,
                Dialog.Label(L.T("INDIRIZZO")), url,
                problem,
                Dialog.Caption(OperatingSystem.IsMacOS()
                    ? L.T("Senza schema viene aggiunto https://. Nella nota si apre con ⌘+clic.")
                    : L.T("Senza schema viene aggiunto https://. Nella nota si apre con Ctrl+clic.")),
                Dialog.Buttons([.. buttons])
            }
        };

        window.Opened += (_, _) => (text.IsReadOnly ? url : text).Focus();
        await window.ShowDialog(owner);
        return choice;
    }
}
