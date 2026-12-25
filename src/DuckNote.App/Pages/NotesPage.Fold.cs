using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using DuckNote.App.Theme;
using DuckNote.Notes.Outline;

namespace DuckNote.App.Pages;

/// <summary>
/// Un libro, o una pagina con i suoi titoli, si apre e si chiude come una tendina
/// (<see cref="Curtain"/>): un'animazione sola per tutto il ramo. Un altro clic a meta' strada la fa
/// tornare indietro da dov'e'. A movimento finito le righe chiuse, ormai alte zero, si tolgono e
/// basta: l'elenco non si rifa' e niente salta.
/// </summary>
public partial class NotesPage
{
    /// <summary>Quanti punti del ramo si vedono: lo muove l'animazione, a ogni passo le righe seguono.</summary>
    private static readonly DependencyProperty CurtainProperty = DependencyProperty.Register(
        "CurtainShown", typeof(double), typeof(NotesPage), new PropertyMetadata(0.0, (page, e) =>
        {
            if (page is NotesPage { _fold: { } fold })
            {
                Draw(fold, (double)e.NewValue);
            }
        }));

    private const double RowAir = 1;

    /// <summary>Il ramo che si sta aprendo o chiudendo.</summary>
    private sealed class Folding(OutlineItem item, ListBoxItem[] rows, double[] tall, OutlineItem[] kids, ListBoxItem[] rest)
    {
        public OutlineItem[] Kids { get; } = kids;

        /// <summary>Le righe oltre il bordo della vista: non si muovono, si mettono a posto dopo.</summary>
        public ListBoxItem[] Rest { get; } = rest;

        public OutlineItem Item { get; } = item;
        public ListBoxItem[] Rows { get; } = rows;
        public double[] Tall { get; } = tall;
        public double[] Parts { get; } = [.. tall.Select(_ => -1d)];
        public double Total { get; } = tall.Sum();
        public double Shown { get; set; }
        public bool Opening { get; set; }
        public int Turn { get; set; }
    }

    private Folding? _fold;

    /// <summary>Se l'animazione non arrivasse in fondo, l'albero si sblocca comunque da solo.</summary>
    private DispatcherTimer? _foldGuard;

