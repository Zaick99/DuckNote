using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using DuckNote.App.Theme;
using DuckNote.App.Ui;
using DuckNote.Notes.Status;

namespace DuckNote.App.Pages;

/// <summary>
/// I comandi in testa alla pagina Rete, in fila con le colonne che hanno sotto: sopra i gruppi il
/// titolo e la ricerca, sopra la tabella l'intervallo e i filtri, sopra la scheda i quattro
/// pulsanti. Cambiando gruppo o filtro l'evidenza scivola e le righe entrano dal verso in cui ci si muove.
/// </summary>
public partial class NetworkPage
{
    /// <summary>I due comandi dell'analisi quando la scheda non c'e': larghi sempre uguale.</summary>
    private const double RunWidth = 158;

    // il gruppo o il filtro e' appena cambiato: numeri e righe entrano invece di comparire
    private bool _turning;
    private string? _groupPlateOn;
    private int _plateTurn;

    private void PlaceBar(double width)
    {
        WorkspaceLayout.NetworkFit fit = WorkspaceLayout.Network(width);
        bool wide = fit == WorkspaceLayout.NetworkFit.Wide;
        bool narrow = fit == WorkspaceLayout.NetworkFit.Narrow;

        // larga: i pulsanti stanno sopra la scheda, larghi quanto lei. Se no in coda alla riga
        TopGap.Width = SecondGap.Width = new GridLength(wide ? WorkspaceLayout.NetworkGap : 10);
        TopTools.Width = SecondTools.Width = wide ? new GridLength(WorkspaceLayout.NetworkCard) : GridLength.Auto;
        RunTools.Width = wide ? double.NaN : (2 * RunWidth) + 8;
        SideLeft.Width = SideRight.Width = wide ? new GridLength(1, GridUnitType.Star) : GridLength.Auto;

        static void At(UIElement piece, int row, int column, int span)
        {
            Grid.SetRow(piece, row);
            Grid.SetColumn(piece, column);
            Grid.SetColumnSpan(piece, span);
        }

        At(HeadBar, 0, 0, narrow ? 5 : 1);
        At(TopBar, narrow ? 1 : 0, narrow ? 0 : 2, narrow ? 5 : 3);
        At(FilterBox, narrow ? 2 : 1, 0, narrow ? 5 : 1);
        At(SecondBar, narrow ? 3 : 1, narrow ? 0 : 2, narrow ? 5 : 3);
        FilterBox.Margin = new Thickness(0, 0, 0, narrow ? 10 : 12);

        Visibility words = WorkspaceLayout.NetworkIcons(width) ? Visibility.Collapsed : Visibility.Visible;
        HiddenText.Visibility = ExportText.Visibility = words;
    }

    /// <summary>Accanto all'intervallo basta «Analizza»; le due parole quando il pulsante sta sopra la scheda.</summary>
    private void ShowScanWord() =>
        ScanText.Text = _ws.Session.IsRunning ? L.T("Ferma") : _docked ? L.T("Analizza intervallo") : L.T("Analizza");

    /// <summary>
    /// Il gruppo o il filtro e' cambiato: i numeri si aggiornano salendo e le righe entrano una
    /// dopo l'altra, nel verso in cui ci si e' mossi (nei gruppi in su e in giu', nei filtri di lato).
    /// </summary>
    private void Turn(int direction, bool across)
    {
        _turning = true;

        try
        {
            ShowSession();
        }
        finally
        {
            _turning = false;
        }

        if (!IsVisible || Motion.Still)
        {
            return;
        }

        // le righe nuove ci sono gia' prima che si disegni: nessun fotogramma le mostra ferme
        Table.UpdateLayout();
        List<FrameworkElement> rows = [];

        for (int i = 0; i < Table.Items.Count && rows.Count < 120; i++)
        {
            if (Table.ItemContainerGenerator.ContainerFromIndex(i) is FrameworkElement { IsVisible: true } row)
            {
                rows.Add(row);
            }
        }

        int gap = rows.Count <= 1 ? 18 : Math.Clamp(260 / (rows.Count - 1), 3, 18);

        for (int i = 0; i < rows.Count; i++)
        {
            Fx.Reset(rows[i]);
            Fx.Come(rows[i], across ? 18 * direction : 0, across ? 0 : 12 * direction, 260, gap * i);
        }
    }

    private int Position(string id) => _groupRows.TryGetValue(id, out GroupRow? row) ? GroupList.Children.IndexOf(row) : -1;

    /// <summary>L'evidenza sotto il gruppo scelto: scivola fino al nuovo, e segue le righe che si spostano.</summary>
    private void PlaceGroupPlate()
    {
        if (!_groupRows.TryGetValue(_group, out GroupRow? row) || row.ActualHeight <= 0 || !GroupList.IsAncestorOf(row))
        {
            return;
        }

        double at = row.TranslatePoint(default, GroupList).Y;

        if (_groupPlateOn == _group && Math.Abs(_plateGoal - at) < 0.5)
        {
            return;
        }

        bool slide = _groupPlateOn is not null && _groupPlateOn != _group && !Motion.Still;
        _groupPlateOn = _group;
        _plateGoal = at;
        GroupPlate.Opacity = 1;
        double from = GroupShift.Y;
        int turn = ++_plateTurn;
        GroupShift.BeginAnimation(TranslateTransform.YProperty, null);
        GroupShift.Y = at;

        if (slide)
        {
            DoubleAnimation move = Motion.Slide(from, at, 340, Motion.Ease("Back", amplitude: 0.28));
            move.Completed += (_, _) =>
            {
                // resta il valore vero, non quello tenuto dall'animazione: le righe possono muoversi ancora
                if (turn == _plateTurn)
                {
                    GroupShift.BeginAnimation(TranslateTransform.YProperty, null);
                }
            };
            GroupShift.BeginAnimation(TranslateTransform.YProperty, move);
        }
    }

    private double _plateGoal = double.NaN;
}
