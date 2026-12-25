using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using DuckNote.App.Theme;
using DuckNote.App.Ui;
using DuckNote.Notes.Code;

namespace DuckNote.App.Editor;

/// <summary>
/// La barra in cima a un blocco di codice, come sul Mac: chiudi/apri, il nome dello script (si
/// scrive sul posto), quante righe (da chiuso), la lingua dei colori, Copia ed Elimina.
/// <para>
/// Non e' testo della nota: la pagina la posa sopra all'editor, sullo spazio che il blocco
/// lascia libero in cima (<see cref="CodeBlocks.OpenTop"/>), e le dice cosa mostrare
/// (<see cref="Show"/>). Quel che si chiede qui lo fa la pagina, che ascolta gli eventi: la
/// barra non tocca mai il documento.
/// </para>
/// </summary>
public sealed class CodeBar : Border
{
    /// <summary>L'altezza della barra, in punti del documento (con lo zoom cresce insieme al testo).</summary>
    public const double Tall = 30;

    private const string Shut = "";
    private const string CopyGlyph = "\uE8C8";
    private const string CopiedGlyph = "\uE73E";
    private const string DropGlyph = "\uE74D";

    private readonly Button _fold;
    private readonly TextBlock _chevron;
    private readonly TextBox _name;
    private readonly TextBlock _count;
    private readonly ComboBox _language;
    private readonly ComboBoxItem _auto;
    private readonly Button _copy;
    private readonly TextBlock _copyGlyph;
    private readonly Button _drop;
    private readonly ColumnDefinition _nameColumn;
    private readonly ColumnDefinition _gap;
    private readonly DispatcherTimer _typing = new() { Interval = TimeSpan.FromMilliseconds(700) };
    private readonly DispatcherTimer _copied = new() { Interval = TimeSpan.FromMilliseconds(1400) };

    private CodeHead _head = CodeHead.Plain;
    private CodeBlocks.Facts? _facts;
    private bool _readOnly;
    private bool _shown;
    private bool _filling;

    public CodeBar(Paragraph block)
    {
        Block = block;
        Height = Tall;
        Padding = new Thickness(4, 0, 6, 0);
        Background = Brushes.Transparent;
        BorderThickness = new Thickness(0, 0, 0, 1);
        SetResourceReference(BorderBrushProperty, "SeparatorSoft");
        SnapsToDevicePixels = true;
        Focusable = false;

        _chevron = new TextBlock { Text = Shut, FontSize = 10, HorizontalAlignment = HorizontalAlignment.Center };
        _chevron.SetResourceReference(StyleProperty, "Icon");
        _chevron.SetResourceReference(TextBlock.ForegroundProperty, "LabelTertiary");

        _fold = Tool(_chevron, "CodeBarBtn");
        _fold.Width = 22;
        _fold.Padding = new Thickness(0);
        _fold.Click += (_, _) => FoldWanted?.Invoke(this);

        _name = new TextBox { MaxLength = CodeHead.MostName, MinWidth = 60, Margin = new Thickness(2, 0, 6, 0) };
        _name.SetResourceReference(StyleProperty, "CodeBarName");
        AutomationProperties.SetName(_name, L.T("Nome dello script"));
        _name.TextChanged += OnNameTyped;
        _name.PreviewKeyDown += OnNameKey;
        _name.LostKeyboardFocus += (_, _) => CommitName(leaving: true);

        _count = new TextBlock
        {
            FontSize = 11,
            FontWeight = FontWeights.Medium,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 6, 0),
            Visibility = Visibility.Collapsed
        };
        _count.SetResourceReference(TextBlock.ForegroundProperty, "LabelTertiary");
        _count.SetResourceReference(TextBlock.FontFamilyProperty, "FText");

        _auto = new ComboBoxItem { Content = CodeLanguages.AutoLabel, Tag = string.Empty };
        _language = new ComboBox { Margin = new Thickness(0, 0, 2, 0), ToolTip = L.T("Lingua dei colori") };
        _language.SetResourceReference(StyleProperty, "CodeBarCombo");
        AutomationProperties.SetName(_language, L.T("Lingua dei colori"));
        _language.Items.Add(_auto);

        foreach (CodeLanguage language in CodeLanguages.All)
        {
            _language.Items.Add(new ComboBoxItem { Content = CodeLanguages.Label(language), Tag = CodeLanguages.Id(language) });
        }

        _language.SelectedIndex = 0;
        _language.SelectionChanged += OnLanguageChosen;

        // icone, come il resto della barra: il nome resta nel suggerimento e per chi non le vede
        _copyGlyph = Glyph(CopyGlyph);
        _copy = Tool(_copyGlyph, "CodeBarBtn");
        _copy.ToolTip = L.T("Copia tutto il codice");
        _copy.Width = 24;
        _copy.Padding = new Thickness(0);
        _copy.Margin = new Thickness(0, 0, 2, 0);
        AutomationProperties.SetName(_copy, L.T("Copia"));
        _copy.Click += (_, _) => CopyWanted?.Invoke(this);

