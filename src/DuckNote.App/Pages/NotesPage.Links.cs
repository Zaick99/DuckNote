using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using DuckNote.App.Editor;
using DuckNote.App.Ui;
using DuckNote.Notes.Calendar;
using DuckNote.Notes.Notebook;

namespace DuckNote.App.Pages;

/// <summary>
/// I collegamenti interni della nota (vedi <see cref="SheetLinks"/>): una riga che diventa
/// un'attivita' del calendario, un foglio che ne cita un altro, e sotto il titolo chi cita il
/// foglio aperto e quali suoi riferimenti non portano piu' da nessuna parte.
/// </summary>
public partial class NotesPage
{
    /// <summary>Un collegamento a un'attivita' (Ctrl+clic su una riga): la sua voce nel calendario.</summary>
    public event Action<string>? TaskWanted;

    private static IReadOnlyList<(string Label, DateOnly Day)> TaskDays()
    {
        DateOnly today = DateOnly.FromDateTime(DateTime.Now);
        return [(L.T("Oggi"), today), (L.T("Domani"), today.AddDays(1)), (L.T("Fra una settimana"), today.AddDays(7))];
    }

    /// <summary>La riga del cursore, se se ne puo' fare un'attivita' (testo, fuori dal codice).</summary>
    private Paragraph? TaskRow()
    {
        Paragraph? row = Editor.CaretPosition.Paragraph;
        return row is not null && Looks.Of(row) != Look.Code && Doc.LineOf(row)[Looks.MarkLength(row)..].Trim().Length > 0 ? row : null;
    }

