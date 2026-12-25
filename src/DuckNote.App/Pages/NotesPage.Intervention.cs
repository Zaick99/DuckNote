using System.Windows;
using DuckNote.App.Theme;
using DuckNote.App.Ui;
using DuckNote.Notes.Calendar;

namespace DuckNote.App.Pages;

/// <summary>
/// Il diario degli interventi nella nota (vedi <see cref="Intervention"/>): «Apri intervento»
/// dalla mappa, da Rete o dal calendario apre qui il foglio, e sopra un foglio d'intervento una
/// fascia porta all'apparato e alla voce del calendario, e lo conclude.
/// </summary>
public partial class NotesPage
{
    /// <summary>Dalla fascia: l'apparato (sulla mappa) o l'host (in Rete) dell'intervento.</summary>
    public event Action<AgendaLink>? InterventionLinkWanted;

    /// <summary>Dalla fascia: la voce del calendario dell'intervento, nel suo giorno.</summary>
    public event Action<string, DateOnly>? InterventionItemWanted;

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

        _openBranches.Remove($"v:{sheet.VolumeId}");
        Wanted?.Invoke();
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

        _openBranches.Remove($"v:{sheet.VolumeId}");
        Wanted?.Invoke();
        Show(sheet);
    }

    /// <summary>La fascia del foglio aperto: si vede solo su un foglio d'intervento.</summary>
    private void ShowIntervention()
    {
        ShowCited();

        if (_sheet is null || _ws.InterventionOf(_sheet.Id) is not { } found)
        {
            InterventionBar.Visibility = Visibility.Collapsed;
            return;
        }

        InterventionStrip strip = Intervention.Strip(found.Item, found.Link, found.Gone, DateOnly.FromDateTime(DateTime.Now));
        bool wasHidden = InterventionBar.Visibility != Visibility.Visible;
        InterventionBar.Visibility = Visibility.Visible;

        InterventionDevice.Visibility = strip.Device.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        InterventionDeviceIcon.Text = strip.IsNode ? "\uE7F4" : "\uE774";
        InterventionDeviceText.Text = strip.Device;
        InterventionDevice.ToolTip = strip.DeviceTip;
        InterventionDevice.Opacity = found.Gone ? 0.6 : 1;
        InterventionItemText.Text = strip.Item;
        InterventionItem.ToolTip = strip.ItemTip;
        InterventionDone.Visibility = strip.Pending is null || _ws.IsDamaged ? Visibility.Collapsed : Visibility.Visible;
        InterventionClosed.Visibility = strip.Pending is null ? Visibility.Visible : Visibility.Collapsed;
        InterventionClosedText.Text = strip.Closed;

        if (wasHidden && !Motion.Still)
        {
            Fx.Arrive(InterventionBar);
        }
    }

    private void OnInterventionDevice(object sender, RoutedEventArgs e)
    {
        if (_sheet is not null && _ws.InterventionOf(_sheet.Id) is { Link: { } link, Gone: false })
        {
            InterventionLinkWanted?.Invoke(link);
        }
    }

    private void OnInterventionItem(object sender, RoutedEventArgs e)
    {
        if (_sheet is not null && _ws.InterventionOf(_sheet.Id) is { } found)
        {
            DateOnly day = Intervention.Pending(found.Item, DateOnly.FromDateTime(DateTime.Now)) ?? found.Item.Date;
            InterventionItemWanted?.Invoke(found.Item.Id, day);
        }
    }

    private void OnInterventionDone(object sender, RoutedEventArgs e)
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
    }
}