        _drop = Tool(Glyph(DropGlyph), "CodeBarDrop");
        _drop.ToolTip = L.T("Elimina il blocco di codice");
        _drop.Width = 24;
        _drop.Padding = new Thickness(0);
        AutomationProperties.SetName(_drop, L.T("Elimina"));
        _drop.Click += (_, _) => DropWanted?.Invoke(this);

        StackPanel tools = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        tools.Children.Add(_language);
        tools.Children.Add(_copy);
        tools.Children.Add(_drop);

        _nameColumn = new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) };
        _gap = new ColumnDefinition { Width = new GridLength(0) };

        Grid row = new();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(_nameColumn);
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(_gap);
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        Place(row, _fold, 0);
        Place(row, _name, 1);
        Place(row, _count, 2);
        Place(row, tools, 4);
        Child = row;

        _typing.Tick += (_, _) => CommitName(leaving: false);
        _copied.Tick += (_, _) => Uncopied();
        SizeChanged += (_, _) => FitName();
        Unloaded += (_, _) =>
        {
            _copied.Stop();
            CommitName(leaving: false);
        };
    }

    /// <summary>Il blocco di cui e' la barra.</summary>
    public Paragraph Block { get; }

    /// <summary>Chiudere o aprire il blocco.</summary>
    public event Action<CodeBar>? FoldWanted;

    /// <summary>Copiare tutto il codice.</summary>
    public event Action<CodeBar>? CopyWanted;

    /// <summary>Eliminare il blocco (con Ctrl+Z torna).</summary>
    public event Action<CodeBar>? DropWanted;

    /// <summary>Il nome scritto (gia' in ordine: una riga, al massimo 120 caratteri).</summary>
    public event Action<CodeBar, string>? Renamed;

    /// <summary>La lingua scelta: un id di CodeLanguages, o vuoto per "Automatica".</summary>
    public event Action<CodeBar, string>? Relanguaged;

    /// <summary>Invio, Esc o freccia giu' nel nome: si torna a scrivere nella nota.</summary>
    public event Action<CodeBar>? LeaveWanted;

    /// <summary>Si sta scrivendo il nome: la pagina non lo deve riscrivere sotto le dita.</summary>
    public bool IsEditing => _name.IsKeyboardFocusWithin;

    /// <summary>L'elenco delle lingue e' aperto (la rotellina e' sua, non del foglio).</summary>
    public bool IsChoosing => _language.IsDropDownOpen;

    /// <summary>Mostra lo stato del blocco: nome, lingua, chiuso o aperto, quante righe.</summary>
    public void Show(CodeHead head, CodeBlocks.Facts facts, bool readOnly)
    {
        if (_shown && head == _head && facts == _facts && readOnly == _readOnly)
        {
            return;
        }

        bool turned = _shown && head.Folded != _head.Folded;
        _shown = true;
        _head = head;
        _facts = facts;
        _readOnly = readOnly;
        bool folded = head.Folded;

        // la freccia gira invece di cambiare, e quel che entra nella barra compare in dissolvenza
        Fx.Turn(_chevron, !folded);

        if (turned)
        {
            (folded ? (UIElement)_count : _language).BeginAnimation(OpacityProperty, Motion.Slide(0, 1, 200, Motion.Ease()));
        }

        string fold = folded ? L.T("Mostra il codice") : L.T("Nascondi il codice (resta il nome)");
        _fold.ToolTip = fold;
        AutomationProperties.SetName(_fold, fold);
        _fold.IsEnabled = !readOnly;

        _filling = true;

        try
        {
            if (!IsEditing && _name.Text != head.Name)
            {
                _name.Text = head.Name;
            }

            string guessed = facts.Guessed != CodeLanguage.Plain ? CodeLanguages.Label(facts.Guessed) : string.Empty;
            _auto.Content = guessed.Length > 0 ? $"{CodeLanguages.AutoLabel} · {guessed}" : CodeLanguages.AutoLabel;

            int wanted = 0;

            for (int i = 1; i < _language.Items.Count; i++)
            {
                if (_language.Items[i] is ComboBoxItem { Tag: string id } && id == head.Language)
                {
                    wanted = i;
                    break;
                }
            }

            if (_language.SelectedIndex != wanted)
            {
                _language.SelectedIndex = wanted;
            }
            else if (wanted == 0)
            {
                // la scritta chiusa mostra la copia fatta alla scelta: si rifa' col testo nuovo
                _language.SelectedIndex = -1;
                _language.SelectedIndex = 0;
            }
        }
        finally
        {
            _filling = false;
        }

        _name.IsReadOnly = readOnly;
        _name.Tag = folded ? CodeBlocks.Label(head, facts.Guessed) : L.T("Nome dello script");
        _name.ToolTip = head.Name.Length > 0 ? L.F($"Nome dello script: {head.Name}") : readOnly ? null : L.T("Scrivi il nome dello script");

        _count.Text = folded ? CodeBlocks.Lines(facts.Lines) : string.Empty;
        _count.Visibility = folded ? Visibility.Visible : Visibility.Collapsed;
        _language.Visibility = folded ? Visibility.Collapsed : Visibility.Visible;
        _language.IsEnabled = !readOnly;
        _drop.IsEnabled = !readOnly;

        // aperto il nome prende tutta la riga; chiuso e' una scritta seguita dalle righe
        _nameColumn.Width = folded ? GridLength.Auto : new GridLength(1, GridUnitType.Star);
        _gap.Width = folded ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        _name.HorizontalAlignment = folded ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
        BorderThickness = new Thickness(0, 0, 0, folded ? 0 : 1);
        FitName();
    }

    /// <summary>Il nome scritto e non ancora passato al blocco ci va adesso (prima di cambiare foglio).</summary>
    public void Commit() => CommitName(leaving: false);

    /// <summary>Il codice e' negli appunti: il pulsante lo dice per un momento.</summary>
    public void Copied()
    {
        _copyGlyph.Text = CopiedGlyph;
        _copy.ToolTip = L.T("Copiato negli appunti");
        AutomationProperties.SetName(_copy, L.T("Copiato"));
        _copy.SetResourceReference(Control.BackgroundProperty, "AccentSoft");
        _copy.SetResourceReference(Control.ForegroundProperty, "AccentInk");
        _copied.Stop();
        _copied.Start();
    }

    /// <summary>Il cursore nel nome, tutto scelto: per rinominare da tastiera o dal menu.</summary>
    public void FocusName()
    {
        if (_readOnly)
        {
            return;
        }

        _name.Focus();
        _name.SelectAll();
    }

    private void Uncopied()
    {
        _copied.Stop();
        _copyGlyph.Text = CopyGlyph;
        _copy.ToolTip = L.T("Copia tutto il codice");
        AutomationProperties.SetName(_copy, L.T("Copia"));
        _copy.ClearValue(Control.BackgroundProperty);
        _copy.ClearValue(Control.ForegroundProperty);
    }

    private void FitName()
    {
        // chiuso, il nome lascia posto al conteggio e ai pulsanti (come il 60% del Mac)
        _name.MaxWidth = _head.Folded ? Math.Max(80, ActualWidth * 0.6) : double.PositiveInfinity;
    }

    private void OnNameTyped(object sender, TextChangedEventArgs e)
    {
        if (_filling || _readOnly || !IsEditing)
        {
            return;
        }

        _typing.Stop();
        _typing.Start();
    }

    /// <summary>
    /// Il nome scritto va nel blocco: dopo una pausa, uscendo dalla casella, con Invio. Chi esce
    /// (<paramref name="leaving"/>) vede il nome come e' stato tenuto: spazi in fila, a capo.
    /// </summary>
    private void CommitName(bool leaving)
    {
        _typing.Stop();

        if (_readOnly || !_shown)
        {
            return;
        }

        string name = CodeHead.TidyName(_name.Text);

        if (name != _head.Name)
        {
            Renamed?.Invoke(this, name);
        }

        if (leaving && _name.Text != name)
        {
            _filling = true;
            _name.Text = name;
            _filling = false;
        }
    }

    private void OnNameKey(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Return or Key.Escape or Key.Down) || Keyboard.Modifiers != ModifierKeys.None)
        {
            return;
        }

        e.Handled = true;
        CommitName(leaving: true);
        LeaveWanted?.Invoke(this);
    }

    private void OnLanguageChosen(object sender, SelectionChangedEventArgs e)
    {
        if (_filling || _readOnly || _language.SelectedItem is not ComboBoxItem { Tag: string id } || id == _head.Language)
        {
            return;
        }

        Relanguaged?.Invoke(this, id);
    }

    private static TextBlock Glyph(string glyph)
    {
        TextBlock face = new() { Text = glyph, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center };
        face.SetResourceReference(StyleProperty, "Icon");
        return face;
    }

    private static Button Tool(object content, string style)
    {
        Button button = new() { Content = content };
        button.SetResourceReference(StyleProperty, style);
        AutomationProperties.SetName(button, content as string ?? string.Empty);
        return button;
    }

    private static void Place(Grid grid, UIElement child, int column)
    {
        Grid.SetColumn(child, column);
        grid.Children.Add(child);
    }
}
