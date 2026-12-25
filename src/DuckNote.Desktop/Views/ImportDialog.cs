using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using DuckNote.Desktop.Ui;
using DuckNote.Notes.Notebook;

namespace DuckNote.Desktop.Views;

/// <summary>
/// L'anteprima di un'importazione da Markdown (vedi <see cref="ImportPlan"/>): i libri e i fogli
/// trovati, da togliere o tenere, dove vanno, cosa non si e' tradotto alla lettera, e se
/// controllare in rete gli indirizzi scritti. Nella nota entra qualcosa solo con «Importa».
/// </summary>
internal static class ImportDialog
{
    /// <summary>Mostra l'anteprima; vero se si importa (le scelte sono nel piano).</summary>
    public static async Task<bool> Ask(Window? owner, ImportPlan plan, string name, IReadOnlyList<NoteVolume> volumes, string? current)
    {
        if (owner is null)
        {
            return false;
        }

        bool answer = false;
        bool syncing = false;
        Window window = Dialog.Make(L.F($"Importa «{name}»"), 540);
        List<(CheckBox Box, ImportedBook Book)> books = [];
        List<(CheckBox Box, ImportedPage Page)> pages = [];
        TextBlock checkNote = Dialog.Caption(string.Empty);
        Button go = Dialog.Button(plan.Action, "Primary", () => { answer = true; window.Close(); });
        go.IsDefault = true;
        StackPanel list = new() { Margin = new Thickness(12, 6, 12, 10) };
        Grid checks = new() { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 14, 0, 0) };

        // le caselle dei libri, il pulsante e gli indirizzi seguono ogni scelta
        void Choose(Action change)
        {
            if (syncing)
            {
                return;
            }

            syncing = true;
            change();

            foreach ((CheckBox box, ImportedBook book) in books)
            {
                box.IsChecked = plan.StateOf(book);
            }

            foreach ((CheckBox box, ImportedPage page) in pages)
            {
                box.IsChecked = plan.IsChosen(page);
            }

            go.Content = plan.Action;
            go.IsEnabled = plan.Count > 0;
            checkNote.Text = plan.CheckNote;
            checks.IsVisible = plan.Hosts > 0;
            syncing = false;
        }

        foreach (ImportedBook book in plan.Import.Books)
        {
            CheckBox whole = new() { Content = Line(book.Name, 12.5, "Label", FontWeight.SemiBold), Margin = new Thickness(0, 6, 0, 0) };
            whole.Click += (_, _) => Choose(() => plan.Choose(book, whole.IsChecked == true));
            books.Add((whole, book));
            list.Children.Add(whole);

            foreach (ImportedPage page in book.Pages)
            {
                StackPanel text = new() { MaxWidth = 410, Children = { Line(page.Name, 12.5, "Label") } };

                if (page.Preview.Length > 0)
                {
                    text.Children.Add(Line(page.Preview, 11, "LabelTertiary"));
                }

                CheckBox box = new() { Content = text, Margin = new Thickness(20, 1, 0, 1) };
                box.Click += (_, _) => Choose(() => plan.Choose(page, box.IsChecked == true));
                Avalonia.Automation.AutomationProperties.SetName(box, page.Name);
                pages.Add((box, page));
                list.Children.Add(box);
            }
        }

        Border frame = new()
        {
            CornerRadius = new CornerRadius(12),
            BorderThickness = new Thickness(1),
            ClipToBounds = true,
            Margin = new Thickness(0, 14, 0, 0),
            Child = new ScrollViewer { MaxHeight = 280, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = list }
        };
        frame.Bind(Border.BackgroundProperty, frame.GetResourceObservable("BgContent"));
        frame.Bind(Border.BorderBrushProperty, frame.GetResourceObservable("Separator"));
        StackPanel body = new() { Margin = new Thickness(24, 22), Children = { Dialog.Heading(window.Title ?? string.Empty), Dialog.Caption(plan.Summary), frame } };

        if (plan.CanChooseBook && volumes.Count > 0)
        {
            ComboBox where = new() { MinWidth = 220, HorizontalAlignment = HorizontalAlignment.Right };
            where.Items.Add(new ComboBoxItem { Content = new TextBlock { Text = L.F($"Un libro nuovo: «{plan.Import.Books[0].Name}»") } });

            foreach (NoteVolume volume in volumes)
            {
                where.Items.Add(new ComboBoxItem { Content = new TextBlock { Text = volume.Title }, Tag = volume.Id });
            }

            where.SelectionChanged += (_, _) => plan.VolumeId = (where.SelectedItem as ComboBoxItem)?.Tag as string;
            where.SelectedIndex = current is null ? 0 : 1 + Math.Max(0, volumes.ToList().FindIndex(volume => volume.Id == current));
            Grid row = new() { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 14, 0, 0) };
            TextBlock label = Line(L.T("Dove vanno"), 12.5, "Label", FontWeight.SemiBold);
            label.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(where, 1);
            row.Children.Add(label);
            row.Children.Add(where);
            body.Children.Add(row);
        }

        OnOff check = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0) };
        check.IsCheckedChanged += (_, _) => plan.Check = check.IsChecked == true;
        Avalonia.Automation.AutomationProperties.SetName(check, L.T("Controlla in rete gli indirizzi"));
        Grid.SetColumn(check, 1);
        checks.Children.Add(new StackPanel { Children = { Line(L.T("Controlla in rete gli indirizzi"), 12.5, "Label", FontWeight.SemiBold), checkNote } });
        checks.Children.Add(check);
        body.Children.Add(checks);

        if (plan.Import.Notes.Count > 0)
        {
            StackPanel notes = new() { Spacing = 2 };

            foreach (string note in plan.Import.Notes)
            {
                TextBlock line = Line("·  " + note, 11.5, "LabelSecondary");
                line.TextWrapping = TextWrapping.Wrap;
                notes.Children.Add(line);
            }

            body.Children.Add(Dialog.Label(L.T("DA SAPERE")));
            body.Children.Add(new ScrollViewer { MaxHeight = 96, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = notes });
        }

        body.Children.Add(Dialog.Buttons(Dialog.Button(L.T("Annulla"), "Quiet", window.Close), go));
        window.Content = body;
        Choose(() => { });
        window.Opened += (_, _) => go.Focus();
        await window.ShowDialog(owner);
        return answer;
    }

    private static TextBlock Line(string text, double size, string tone, FontWeight weight = FontWeight.Normal) =>
        Dialog.Tinted(new TextBlock { Text = text, FontSize = size, FontWeight = weight, TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis }, tone);
}
