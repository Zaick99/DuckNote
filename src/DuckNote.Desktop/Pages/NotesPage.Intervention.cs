using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using DuckNote.Desktop.Ui;
using DuckNote.Notes.Calendar;

namespace DuckNote.Desktop.Pages;

/// <summary>
/// Il diario degli interventi nella nota (vedi <see cref="Intervention"/>): «Apri intervento»
/// dalla mappa, da Rete o dal calendario apre qui il foglio, e sopra un foglio d'intervento una
/// fascia porta all'apparato e alla voce del calendario, e lo conclude.
/// </summary>
public sealed partial class NotesPage
{
    private readonly Border _intervention = new() { IsVisible = false, Padding = new Thickness(14, 7, 14, 7) };
    private readonly Button _interventionDevice = new() { Height = 24, Padding = new Thickness(7, 0) };
    private readonly Glyph _interventionDeviceGlyph = new() { Kind = "map", Width = 11, Height = 11 };
    private readonly TextBlock _interventionDeviceText = new() { FontSize = 12, MaxWidth = 220, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _interventionItem = new() { Height = 24, Padding = new Thickness(7, 0) };
    private readonly TextBlock _interventionItemText = new() { FontSize = 12, MaxWidth = 260, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _interventionDone = new() { Height = 24, Padding = new Thickness(10, 0), Margin = new Thickness(4, 0, 0, 0) };
    private readonly StackPanel _interventionClosed = new() { Orientation = Orientation.Horizontal, Spacing = 5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0) };
    private readonly TextBlock _interventionClosedText = new() { FontSize = 12, VerticalAlignment = VerticalAlignment.Center };

    /// <summary>Dalla fascia: l'apparato (sulla mappa) o l'host (in Rete) dell'intervento.</summary>
    public event Action<AgendaLink>? InterventionLinkWanted;

    /// <summary>Dalla fascia: la voce del calendario dell'intervento, nel suo giorno.</summary>
    public event Action<string, DateOnly>? InterventionItemWanted;

    /// <summary>La fascia sopra il foglio, poi il foglio: e' il contenuto della pagina.</summary>
    private Control BuildIntervention(Control paper)
    {
        _intervention.Bind(Border.BackgroundProperty, _intervention.GetResourceObservable("NotePaper"));
        _intervention.Bind(Border.BorderBrushProperty, _intervention.GetResourceObservable("Separator"));
        _intervention.BorderThickness = new Thickness(0, 1, 0, 0);

        Glyph mark = new() { Kind = "todo", Width = 12, Height = 12 };
        mark.Bind(Glyph.ForegroundProperty, mark.GetResourceObservable("Accent"));
        TextBlock title = new() { Text = L.T("Intervento"), FontSize = 12, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };

        _interventionDevice.Theme = Find("Tool");
        _interventionDevice.Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, Children = { _interventionDeviceGlyph, _interventionDeviceText } };
        _interventionDevice.Click += (_, _) =>
        {
            if (_sheet is not null && _ws.InterventionOf(_sheet.Id) is { Link: { } link, Gone: false })
            {
                InterventionLinkWanted?.Invoke(link);
            }
        };

        _interventionItem.Theme = Find("Tool");
        _interventionItem.Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, Children = { new Glyph { Kind = "calendar", Width = 11, Height = 11 }, _interventionItemText } };
        _interventionItem.Click += (_, _) =>
        {
            if (_sheet is not null && _ws.InterventionOf(_sheet.Id) is { } found)
            {
                DateOnly day = Intervention.Pending(found.Item, DateOnly.FromDateTime(DateTime.Now)) ?? found.Item.Date;
                InterventionItemWanted?.Invoke(found.Item.Id, day);
            }
        };

