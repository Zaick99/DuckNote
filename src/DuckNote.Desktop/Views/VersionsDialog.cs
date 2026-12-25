using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using DuckNote.Desktop.Ui;
using DuckNote.Notes.Library;
using DuckNote.Notes.Notebook;
using DuckNote.Notes.Sheets;

namespace DuckNote.Desktop.Views;

/// <summary>
/// Le versioni precedenti di una pagina: a sinistra quando, a destra il testo com'era, con in
/// arancio le righe che adesso non ci sono. Si torna a una versione (quella di adesso si tiene) o
/// la si apre come pagina nuova, accanto.
/// </summary>
internal static class VersionsDialog
{
    public static async Task Open(Window? owner, Workspace ws, string page)
    {
        if (owner is null || ws.IsLocked)
        {
            return;
        }

        IReadOnlyList<PageVersion> versions = await ws.Versions(page);
        string title = PageIds.Title(ws.Book.ById(page)?.Name ?? versions.FirstOrDefault()?.Name);

        if (versions.Count == 0)
        {
            await Message.Tell(owner, L.F($"«{title}» non ha ancora versioni precedenti"), L.T("Mentre scrivi DuckNote ne tiene una ogni dieci minuti, per 30 giorni, nella cartella dei libri."));
            return;
        }

        Window window = Dialog.Make(L.F($"Versioni di «{title}»"), 780);
        SheetDoc? now = ws.Book.ById(page)?.Doc;
        TrashedPage? chosen = null;
        PageVersion? at = null;
        int asked = 0;

        ListBox list = new() { Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(6), SelectionMode = SelectionMode.Single };
        Avalonia.Automation.AutomationProperties.SetName(list, L.T("Versioni"));
        TextBlock what = Dialog.Tinted(new TextBlock { FontSize = 11.5, Margin = new Thickness(14, 10, 14, 6), TextWrapping = TextWrapping.Wrap }, "LabelSecondary");
        StackPanel text = new() { Margin = new Thickness(14, 0, 14, 14) };
        ScrollViewer reading = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = text };

        Button back = Dialog.Button(L.T("Torna a questa versione"), "Primary", async () => await Take(beside: false));
        Button beside = Dialog.Button(L.T("Apri come pagina nuova"), "Soft", async () => await Take(beside: true));
        back.IsEnabled = beside.IsEnabled = false;

        foreach (PageVersion version in versions)
        {
            StackPanel entry = new()
            {
                Spacing = 1,
                Children =
                {
                    Dialog.Tinted(new TextBlock { Text = VersionText.When(version.When, DateTime.Now), FontSize = 12.5, FontWeight = FontWeight.Medium }, "Label"),
                    Dialog.Tinted(new TextBlock { Text = VersionText.Why(version.Reason), FontSize = 11, TextWrapping = TextWrapping.Wrap }, "LabelTertiary")
                }
            };
            list.Items.Add(new ListBoxItem { Content = entry, Tag = version, Padding = new Thickness(10, 7), CornerRadius = new CornerRadius(8) });
        }

        list.SelectionChanged += async (_, _) =>
        {
            if ((list.SelectedItem as ListBoxItem)?.Tag is not PageVersion version)
            {
                return;
            }

            int turn = ++asked;
            TrashedPage? old = await ws.Version(page, version.Key);

            // si e' gia' passati a un'altra
            if (turn != asked)
            {
                return;
            }

            chosen = old;
            at = version;
            text.Children.Clear();
            reading.Offset = default;

            if (old is null)
            {
                what.Text = L.T("Questa versione non si legge.");
                back.IsEnabled = beside.IsEnabled = false;
                return;
            }

            VersionView view = VersionText.Compare(SheetXaml.Read(old.Xaml), now);
            what.Text = view.Summary;
            back.IsEnabled = !view.Same;
            beside.IsEnabled = true;

            foreach (VersionLine line in view.Lines)
            {
                text.Children.Add(Line(line));
            }

            if (view.Cut)
            {
                text.Children.Add(Dialog.Caption(L.T("Il resto della pagina non è mostrato, ma c'è tutto.")));
            }

            Motion.Arrive(text);
        };

        Grid panes = new() { ColumnDefinitions = new ColumnDefinitions("236,*"), Height = 400 };
        Border left = new() { BorderThickness = new Thickness(0, 0, 1, 0), Child = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = list } };
        left.Bind(Border.BorderBrushProperty, left.GetResourceObservable("Separator"));
        DockPanel right = new();
        DockPanel.SetDock(what, Dock.Top);
        right.Children.Add(what);
        right.Children.Add(reading);
        Grid.SetColumn(right, 1);
        panes.Children.Add(left);
        panes.Children.Add(right);

        Border frame = new() { CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), ClipToBounds = true, Margin = new Thickness(0, 14, 0, 0), Child = panes };
        frame.Bind(Border.BackgroundProperty, frame.GetResourceObservable("BgContent"));
        frame.Bind(Border.BorderBrushProperty, frame.GetResourceObservable("Separator"));

        window.Content = new StackPanel
        {
            Margin = new Thickness(24, 22),
            Children =
            {
                Dialog.Heading(window.Title ?? string.Empty),
                Dialog.Caption(L.T("In arancio le righe che adesso non ci sono. Tornando indietro, la pagina di adesso resta fra le versioni.")),
                frame,
                Dialog.Buttons(Dialog.Button(L.T("Chiudi"), "Quiet", window.Close), beside, back)
            }
        };
        window.Opened += (_, _) =>
        {
            list.SelectedIndex = 0;
            list.Focus();
        };
        await window.ShowDialog(owner);

        async Task Take(bool beside)
        {
            if (chosen is not { } old || at is not { } version)
            {
                return;
            }

            chosen = null;
            window.Close();

            if (await ws.PutBack(page, old, beside, version.When))
            {
                ws.Say(beside ? L.T("La versione è una pagina nuova, accanto a quella di adesso.") : L.F($"La pagina è di nuovo quella di {VersionText.When(version.When, DateTime.Now)}."));
            }
        }
    }

    private static Control Line(VersionLine line)
    {
        (double size, FontWeight weight) = line.Kind switch
        {
            LineKind.Heading1 => (16.0, FontWeight.Bold),
            LineKind.Heading2 => (14.5, FontWeight.Bold),
            LineKind.Heading3 => (13.0, FontWeight.SemiBold),
            _ => (12.5, FontWeight.Normal)
        };
        string mark = line.Kind switch
        {
            LineKind.Bullet => "•  ",
            LineKind.Number => "–  ",
            LineKind.Todo => line.Done ? "☑  " : "☐  ",
            LineKind.Quote => "›  ",
            _ => string.Empty
        };
        TextBlock text = Dialog.Tinted(new TextBlock { Text = mark + line.Text, FontSize = size, FontWeight = weight, TextWrapping = TextWrapping.Wrap }, "Label");

        if (line.Kind == LineKind.Code)
        {
            text.Bind(TextBlock.FontFamilyProperty, text.GetResourceObservable("Mono"));
        }

        Border row = new() { CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 2), Margin = new Thickness(-8, 0, -8, 0), Child = text };

        if (line.Gone)
        {
            row.Bind(Border.BackgroundProperty, row.GetResourceObservable("AccentSoft"));
            Avalonia.Automation.AutomationProperties.SetHelpText(row, L.T("Adesso non c'è"));
        }

        return row;
    }
}
