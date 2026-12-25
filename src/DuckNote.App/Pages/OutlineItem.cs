using System.Globalization;
using System.Windows;
using System.Windows.Media;
using DuckNote.App.Ui;
using DuckNote.Notes.Outline;

namespace DuckNote.App.Pages;

/// <summary>
/// Una riga dell'indice come la mostra la lista: il libro, il foglio con l'inizio del suo testo, un
/// titolo del testo lungo il filo che scende dal suo foglio.
/// </summary>
public sealed class OutlineItem : Observable
{
    // le misure della riga: il rientro di un foglio, la colonna della freccina e la tessera
    private const double SheetIndent = 8;
    private const double Fold = 16;
    private const double TileCentre = 14;

    private bool _editing;
    private bool _favorite;
    private bool _quiet;
    private bool? _turned;

    public OutlineItem(OutlineRow row) => Row = row;

    public OutlineRow Row { get; private set; }

    public string Key => Row.Key;

    public string Title => Row.Title;

    /// <summary>La prima riga del testo che dice qualcosa, o quella con la parola cercata.</summary>
    public string Preview => Row.Preview.Length > 0 ? Row.Preview : L.T("Nessun altro testo");

    public string Pages => Row.Pages.ToString(CultureInfo.CurrentCulture);

    public double RowHeight => Row.IsVolume ? 34 : Row.IsPage ? 44 : 25;

    private bool Heading => !Row.IsPage && !Row.IsVolume;

    public double Indent => Row.IsVolume ? 0 : Row.IsPage ? SheetIndent : SheetIndent + Fold + TileCentre + (Row.Level == 2 ? 12 : 0);

    /// <summary>Il filo passa sotto il centro della tessera e si ferma prima della fine sull'ultimo titolo.</summary>
    public Thickness ThreadMargin => new(SheetIndent + Fold + TileCentre - 1, 0, 0, Row.IsLast && !Row.IsOpen ? 5 : 0);

    public Visibility ThreadVis => Heading ? Visibility.Visible : Visibility.Collapsed;

    public Visibility TileVis => Heading ? Visibility.Collapsed : Visibility.Visible;

    public Visibility BookVis => Row.IsVolume ? Visibility.Visible : Visibility.Collapsed;

    public Visibility SheetVis => Row.IsPage ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>
    /// Il colore della tessera: ogni libro il suo, diverso dagli altri e sempre lo stesso anche
    /// dopo un riavvio; le pagine quello del loro libro, tenue (<see cref="OutlineTree.Colours"/>).
    /// </summary>
    public Brush? Tile => Find(ToneOf(Row.Colour) + (Row.IsVolume ? string.Empty : "Soft"));

    /// <summary>Il foglietto disegnato sulla tessera di una pagina.</summary>
    public Brush? Ink => Find(ToneOf(Row.Colour));

    public Brush? Tone => Find(Heading ? "LabelSecondary" : "Label");

    /// <summary>Il suggerimento nella casella del nome.</summary>
    public string Hint => Row.IsVolume ? L.T("Nome del libro") : L.T("Nome della pagina");

    public string AddTip => L.F($"Nuova pagina in «{Row.Title}»");

    private static readonly string[] TileTokens = ["Orange", "Blue", "Green", "Pink", "Purple", "Teal", "Red", "Indigo", "Yellow"];

    /// <summary>Il colore del tema che spetta a un libro.</summary>
    public static string ToneOf(int colour) => TileTokens[colour % TileTokens.Length];

    private static Brush? Find(string key) => Application.Current?.TryFindResource(key) as Brush;

    public double Size => Row.IsVolume ? 13 : Row.IsPage ? 12.5 : Row.Level == 1 ? 12 : 11.5;

    public FontWeight Weight => Row.IsVolume ? FontWeights.Bold : Row.IsPage ? FontWeights.SemiBold : Row.Level == 1 ? FontWeights.Medium : FontWeights.Normal;

    public Visibility ToggleVis => Row.HasChildren ? Visibility.Visible : Visibility.Hidden;

    /// <summary>
    /// La freccina girata verso il basso: di solito com'e' il ramo, ma chiudendolo si gira subito,
    /// mentre le righe si stanno ancora richiudendo.
    /// </summary>
    public bool Turned => _turned ?? Row.IsOpen;

    public void Turn(bool open)
    {
        _turned = open;
        Raise(nameof(Turned));
    }

    public string Badge => Row.Hits.ToString(CultureInfo.CurrentCulture);

    public Visibility BadgeVis => Row.Hits > 0 ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Il foglio e' fra i preferiti: la stella in fondo alla riga.</summary>
    public bool Favorite
    {
        get => _favorite;
        set
        {
            if (_favorite != value)
            {
                _favorite = value;
                Raise(nameof(StarVis));
            }
        }
    }

    /// <summary>I controlli di rete del foglio sono sospesi: il segno di pausa in fondo alla riga.</summary>
    public bool Quiet
    {
        get => _quiet;
        set
        {
            if (_quiet != value)
            {
                _quiet = value;
                Raise(nameof(QuietVis));
            }
        }
    }

    public Visibility QuietVis => _quiet && Row.IsPage && Row.Hits == 0 ? Visibility.Visible : Visibility.Collapsed;

    public Visibility StarVis => _favorite && Row.IsPage && Row.Hits == 0 ? Visibility.Visible : Visibility.Collapsed;

    public bool Editing
    {
        get => _editing;
        set
        {
            _editing = value;
            Raise(nameof(EditVis));
            Raise(nameof(LabelVis));
        }
    }

    public Visibility EditVis => _editing ? Visibility.Visible : Visibility.Collapsed;

    public Visibility LabelVis => _editing ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>La riga di adesso. Se dice le stesse cose non si ridisegna niente.</summary>
    public void Update(OutlineRow row)
    {
        // il confronto di un record guarda la lista per riferimento: quella della riga di prima
        bool same = Row == (row with { Continues = Row.Continues });
        bool turned = Turned;
        Row = row;
        _turned = null;

        if (!same)
        {
            RaiseAll();
        }
        else if (turned != Turned)
        {
            Raise(nameof(Turned));
        }
    }

    /// <summary>Il tema e' cambiato: i colori si rileggono.</summary>
    public void Repaint() => RaiseAll();
}
