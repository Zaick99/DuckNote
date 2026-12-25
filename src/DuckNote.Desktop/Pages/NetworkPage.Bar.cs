using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using DuckNote.Desktop.Ui;
using DuckNote.Notes.Status;

namespace DuckNote.Desktop.Pages;

/// <summary>
/// I comandi in testa alla pagina Rete: stanno in fila con le colonne che hanno sotto. Sopra i
/// gruppi il titolo e la ricerca, sopra la tabella l'intervallo e i filtri, sopra la scheda i
/// quattro pulsanti, due a due. I filtri hanno una misura sola, qualunque numero mostrino.
/// Cambiando gruppo o filtro l'evidenza scivola e le righe entrano dal verso in cui ci si muove.
/// </summary>
public sealed partial class NetworkPage
{
    private const int BodyRow = 4;

    /// <summary>I due comandi dell'analisi quando la scheda non c'e': larghi sempre uguale.</summary>
    private const double RunWidth = 158;

    private readonly Grid _head = new() { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Margin = new Thickness(0, 0, 0, 10) };
    private readonly Grid _find = new() { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Margin = new Thickness(0, 0, 0, 12) };
    private readonly Grid _top = new() { ColumnDefinitions = new ColumnDefinitions("*,10,Auto"), Margin = new Thickness(0, 0, 0, 10) };
    private readonly Grid _second = new() { ColumnDefinitions = new ColumnDefinitions("*,10,Auto"), Margin = new Thickness(0, 0, 0, 12) };
    private readonly Grid _runTools = new() { ColumnDefinitions = new ColumnDefinitions("*,8,*"), VerticalAlignment = VerticalAlignment.Center };
    private readonly Grid _sideTools = new() { ColumnDefinitions = new ColumnDefinitions("*,8,*"), VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _exportText = new() { Text = L.T("Esporta"), VerticalAlignment = VerticalAlignment.Center };

    private readonly Tally _countAll = new(L.T("Tutti"), null);
    private readonly Tally _countUp = new(L.T("Attivi"), "Green");
    private readonly Tally _countDown = new(L.T("Spenti"), "Red");
    private readonly Tally _countWait = new(L.T("Da controllare"), "Orange");

    // il gruppo o il filtro e' appena cambiato: numeri e righe entrano invece di comparire
    private bool _turning;

    private void BuildBar(TextBlock title)
    {
        _summary.TextTrimming = TextTrimming.CharacterEllipsis;
        _head.Children.Add(Art.Picture("art/network.png", 44));
        _head.Children.Add(Cell(new StackPanel { Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Children = { title, _summary } }, 1));

        _range.VerticalAlignment = VerticalAlignment.Center;
        Dress(_range, "radar");
        Dress(_filter, "search");

        _find.Children.Add(_groupsButton);
        _find.Children.Add(Cell(_filter, 1));

        foreach (Button button in (Button[])[_scan, _note, _hidden, _export])
        {
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.HorizontalContentAlignment = HorizontalAlignment.Center;
        }

        _hiddenText.VerticalAlignment = VerticalAlignment.Center;
        _runTools.Children.Add(_scan);
        _runTools.Children.Add(Cell(_note, 2));
        _sideTools.Children.Add(_hidden);
        _sideTools.Children.Add(Cell(_export, 2));

        _top.Children.Add(_range);
        _top.Children.Add(Cell(_runTools, 2));
        _second.Children.Add(Well(_all, _up, _down, _wait));
        _second.Children.Add(Cell(_sideTools, 2));
    }

    /// <summary>Le righe dei comandi con le colonne che ci sono adesso.</summary>
    private void PlaceBar(WorkspaceLayout.NetworkFit fit)
    {
        bool wide = fit == WorkspaceLayout.NetworkFit.Wide;
        bool narrow = fit == WorkspaceLayout.NetworkFit.Narrow;

        // larga: i pulsanti stanno sopra la scheda, larghi quanto lei. Se no in coda alla riga
        // (le colonne cambiano misura sul posto: sostituite, il Grid non rimisura quelle Auto)
        foreach (Grid row in (Grid[])[_top, _second])
        {
            row.ColumnDefinitions[1].Width = new GridLength(wide ? WorkspaceLayout.NetworkGap : 10);
            row.ColumnDefinitions[2].Width = wide ? new GridLength(WorkspaceLayout.NetworkCard) : GridLength.Auto;
        }

        _runTools.Width = wide ? double.NaN : (2 * RunWidth) + 8;
        _sideTools.ColumnDefinitions[0].Width = _sideTools.ColumnDefinitions[2].Width = wide ? GridLength.Star : GridLength.Auto;

        void At(Control piece, int row, int column, int span)
        {
            Grid.SetRow(piece, row);
            Grid.SetColumn(piece, column);
            Grid.SetColumnSpan(piece, span);
        }

        At(_head, 0, 0, narrow ? 5 : 1);
        At(_top, narrow ? 1 : 0, narrow ? 0 : 2, narrow ? 5 : 3);
        At(_find, narrow ? 2 : 1, 0, narrow ? 5 : 1);
        At(_second, narrow ? 3 : 1, narrow ? 0 : 2, narrow ? 5 : 3);
        _find.Margin = new Thickness(0, 0, 0, narrow ? 10 : 12);
    }

    /// <summary>«Messi da parte» ed «Esporta» con le parole, o solo le icone (il suggerimento le dice).</summary>
    private void Words(bool shown) => _hiddenText.IsVisible = _exportText.IsVisible = shown;

    /// <summary>
    /// Un campo in vista: l'icona davanti prende l'accento quando ci si scrive, e in fondo compare
    /// la croce che lo svuota.
    /// </summary>
    private static void Dress(TextBox field, string icon)
    {
        Glyph mark = new() { Kind = icon, Width = 13, Height = 13, Margin = new Thickness(0, 0, 8, 0), Opacity = 0.6 };
        mark.Bind(Glyph.ForegroundProperty, mark.GetResourceObservable("LabelSecondary"));
        field.InnerLeftContent = mark;

        Button clear = new() { Theme = Themes.Of("Tool"), Width = 22, Height = 22, MinWidth = 22, Margin = new Thickness(4, 0, -5, 0), Content = Icon("close", 9), Cursor = new Cursor(StandardCursorType.Hand), IsVisible = false, Focusable = false };
        ToolTip.SetTip(clear, L.T("Svuota"));
        Avalonia.Automation.AutomationProperties.SetName(clear, L.T("Svuota"));
        clear.Click += (_, _) =>
        {
            field.Text = string.Empty;
            field.Focus();
        };
        field.InnerRightContent = clear;
        field.Padding = new Thickness(11, 0, 9, 0);

        void Refresh()
        {
            bool full = !string.IsNullOrEmpty(field.Text);

            if (full != clear.IsVisible)
            {
                clear.IsVisible = full;

                if (full && field.IsEffectivelyVisible)
                {
                    Motion.Pop(clear, 260);
                }
            }
        }

        field.TextChanged += (_, _) => Refresh();
        Refresh();

        void Light(bool on)
        {
            mark.Bind(Glyph.ForegroundProperty, mark.GetResourceObservable(on ? "AccentRing" : "LabelSecondary"));
            Motion.Tween((mark, "light"), mark.Opacity, on ? 1 : 0.6, 200, value => mark.Opacity = value);

            if (on)
            {
                Motion.Pop(mark, 300);
            }
        }

        field.GotFocus += (_, _) => Light(true);
        field.LostFocus += (_, _) => Light(false);
    }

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

        if (!IsEffectivelyVisible || Motion.Still)
        {
            return;
        }

        // le righe nuove ci sono gia' prima che si disegni: nessun fotogramma le mostra ferme
        _table.UpdateLayout();
        List<DataGridRow> rows = [.. _table.GetVisualDescendants().OfType<DataGridRow>().Where(row => row.IsVisible).OrderBy(row => row.Bounds.Top)];
        int gap = rows.Count <= 1 ? 18 : Math.Clamp(260 / (rows.Count - 1), 3, 18);

        for (int i = 0; i < rows.Count; i++)
        {
            Motion.Calm(rows[i]);

            if (across)
            {
                Motion.Arrive(rows[i], 260, 18 * direction, gap * i);
            }
            else
            {
                Motion.Show(rows[i], 12 * direction, 260, gap * i);
            }
        }
    }