        _interventionDone.Theme = Find("Soft");
        _interventionDone.Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, Children = { new Glyph { Kind = "check", Width = 11, Height = 11 }, new TextBlock { Text = L.T("Concludi"), VerticalAlignment = VerticalAlignment.Center } } };
        ToolTip.SetTip(_interventionDone, L.T("Segna come fatta la voce del calendario"));
        _interventionDone.Click += (_, _) =>
        {
            if (_sheet is null || _ws.InterventionOf(_sheet.Id) is not { } found)
            {
                return;
            }

            if (_ws.ConcludeIntervention(_sheet.Id) is { } day)
            {
                _ws.Say(L.F($"Intervento concluso: «{found.Item.Title}» del {day:dd/MM} è fatto nel calendario."));
            }

            ShowIntervention();
        };

        Glyph closed = new() { Kind = "check", Width = 11, Height = 11 };
        closed.Bind(Glyph.ForegroundProperty, closed.GetResourceObservable("Green"));
        _interventionClosedText.Bind(TextBlock.ForegroundProperty, _interventionClosedText.GetResourceObservable("LabelSecondary"));
        _interventionClosed.Children.Add(closed);
        _interventionClosed.Children.Add(_interventionClosedText);

        Border pill = new()
        {
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(3),
            HorizontalAlignment = HorizontalAlignment.Left,
            Child = new WrapPanel
            {
                Orientation = Orientation.Horizontal,
                Children =
                {
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(6, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center, Children = { mark, title } },
                    _interventionDevice,
                    _interventionItem,
                    _interventionDone,
                    _interventionClosed
                }
            }
        };
        pill.Bind(Border.BackgroundProperty, pill.GetResourceObservable("BgFieldAlt"));
        _intervention.Child = pill;

        DockPanel.SetDock(_intervention, Dock.Top);
        return new DockPanel { Children = { _intervention, BuildCited(), paper } };
    }

    /// <summary>
    /// «Apri intervento»: il foglio della voce, se lo ha, se no uno nuovo da modello nel libro
    /// «Interventi» (che si apre nella barra laterale), mostrato subito.
    /// </summary>
    public void OpenIntervention(AgendaLink? link, string? itemId)
    {
        if (_ws.OpenIntervention(link, itemId, out bool fresh) is not { } sheet)
        {
            return;
        }

        _open.Remove($"v:{sheet.VolumeId}");
        Wanted?.Invoke();

        if (fresh)
        {
            _arriving = row => row.PageId == sheet.Id;
        }

        Show(sheet);
        _ws.Say(fresh
            ? L.F($"Intervento aperto nel libro «{Intervention.VolumeName}»: «{sheet.Title}», con una voce da fare nel calendario.")
            : L.F($"La pagina dell'intervento: «{sheet.Title}»."));
    }

    /// <summary>Un foglio per id (dalla scheda di un apparato): se non c'e' piu', lo si dice.</summary>
    public void ShowSheet(string id)
    {
        if (_ws.Book.ById(id) is not { } sheet)
        {
            _ws.Say(L.T("La pagina non c'è più nella nota: se è stata tolta, è nel Cestino (tasto destro su una pagina)."));
            return;
        }

        _open.Remove($"v:{sheet.VolumeId}");
        Wanted?.Invoke();
        Show(sheet);
    }

    /// <summary>La fascia del foglio aperto: si vede solo su un foglio d'intervento.</summary>
    private void ShowIntervention()
    {
        ShowCited();

        if (_sheet is null || _ws.InterventionOf(_sheet.Id) is not { } found)
        {
            _intervention.IsVisible = false;
            return;
        }

        InterventionStrip strip = Intervention.Strip(found.Item, found.Link, found.Gone, DateOnly.FromDateTime(DateTime.Now));
        bool wasHidden = !_intervention.IsVisible;
        _intervention.IsVisible = true;

        _interventionDevice.IsVisible = strip.Device.Length > 0;
        _interventionDeviceGlyph.Kind = strip.IsNode ? "map" : "network";
        _interventionDeviceText.Text = strip.Device;
        ToolTip.SetTip(_interventionDevice, strip.DeviceTip);
        _interventionDevice.Opacity = found.Gone ? 0.6 : 1;
        _interventionItemText.Text = strip.Item;
        ToolTip.SetTip(_interventionItem, strip.ItemTip);
        _interventionDone.IsVisible = strip.Pending is not null && !_ws.IsDamaged;
        _interventionClosed.IsVisible = strip.Pending is null;
        _interventionClosedText.Text = strip.Closed;

        if (wasHidden)
        {
            Motion.Arrive(_intervention, 260, 8);
        }
    }
}