    /// <summary>Il destro: farne un'attivita', ricollegarla, collegare un foglio (MenuTask, MenuRelink, MenuSheetLink).</summary>
    private void DressLinkMenu()
    {
        MenuTask.Items.Clear();
        MenuRelink.Items.Clear();
        MenuSheetLink.Items.Clear();

        bool can = !Editor.IsReadOnly && _sheet is not null && !_ws.IsLocked && !_ws.IsDamaged;
        Paragraph? row = can ? TaskRow() : null;
        bool linked = row is not null && Doc.LinksIn(row.Inlines).Any(link => SheetLinks.TaskOf(link) is { } id && _ws.TaskById(id) is not null);

        if (row is not null && !linked && _sheet is { } sheet)
        {
            foreach ((string label, DateOnly day) in TaskDays())
            {
                MenuItem when = new() { Header = $"{label} ({day.ToString("dd/MM", CultureInfo.InvariantCulture)})" };
                when.Click += (_, _) => CreateTask(sheet, row, day);
                MenuTask.Items.Add(when);
            }

            foreach (AgendaItem orphan in Orphans(sheet).Take(15))
            {
                MenuItem back = new() { Header = $"{orphan.Title} · {orphan.Date.ToString("dd/MM", CultureInfo.InvariantCulture)}" };
                back.Click += (_, _) =>
                {
                    if (LinkRow(row, SheetLinks.ToTask(orphan.Id)))
                    {
                        _ws.Say(L.F($"Riga ricollegata a «{orphan.Title}»."));
                    }
                };
                MenuRelink.Items.Add(back);
            }
        }

        if (can && _sheet is { } current && Looks.Of(Editor.CaretPosition.Paragraph) != Look.Code)
        {
            foreach (NoteVolume volume in _ws.Book.Volumes)
            {
                List<Sheet> sheets = [.. _ws.Book.SheetsOf(volume).Where(other => other.Id != current.Id)];

                if (sheets.Count == 0)
                {
                    continue;
                }

                MenuItem shelf = new() { Header = volume.Title };

                foreach (Sheet target in sheets.Take(40))
                {
                    MenuItem item = new() { Header = target.Title };
                    item.Click += (_, _) => LinkSheet(target);
                    shelf.Items.Add(item);
                }

                MenuSheetLink.Items.Add(shelf);
            }
        }

        MenuTask.Visibility = MenuTask.Items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        MenuRelink.Visibility = MenuRelink.Items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        MenuSheetLink.Visibility = MenuSheetLink.Items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        MenuLinkSep.Visibility = MenuTask.Visibility == Visibility.Visible || MenuSheetLink.Visibility == Visibility.Visible
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    /// <summary>Tutta la riga (dopo il suo segno) diventa il collegamento.</summary>
    private bool LinkRow(Paragraph row, string href)
    {
        TextPointer start = Looks.HasMarkRun(row) && row.Inlines.FirstInline is { } mark ? mark.ElementEnd : row.ContentStart;

        try
        {
            _ = new Hyperlink(start, row.ContentEnd) { NavigateUri = new Uri(href) };
            return true;
        }
        catch (Exception problem) when (problem is InvalidOperationException or ArgumentException)
        {
            // una riga con un altro collegamento o un riquadro dentro non si avvolge
            _ws.Say(L.T("Questa riga ha già un collegamento o un riquadro: l'attività è nel calendario, ma la riga non la indica."));
            return false;
        }
    }

    private void CreateTask(Sheet sheet, Paragraph row, DateOnly day)
    {
        if (_ws.AddRowTask(sheet.Id, Doc.LineOf(row), day) is not { } item)
        {
            return;
        }

        LinkRow(row, SheetLinks.ToTask(item.Id));
        _ws.Say(L.F($"Attività «{item.Title}» nel calendario per il {day.ToString("dd/MM", CultureInfo.InvariantCulture)}: Ctrl+clic sulla riga la apre."));
        ShowCited();
    }

    private void LinkSheet(Sheet target)
    {
        Uri href = new(SheetLinks.ToSheet(target.Id));

        try
        {
            if (!Editor.Selection.IsEmpty)
            {
                _ = new Hyperlink(Editor.Selection.Start, Editor.Selection.End) { NavigateUri = href };
            }
            else
            {
                Hyperlink link = new(new Run(target.Title), Editor.CaretPosition) { NavigateUri = href };
                Editor.CaretPosition = link.ElementEnd;
            }

            _ws.Say(L.F($"Collegato a «{target.Title}»: Ctrl+clic lo apre, anche se lo rinomini o lo sposti."));
        }
        catch (Exception problem) when (problem is InvalidOperationException or ArgumentException)
        {
            _ws.Say(L.T("Qui non si può mettere un collegamento (dentro un altro collegamento o un riquadro)."));
        }
    }

    /// <summary>Le attivita' nate da righe di questo foglio che non hanno piu' la loro riga.</summary>
    private List<AgendaItem> Orphans(Sheet sheet)
    {
        HashSet<string> links = new(sheet.Links, StringComparer.Ordinal);
        return [.. _ws.RowTasks(sheet.Id).Where(item => !links.Contains(SheetLinks.ToTask(item.Id)))];
    }

    /// <summary>Un collegamento interno aperto (Ctrl+clic): il foglio, o la voce del calendario. Torna false se non e' interno.</summary>
    private bool OpenInternal(string href)
    {
        if (SheetLinks.SheetOf(href) is { } sheetId)
        {
            if (_ws.Book.ById(sheetId) is null)
            {
                _ws.Say(L.T("Riferimento interrotto: la pagina non c'è più nella nota (se è stata tolta, è nel Cestino)."));
            }
            else
            {
                ShowSheet(sheetId);
            }

            return true;
        }

        if (SheetLinks.TaskOf(href) is { } taskId)
        {
            if (_ws.TaskById(taskId) is null)
            {
                _ws.Say(L.T("Riferimento interrotto: l'attività non c'è più nel calendario."));
            }
            else
            {
                TaskWanted?.Invoke(taskId);
            }

            return true;
        }

        return false;
    }

    /// <summary>Dalla palette: la ricerca nel foglio aperto, con le parole cercate, sulla prima.</summary>
    public bool FindInSheet(string text)
    {
        // com'e' scritto nella pagina; se nel testo non c'e' (trovata per il nome), niente da evidenziare
        if (DuckNote.Notes.Search.WordSearch.Term(_sheet?.Text, text) is not { Length: > 0 } term)
        {
            return false;
        }

        FindBox.Text = term;
        _finding = true;
        DuckNote.App.Ui.Fx.SlideVisible(FindBar, true, -14);
        Search(jump: true);
        return true;
    }

    public void NewSheet() => OnAddPage(this, new RoutedEventArgs());

    public void NewBook() => OnAddBook(this, new RoutedEventArgs());

    /// <summary>Dal calendario: il foglio dell'attivita', col cursore sulla sua riga.</summary>
    public void ShowRow(string itemId)
    {
        if (_ws.TaskById(itemId) is not { Row: true } item)
        {
            return;
        }

        string href = SheetLinks.ToTask(itemId);
        Sheet? sheet = _ws.Book.ById(item.Sheet) ?? _ws.Book.Sheets.FirstOrDefault(other => other.Links.Contains(href));

        if (sheet is null)
        {
            _ws.Say(L.T("La pagina dell'attività non c'è più nella nota (se è stata tolta, è nel Cestino)."));
            return;
        }

        ShowSheet(sheet.Id);

        Hyperlink? link = Doc.Deep(sheet.Document.Blocks).OfType<Paragraph>()
            .SelectMany(row => Hyperlinks(row.Inlines))
            .FirstOrDefault(one => one.NavigateUri?.OriginalString == href);

        if (link is null)
        {
            _ws.Say(L.T("La riga dell'attività non c'è più nella pagina: l'attività resta. Per ricollegarla: tasto destro su una riga › Ricollega a un'attività."));
            return;
        }

        Editor.CaretPosition = link.ContentStart;
        link.BringIntoView();
        Editor.Focus();
    }

    private static IEnumerable<Hyperlink> Hyperlinks(InlineCollection inlines)
    {
        foreach (Inline inline in inlines)
        {
            if (inline is Hyperlink link)
            {
                yield return link;
            }

            if (inline is Span span)
            {
                foreach (Hyperlink inner in Hyperlinks(span.Inlines))
                {
                    yield return inner;
                }
            }
        }
    }

    /// <summary>Sotto il titolo: i controlli sospesi, chi cita il foglio aperto, e i suoi riferimenti interrotti.</summary>
    private void ShowCited()
    {
        CitedList.Children.Clear();

        if (_sheet is not { } sheet || _ws.IsLocked)
        {
            CitedBar.Visibility = Visibility.Collapsed;
            return;
        }

        Dictionary<string, List<string>> cited = SheetLinks.CitedBy(_ws.Book.Sheets.Select(other => (other.Id, (IEnumerable<string>)other.Links)));
        List<Sheet> from = cited.TryGetValue(sheet.Id, out List<string>? ids) ? [.. ids.Select(_ws.Book.ById).OfType<Sheet>()] : [];
        IReadOnlyList<string> broken = SheetLinks.Broken(sheet.Links, id => _ws.Book.ById(id) is not null, id => _ws.TaskById(id) is not null);
        int orphans = Orphans(sheet).Count;

        if (_ws.IsQuiet(sheet.Id))
        {
            CitedList.Children.Add(Caption(L.T("Controlli di rete sospesi"), "LabelTertiary"));
            Button resume = new()
            {
                Style = (Style)FindResource("Toolbtn"),
                Height = 22,
                Padding = new Thickness(6, 0, 6, 0),
                Margin = new Thickness(0, 0, 10, 0),
                ToolTip = L.T("DuckNote torna a controllare gli indirizzi scritti in questa pagina"),
                Content = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Children =
                    {
                        new TextBlock { Text = "\uE768", Style = (Style)FindResource("Icon"), FontSize = 10, VerticalAlignment = VerticalAlignment.Center },
                        new TextBlock { Text = L.In("controlli", "Riprendi"), FontSize = 12, Margin = new Thickness(4, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center }
                    }
                }
            };
            resume.Click += (_, _) => Quieten(sheet, false);
            CitedList.Children.Add(resume);
        }

        if (from.Count > 0)
        {
            CitedList.Children.Add(Caption(L.T("Citato da"), "LabelTertiary"));

            foreach (Sheet other in from.Take(6))
            {
                Button chip = new()
                {
                    Style = (Style)FindResource("Toolbtn"),
                    Height = 22,
                    Padding = new Thickness(6, 0, 6, 0),
                    ToolTip = L.F($"Apri «{other.Title}»"),
                    Content = new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        Children =
                        {
                            new TextBlock { Text = "\uE8A5", Style = (Style)FindResource("Icon"), FontSize = 10, VerticalAlignment = VerticalAlignment.Center },
                            new TextBlock { Text = other.Title, FontSize = 12, MaxWidth = 200, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(4, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center }
                        }
                    }
                };
                chip.Click += (_, _) => ShowSheet(other.Id);
                CitedList.Children.Add(chip);
            }

            if (from.Count > 6)
            {
                CitedList.Children.Add(Caption(L.F($"e altri {from.Count - 6}"), "LabelTertiary"));
            }
        }

        if (broken.Count > 0)
        {
            TextBlock gone = Caption(broken.Count == 1 ? L.T("1 riferimento interrotto") : L.F($"{broken.Count} riferimenti interrotti"), "Orange");
            gone.ToolTip = L.T("Collegamenti a pagine o attività che non ci sono più: il testo resta, il collegamento non porta da nessuna parte");
            CitedList.Children.Add(gone);
        }

        if (orphans > 0)
        {
            TextBlock lost = Caption(orphans == 1 ? L.T("1 attività senza la sua riga") : L.F($"{orphans} attività senza la loro riga"), "Orange");
            lost.ToolTip = L.T("Tasto destro su una riga › Ricollega a un'attività");
            CitedList.Children.Add(lost);
        }

        Fx.Appear(CitedBar, CitedList.Children.Count > 0, 0, 240);
    }

    private static TextBlock Caption(string text, string tone)
    {
        TextBlock caption = new() { Text = text, FontSize = 11.5, Margin = new Thickness(2, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
        caption.SetResourceReference(TextBlock.ForegroundProperty, tone);
        return caption;
    }
}