    // ------------------------------------------------------------------ l'evidenza dei gruppi

    private readonly Border _groupPlate = new()
    {
        CornerRadius = new CornerRadius(8),
        BorderThickness = new Thickness(1),
        VerticalAlignment = VerticalAlignment.Top,
        Height = 36,
        Opacity = 0,
        IsHitTestVisible = false
    };

    private readonly TranslateTransform _groupShift = new();
    private string? _groupPlateOn;

    /// <summary>Le righe dei gruppi con l'evidenza dietro: una sola, che scivola fino al gruppo scelto.</summary>
    private Panel GroupsWithPlate()
    {
        _groupPlate.RenderTransform = _groupShift;
        _groupPlate.Bind(Border.BackgroundProperty, _groupPlate.GetResourceObservable("AccentSoft"));
        _groupPlate.Bind(Border.BorderBrushProperty, _groupPlate.GetResourceObservable("AccentBorder"));
        // un gruppo che si apre sposta quelli sotto: l'evidenza li segue
        _groupList.LayoutUpdated += (_, _) => PlaceGroupPlate();
        return new Panel { Children = { _groupPlate, _groupList } };
    }

    private int Position(string id) => _groupCards.TryGetValue(id, out GroupCard? card) ? _groupList.Children.IndexOf(card) : -1;

