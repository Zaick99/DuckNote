using System.Globalization;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using DuckNote.Desktop.Notes;
using DuckNote.Desktop.Ui;
using DuckNote.Notes.Calendar;
using DuckNote.Notes.Notebook;
using DuckNote.Notes.Sheets;

namespace DuckNote.Desktop.Pages;

/// <summary>
/// I collegamenti interni della nota (vedi <see cref="SheetLinks"/>): una riga che diventa
/// un'attivita' del calendario, un foglio che ne cita un altro, e sotto il titolo chi cita il
/// foglio aperto e quali suoi riferimenti non portano piu' da nessuna parte.
/// </summary>
public sealed partial class NotesPage
{
    private readonly Border _cited = new() { IsVisible = false, Padding = new Thickness(14, 0, 14, 7) };
    private readonly WrapPanel _citedList = new() { Orientation = Orientation.Horizontal };

    private static string OpenClick => OperatingSystem.IsMacOS() ? "⌘+clic" : "Ctrl+clic";

    /// <summary>Un collegamento a un'attivita' (⌘+clic su una riga): la sua voce nel calendario.</summary>
    public event Action<string>? TaskWanted;

    private Control BuildCited()
    {
        _cited.Bind(Border.BackgroundProperty, _cited.GetResourceObservable("NotePaper"));
        _cited.Child = _citedList;
        DockPanel.SetDock(_cited, Dock.Top);
        return _cited;
    }

    private static IReadOnlyList<(string Label, DateOnly Day)> TaskDays()
    {
        DateOnly today = DateOnly.FromDateTime(DateTime.Now);
        return [(L.T("Oggi"), today), (L.T("Domani"), today.AddDays(1)), (L.T("Fra una settimana"), today.AddDays(7))];
    }

    /// <summary>Il destro su una riga: farne un'attivita', ricollegarla, collegare un foglio.</summary>
    private void AddLinkItems(ContextMenu menu, JsonNode message)
    {
        if (ReadOnly || _sheet is not { } sheet)
        {
            return;
        }

        JsonObject? row = message["row"] as JsonObject;
        string text = row?["text"]?.GetValue<string>() ?? string.Empty;
        List<string> rowLinks = row?["links"] is JsonArray found ? [.. found.Select(node => node?.GetValue<string>()).OfType<string>()] : [];
        bool linked = rowLinks.Any(link => SheetLinks.TaskOf(link) is { } id && _ws.TaskById(id) is not null);

        if (row is not null && text.Trim().Length > 0 && !linked)
        {
            MenuItem task = new() { Header = L.T("Crea attività da questa riga"), Icon = new Glyph { Kind = "calendar" } };

            foreach ((string label, DateOnly day) in TaskDays())
            {
                task.Items.Add(Item($"{label} ({day.ToString("dd/MM", CultureInfo.InvariantCulture)})", null, null, () => CreateTask(sheet, text, day)));
            }

            menu.Items.Add(task);

            List<AgendaItem> orphans = Orphans(sheet);

            if (orphans.Count > 0)
            {
                MenuItem relink = new() { Header = L.T("Ricollega a un'attività"), Icon = new Glyph { Kind = "link" } };

                foreach (AgendaItem orphan in orphans.Take(15))
                {
                    relink.Items.Add(Item($"{orphan.Title} · {orphan.Date.ToString("dd/MM", CultureInfo.InvariantCulture)}", null, null, () =>
                    {
                        Call($"dn.cmd('linkRow', {Js(SheetLinks.ToTask(orphan.Id))})");
                        _ws.Say(L.F($"Riga ricollegata a «{orphan.Title}»."));
                    }));
                }

                menu.Items.Add(relink);
            }
        }

        bool selection = message["selection"] is JsonValue chosen && chosen.GetValue<bool>();
        MenuItem toSheet = new() { Header = L.T("Collega a una pagina"), Icon = new Glyph { Kind = "note" } };

        foreach (NoteVolume volume in _ws.Book.Volumes)
        {
            List<Sheet> sheets = [.. _ws.Book.SheetsOf(volume).Where(other => other.Id != sheet.Id)];

            if (sheets.Count == 0)
            {
                continue;
            }

            MenuItem shelf = new() { Header = new TextBlock { Text = volume.Title } };

            foreach (Sheet target in sheets.Take(40))
            {
                shelf.Items.Add(Item(target.Title, null, null, () =>
                {
                    // con una selezione diventa collegamento lei; senza, si scrive il nome del foglio
                    object arg = selection
                        ? new { href = SheetLinks.ToSheet(target.Id) }
                        : new { href = SheetLinks.ToSheet(target.Id), text = target.Title };
                    Call($"dn.cmd('link', {Js(arg)})");
                    _ws.Say(L.F($"Collegato a «{target.Title}»: {OpenClick} lo apre, anche se lo rinomini o lo sposti."));
                }));
            }

            toSheet.Items.Add(shelf);
        }

        if (toSheet.Items.Count > 0)
        {
            menu.Items.Add(toSheet);
        }

        if (menu.Items.Count > 0 && menu.Items[^1] is not Separator)
        {
            menu.Items.Add(new Separator());
        }
    }

