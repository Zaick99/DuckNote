using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DuckNote.App.Editor;
using DuckNote.App.Theme;

namespace DuckNote.App.Pages;

/// <summary>
/// Un blocco di codice si apre e si chiude scorrendo, con la barra ferma. Il documento cambia in un
/// colpo solo, cosi' Annulla e il salvataggio non vedono mai un blocco aperto a meta': a muoversi e'
/// un'immagine del foglio col blocco chiuso, che scende da sotto la barra e scopre il codice, o
/// risale a coprirlo. Quando arriva in fondo coincide col foglio vero, e si toglie.
/// </summary>
public partial class NotesPage
{
    /// <summary>Dov'e' il blocco nel foglio (bordo basso della barra e del blocco), e il foglio in immagine.</summary>
    private sealed record Glimpse(double Edge, double Bottom, double Right, ImageSource? Picture);

    private sealed record CodeRoll(Paragraph Block, Canvas Layer, TranslateTransform? Shift);

    private CodeRoll? _roll;

    /// <summary>Se l'animazione non arrivasse in fondo, l'immagine si toglie comunque.</summary>
    private DispatcherTimer? _rollGuard;

    /// <summary>
    /// Fa <paramref name="change"/> (che apre o chiude il blocco) e ne mostra il passaggio. Un altro
    /// clic a meta' strada riparte da dov'era. Se il foglio intanto e' dovuto scorrere (chiudendo in
    /// fondo alla pagina), le due immagini non combaciano: si passa dall'una all'altra in dissolvenza.
    /// </summary>
    private void Roll(CodeBar bar, bool folding, Action change)
    {
        double? from = _roll is { Shift: { } moving } now && ReferenceEquals(now.Block, bar.Block) ? moving.Y : null;
        StopRoll();

        Glimpse? before = Motion.Still ? null : Peek(bar, picture: true);
        change();

        if (before is not { Picture: { } was })
        {
            return;
        }

        Editor.UpdateLayout();
        SyncBars();
        Sheet.UpdateLayout();

        if (Peek(bar, picture: folding) is not { } after)
        {
            return;
        }

        double width = Sheet.ActualWidth, height = Sheet.ActualHeight;
        double right = Math.Min(before.Right, after.Right);

        if (Math.Abs(after.Edge - before.Edge) > 1 || Math.Abs(after.Right - before.Right) > 0.5)
        {
            Canvas fade = Cover(0, right);
            fade.Children.Add(Piece(was));
            Start(new CodeRoll(bar.Block, fade, null), fade, OpacityProperty, Motion.Slide(1, 0, 200, Motion.Ease()));
            return;
        }

        double room = height - after.Edge;
        double tall = Math.Clamp((folding ? before.Bottom : after.Bottom) - (folding ? after.Bottom : before.Bottom), 0, room);

        if (tall < 1)
        {
            return;
        }

        // sotto, chiudendo, il codice com'era; sopra, il foglio col blocco chiuso dalla barra in giu'
        Canvas layer = Cover(after.Edge, right);

        if (folding)
        {
            layer.Children.Add(Piece(was));
        }

        TranslateTransform shift = new(0, Math.Min(from ?? (folding ? tall : 0), tall));
        Image shut = Piece(folding ? after.Picture! : was);
        shut.Clip = new RectangleGeometry(new Rect(0, after.Edge, width, room));
        shut.RenderTransform = shift;
        layer.Children.Add(shut);

        Start(new CodeRoll(bar.Block, layer, shift), shift, TranslateTransform.YProperty,
            Motion.Slide(shift.Y, folding ? 0 : tall, folding ? 200 : 240, Motion.Ease(mode: folding ? EasingMode.EaseInOut : EasingMode.EaseOut)));
    }