    private void PlaceGroupPlate()
    {
        if (!_groupCards.TryGetValue(_group, out GroupCard? card) || card.Bounds.Height <= 0)
        {
            return;
        }

        if (_groupPlateOn == _group)
        {
            if (!Motion.IsRunning(_groupPlate))
            {
                _groupShift.Y = card.Bounds.Y;
            }

            return;
        }

        bool first = _groupPlateOn is null;
        _groupPlateOn = _group;
        _groupPlate.Opacity = 1;
        double from = _groupShift.Y;

        if (first || Motion.Still)
        {
            Motion.Stop(_groupPlate);
            _groupShift.Y = card.Bounds.Y;
            return;
        }

        Motion.Tween(_groupPlate, 0, 1, 340, t => _groupShift.Y = from + ((card.Bounds.Y - from) * t),
            () => _groupShift.Y = card.Bounds.Y, Curves.BackOut(0.28));
    }

    /// <summary>
    /// La voce di un filtro: il nome e quanti host sono, in una pastiglia. Tutto ha gia' lo spazio
    /// che gli serve (il nome in grassetto, un numero di tre cifre): scegliendola o cambiando i
    /// numeri il filtro resta largo uguale.
    /// </summary>
    private sealed class Tally : StackPanel
    {
        private readonly string _label;
        private readonly string? _tone;
        private readonly TextBlock _number = new() { FontSize = 10.5, FontWeight = FontWeight.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Text = "0" };
        private readonly Border _chip = new() { Width = 32, Height = 18, CornerRadius = new CornerRadius(6), VerticalAlignment = VerticalAlignment.Center };
        private int _count;
        private bool _lit;

        public Tally(string label, string? tone)
        {
            _label = label;
            _tone = tone;
            Orientation = Orientation.Horizontal;
            Spacing = 6;
            _chip.Child = _number;
            Children.Add(new Panel
            {
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    new TextBlock { Text = label, FontWeight = FontWeight.SemiBold, Opacity = 0, IsHitTestVisible = false },
                    new TextBlock { Text = label, HorizontalAlignment = HorizontalAlignment.Center }
                }
            });
            Children.Add(_chip);
            Paint();
        }

        /// <summary>Il pulsante che la porta: a chi legge lo schermo dice il numero intero.</summary>
        public Control? Owner { get; set; }

        /// <summary>La voce scelta: sta sulla pillola dell'accento.</summary>
        public bool Lit
        {
            get => _lit;
            set
            {
                if (_lit != value)
                {
                    _lit = value;
                    Paint();
                }
            }
        }

        public void Show(int count, bool turning)
        {
            string text = count > 999 ? "999+" : count.ToString(CultureInfo.CurrentCulture);

            if (Owner is not null)
            {
                Avalonia.Automation.AutomationProperties.SetName(Owner, string.Create(CultureInfo.CurrentCulture, $"{_label}, {count}"));
            }

            if (_number.Text == text)
            {
                return;
            }

            bool painted = _count > 0 == count > 0;
            int before = _count;
            _count = count;
            _number.Text = text;

            if (!painted)
            {
                Paint();
            }

            if (turning && IsEffectivelyVisible)
            {
                Motion.Show(_number, count > before ? 6 : -6, 220);
            }
        }

        private void Paint()
        {
            bool alive = _count > 0 && _tone is not null;
            _chip.Bind(Border.BackgroundProperty, _chip.GetResourceObservable(_lit ? "AccentChip" : alive ? $"{_tone}Soft" : "BgHover"));
            _number.Bind(TextBlock.ForegroundProperty, _number.GetResourceObservable(_lit ? "AccentText" : alive ? _tone! : "LabelSecondary"));
        }
    }
}