    private void OnOutlineToggle(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: OutlineItem item })
        {
            e.Handled = true;
            Flip(item);
        }
    }

    private void Flip(OutlineItem item)
    {
        Settle();

        if (_fold is { } now)
        {
            if (now.Item.Key == item.Key)
            {
                Roll(now, !now.Opening);
                return;
            }

            EndFold();
        }

        bool opening = !item.Row.IsOpen;

        if (opening)
        {
            _openBranches[item.Key] = true;
            RefreshOutline();
        }

        OutlineItem[] kids = [.. Kids(item)];

        // le righe nuove nascono con l'elenco; se mancano ancora, si aspettano qui
        if (kids.Any(kid => Container(kid) is null))
        {
            OutlineList.UpdateLayout();
        }

        ListBoxItem[] rows = [.. kids.Select(Container).OfType<ListBoxItem>()];
        double[] tall = [.. rows.Select(row => ((OutlineItem)row.DataContext).RowHeight + RowAir)];
        int reach = Curtain.Reach(tall, RoomUnder(item));
        Folding fold = new(item, rows[..reach], tall[..reach], kids, rows[reach..]);

        foreach (ListBoxItem far in fold.Rest)
        {
            far.Visibility = Visibility.Collapsed;
        }

        fold.Shown = opening ? 0 : fold.Total;
        _fold = fold;
        Roll(fold, opening);
    }

    /// <summary>Quanto spazio in vista c'e' sotto la riga di un ramo.</summary>
    private double RoomUnder(OutlineItem item) => Container(item) is { IsVisible: true } head && OutlineList.IsAncestorOf(head)
        ? OutlineList.ActualHeight - head.TranslatePoint(new Point(0, head.ActualHeight), OutlineList).Y
        : double.MaxValue;

    private void Roll(Folding fold, bool opening)
    {
        fold.Opening = opening;
        fold.Item.Turn(opening);
        int turn = ++fold.Turn;
        double to = opening ? fold.Total : 0;

        if (Motion.Still || Math.Abs(to - fold.Shown) < 0.5)
        {
            EndFold();
            return;
        }

        if (_foldGuard is null)
        {
            _foldGuard = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1200) };
            _foldGuard.Tick += (_, _) => EndFold();
        }

        _foldGuard.Stop();
        _foldGuard.Start();
        Draw(fold, fold.Shown);
        DoubleAnimation roll = Motion.Slide(fold.Shown, to, Curtain.Milliseconds(fold.Total), Motion.Ease(mode: opening ? EasingMode.EaseOut : EasingMode.EaseInOut));
        roll.Completed += (_, _) =>
        {
            // un altro clic nel frattempo: conta l'ultimo giro
            if (ReferenceEquals(_fold, fold) && fold.Turn == turn)
            {
                EndFold();
            }
        };
        BeginAnimation(CurtainProperty, roll);
    }

    private static void Draw(Folding fold, double shown)
    {
        fold.Shown = shown;
        double before = 0;

        for (int i = 0; i < fold.Rows.Length; i++)
        {
            double tall = fold.Tall[i];
            double part = Curtain.Part(shown, before, tall);
            before += tall;

            if (fold.Parts[i] == part)
            {
                continue;
            }

            fold.Parts[i] = part;
            ListBoxItem row = fold.Rows[i];
            row.Height = Math.Min(part, tall - RowAir);
            row.Margin = new Thickness(0, 0, 0, Math.Max(0, part - (tall - RowAir)));
            row.Opacity = part / tall;
        }
    }

    private void EndFold()
    {
        _foldGuard?.Stop();

        if (_fold is not { } fold)
        {
            return;
        }

        _fold = null;
        BeginAnimation(CurtainProperty, null);

        if (fold.Opening)
        {
            foreach (ListBoxItem row in fold.Rows)
            {
                row.ClearValue(HeightProperty);
                row.ClearValue(MarginProperty);
                row.ClearValue(OpacityProperty);
            }

            Later(fold.Rest.Select<ListBoxItem, Action>(row => () => row.ClearValue(VisibilityProperty)));
            return;
        }

        _openBranches[fold.Item.Key] = false;

        foreach (ListBoxItem row in fold.Rows)
        {
            row.Visibility = Visibility.Collapsed;
        }

        Later(fold.Kids.Reverse().Select<OutlineItem, Action>(kid => () => _outline.Remove(kid)));
    }

    private readonly Queue<Action> _chores = new();
    private DispatcherTimer? _choreTimer;

    /// <summary>
    /// Il lavoro che resta a movimento finito, poche righe alla volta: sono righe che non si vedono,
    /// e farle tutte insieme in un libro lungo sarebbe di nuovo uno scatto. In fondo l'indice si
    /// controlla da capo, con quel che e' cambiato nel frattempo.
    /// </summary>
    private void Later(IEnumerable<Action> chores)
    {
        foreach (Action chore in chores)
        {
            _chores.Enqueue(chore);
        }

        _chores.Enqueue(RefreshOutline);

        if (_choreTimer is null)
        {
            _choreTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(8) };
            _choreTimer.Tick += (_, _) =>
            {
                for (int i = 0; i < Curtain.Chores && _chores.Count > 0; i++)
                {
                    _chores.Dequeue()();
                }

                if (_chores.Count == 0)
                {
                    _choreTimer.Stop();
                }
            };
        }

        _choreTimer.Start();
    }

    /// <summary>Quello che resta si finisce subito: sta per cominciare altro.</summary>
    private void Settle()
    {
        _choreTimer?.Stop();

        while (_chores.TryDequeue(out Action? chore))
        {
            chore();
        }
    }

    /// <summary>Le righe che stanno sotto a questa nell'albero, finche' non si risale al suo livello.</summary>
    private List<OutlineItem> Kids(OutlineItem item)
    {
        int at = _outline.IndexOf(item);
        List<OutlineItem> kids = [];

        for (int i = at + 1; at >= 0 && i < _outline.Count && _outline[i].Row.Depth > item.Row.Depth; i++)
        {
            kids.Add(_outline[i]);
        }

        return kids;
    }
}