    private void CreateTask(Sheet sheet, string text, DateOnly day)
    {
        if (_ws.AddRowTask(sheet.Id, text, day) is not { } item)
        {
            return;
        }

        Call($"dn.cmd('linkRow', {Js(SheetLinks.ToTask(item.Id))})");
        _ws.Say(L.F($"Attività «{item.Title}» nel calendario per il {day.ToString("dd/MM", CultureInfo.InvariantCulture)}: {OpenClick} sulla riga la apre."));
    }

    /// <summary>Le attivita' nate da righe di questo foglio che non hanno piu' la loro riga.</summary>
    private List<AgendaItem> Orphans(Sheet sheet)
    {
        HashSet<string> links = new(sheet.Links, StringComparer.Ordinal);
        return [.. _ws.RowTasks(sheet.Id).Where(item => !links.Contains(SheetLinks.ToTask(item.Id)))];
    }

    /// <summary>Un collegamento interno aperto (⌘+clic): il foglio, o la voce del calendario. Torna false se non e' interno.</summary>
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
    public void FindInSheet(string text)
    {
        // com'e' scritto nella pagina; se nel testo non c'e' (trovata per il nome), niente da evidenziare
        if (DuckNote.Notes.Search.WordSearch.Term(_sheet?.Text, text) is { Length: > 0 } term)
        {
            Call($"dn.cmd('findText', {Js(term)})");
        }
        else
        {
            FocusText();
        }
    }

    public void NewBook() => AddBook();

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

        _open.Remove($"v:{sheet.VolumeId}");
        Wanted?.Invoke();
        Show(sheet);

        if (!sheet.Links.Contains(href))
        {
            _ws.Say(L.T("La riga dell'attività non c'è più nella pagina: l'attività resta. Per ricollegarla: tasto destro su una riga › Ricollega a un'attività."));
            return;
        }

        Call($"dn.cmd('reveal', {Js(href)})");
    }

    /// <summary>Sotto il titolo: i controlli sospesi, chi cita il foglio aperto, e i suoi riferimenti interrotti.</summary>
    private void ShowCited()
    {
        _citedList.Children.Clear();

        if (_sheet is not { } sheet || _ws.IsLocked)
        {
            _cited.IsVisible = false;
            return;
        }

        Dictionary<string, List<string>> cited = SheetLinks.CitedBy(_ws.Book.Sheets.Select(other => (other.Id, (IEnumerable<string>)other.Links)));
        List<Sheet> from = cited.TryGetValue(sheet.Id, out List<string>? ids) ? [.. ids.Select(_ws.Book.ById).OfType<Sheet>()] : [];
        IReadOnlyList<string> broken = SheetLinks.Broken(sheet.Links, id => _ws.Book.ById(id) is not null, id => _ws.TaskById(id) is not null);
        int orphans = Orphans(sheet).Count;

        if (_ws.IsQuiet(sheet.Id))
        {
            _citedList.Children.Add(Caption(L.T("Controlli di rete sospesi"), "LabelTertiary"));
            Button resume = new() { Theme = Find("Tool"), Height = 22, Padding = new Thickness(6, 0), Margin = new Thickness(0, 0, 8, 0), Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { new Glyph { Kind = "play", Width = 10, Height = 10 }, new TextBlock { Text = L.In("controlli", "Riprendi"), FontSize = 12, VerticalAlignment = VerticalAlignment.Center } } } };
            ToolTip.SetTip(resume, L.T("DuckNote torna a controllare gli indirizzi scritti in questa pagina"));
            resume.Click += (_, _) => Quieten(sheet.Id, false);
            _citedList.Children.Add(resume);
        }

        if (from.Count > 0)
        {
            _citedList.Children.Add(Caption(L.T("Citato da"), "LabelTertiary"));

            foreach (Sheet other in from.Take(6))
            {
                Button chip = new() { Theme = Find("Tool"), Height = 22, Padding = new Thickness(6, 0), Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { new Glyph { Kind = "note", Width = 10, Height = 10 }, new TextBlock { Text = other.Title, FontSize = 12, MaxWidth = 200, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center } } } };
                ToolTip.SetTip(chip, L.F($"Apri «{other.Title}»"));
                chip.Click += (_, _) => ShowSheet(other.Id);
                _citedList.Children.Add(chip);
            }

            if (from.Count > 6)
            {
                _citedList.Children.Add(Caption(L.F($"e altri {from.Count - 6}"), "LabelTertiary"));
            }
        }

        if (broken.Count > 0)
        {
            TextBlock gone = Caption(broken.Count == 1 ? L.T("1 riferimento interrotto") : L.F($"{broken.Count} riferimenti interrotti"), "Orange");
            ToolTip.SetTip(gone, L.T("Collegamenti a pagine o attività che non ci sono più: il testo resta, il collegamento non porta da nessuna parte"));
            _citedList.Children.Add(gone);
        }

        if (orphans > 0)
        {
            TextBlock lost = Caption(orphans == 1 ? L.T("1 attività senza la sua riga") : L.F($"{orphans} attività senza la loro riga"), "Orange");
            ToolTip.SetTip(lost, L.T("Tasto destro su una riga › Ricollega a un'attività"));
            _citedList.Children.Add(lost);
        }

        Motion.Appear(_cited, _citedList.Children.Count > 0, 0, 240);
    }

    private static TextBlock Caption(string text, string tone)
    {
        TextBlock caption = new() { Text = text, FontSize = 11.5, Margin = new Thickness(4, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
        caption.Bind(TextBlock.ForegroundProperty, caption.GetResourceObservable(tone));
        return caption;
    }
}