    /// <summary>
    /// Dov'e' il blocco adesso, e se si chiede il foglio in immagine. Niente se sotto la barra non
    /// c'e' posto per vedere qualcosa, o se la ricerca nella pagina ci sta sopra.
    /// </summary>
    private Glimpse? Peek(CodeBar bar, bool picture)
    {
        if (Scroller is not { ViewportWidth: > 0 } view || !bar.IsVisible || !Sheet.IsVisible || !Sheet.IsAncestorOf(bar))
        {
            return null;
        }

        double edge = Snap(bar.TranslatePoint(new Point(0, bar.ActualHeight), Sheet).Y);

        if (edge < 0 || Sheet.ActualHeight - edge < PageBottom + 48
            || (FindBar.IsVisible && FindBar.TranslatePoint(new Point(0, FindBar.ActualHeight), Sheet).Y > edge))
        {
            return null;
        }

        // la fine di un blocco lunghissimo puo' non essere ancora impaginata: e' comunque fuori vista
        Rect last = bar.Block.ContentEnd.GetCharacterRect(LogicalDirection.Backward);
        double bottom = last.IsEmpty || !double.IsFinite(last.Bottom)
            ? double.MaxValue
            : Editor.TranslatePoint(new Point(0, last.Bottom + bar.Block.Padding.Bottom), Sheet).Y;

        return new Glimpse(edge, bottom, view.TranslatePoint(new Point(view.ViewportWidth, 0), Sheet).X, picture ? Photograph() : null);
    }

    /// <summary>Il foglio com'e' adesso, con la sua carta sotto, ai punti veri dello schermo.</summary>
    private RenderTargetBitmap Photograph()
    {
        DpiScale dpi = VisualTreeHelper.GetDpi(Sheet);
        Rect all = new(0, 0, Sheet.ActualWidth, Sheet.ActualHeight);
        DrawingVisual paint = new();

        using (DrawingContext ink = paint.RenderOpen())
        {
            ink.DrawRectangle(Paper.Background, null, all);
            ink.DrawRectangle(new VisualBrush(Sheet) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = all }, null, all);
        }

        RenderTargetBitmap picture = new(
            (int)Math.Ceiling(all.Width * dpi.DpiScaleX), (int)Math.Ceiling(all.Height * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        picture.Render(paint);
        picture.Freeze();
        return picture;
    }

    /// <summary>
    /// Lo strato delle immagini: sopra al testo e alle barre, sotto alla ricerca; dentro la carta
    /// (coi suoi angoli tondi) e senza la barra di scorrimento, che resta quella vera.
    /// </summary>
    private Canvas Cover(double top, double right)
    {
        double width = Sheet.ActualWidth, height = Sheet.ActualHeight;
        Canvas layer = new()
        {
            IsHitTestVisible = false,
            Clip = new CombinedGeometry(
                GeometryCombineMode.Intersect,
                new RectangleGeometry(new Rect(1, 1, Math.Max(0, width - 2), Math.Max(0, height - 2)), 13, 13),
                new RectangleGeometry(new Rect(0, top, Math.Max(0, right), Math.Max(0, height - top))))
        };
        Sheet.Children.Insert(Sheet.Children.IndexOf(CodeLayer) + 1, layer);
        return layer;
    }

    private static Image Piece(ImageSource picture)
    {
        Image piece = new() { Source = picture, Width = picture.Width, Height = picture.Height, Stretch = Stretch.Fill };
        RenderOptions.SetBitmapScalingMode(piece, BitmapScalingMode.NearestNeighbor);
        return piece;
    }

    /// <summary>Un'altezza portata sul punto vero dello schermo piu' vicino, perche' le immagini combacino.</summary>
    private double Snap(double y)
    {
        double scale = VisualTreeHelper.GetDpi(Sheet).DpiScaleY;
        return Math.Round(y * scale) / scale;
    }

    private void Start(CodeRoll roll, IAnimatable target, DependencyProperty property, DoubleAnimation move)
    {
        _roll = roll;

        if (_rollGuard is null)
        {
            _rollGuard = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
            _rollGuard.Tick += (_, _) => StopRoll();
        }

        _rollGuard.Stop();
        _rollGuard.Start();
        move.Completed += (_, _) =>
        {
            if (ReferenceEquals(_roll, roll))
            {
                StopRoll();
            }
        };
        target.BeginAnimation(property, move);
    }

    /// <summary>Via le immagini: resta il foglio vero, che e' gia' com'e' alla fine.</summary>
    private void StopRoll()
    {
        _rollGuard?.Stop();

        if (_roll is not { } roll)
        {
            return;
        }

        _roll = null;
        Sheet.Children.Remove(roll.Layer);
    }
}
