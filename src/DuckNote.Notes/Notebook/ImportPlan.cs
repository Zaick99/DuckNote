using System.Globalization;
using DuckNote.Notes.Groups;

namespace DuckNote.Notes.Notebook;

/// <summary>
/// L'anteprima di un'importazione: quali fogli entrano, in quale libro, e se DuckNote controlla
/// in rete gli indirizzi che ci sono scritti (di suo no: lo si chiede). La stessa per la finestra
/// di Windows e per quella del Mac.
/// </summary>
public sealed class ImportPlan
{
    private readonly HashSet<string> _chosen;

    public ImportPlan(MarkdownImport import)
    {
        Import = import;
        _chosen = [.. import.Pages.Select(page => page.Id)];
    }

    public MarkdownImport Import { get; }

    /// <summary>Il libro in cui vanno i fogli; null: i loro libri, nuovi.</summary>
    public string? VolumeId { get; set; }

    /// <summary>Gli indirizzi dei fogli importati si controllano come quelli scritti a mano.</summary>
    public bool Check { get; set; }

    /// <summary>Si puo' scegliere un libro che c'e' gia': solo se non si importano piu' cartelle.</summary>
    public bool CanChooseBook => Import.Books.Count == 1;

    public int Count => _chosen.Count;

    /// <summary>Quanti indirizzi hanno i fogli scelti.</summary>
    public int Hosts => Import.HostsIn(_chosen);

    public bool IsChosen(ImportedPage page) => _chosen.Contains(page.Id);

    /// <summary>Vero o falso se il libro entra tutto o per niente, null se in parte.</summary>
    public bool? StateOf(ImportedBook book)
    {
        int count = book.Pages.Count(IsChosen);
        return count == 0 ? false : count == book.Pages.Count ? true : null;
    }

    public void Choose(ImportedPage page, bool on) => _ = on ? _chosen.Add(page.Id) : _chosen.Remove(page.Id);

    public void Choose(ImportedBook book, bool on)
    {
        foreach (ImportedPage page in book.Pages)
        {
            Choose(page, on);
        }
    }

    /// <summary>«3 libri · 24 fogli · 12 immagini e disegni»: quello che si e' trovato.</summary>
    public string Summary
    {
        get
        {
            int books = Import.Books.Count, pages = Import.Pages.Count();
            int insets = Import.Pages.Sum(page => page.Doc.Insets().Count());
            List<string> parts = [];

            if (books > 1)
            {
                parts.Add(L.F($"{books} libri"));
            }

            parts.Add(Sheets(pages));

            if (insets > 0)
            {
                parts.Add(insets == 1 ? L.T("1 immagine o disegno") : L.F($"{insets} immagini e disegni"));
            }

            return string.Join(" · ", parts);
        }
    }

    /// <summary>Il pulsante: «Importa 24 fogli».</summary>
    public string Action => _chosen.Count == 0 ? L.T("Importa") : L.F($"Importa {Sheets(_chosen.Count)}");

    /// <summary>Accanto all'interruttore dei controlli: quanti indirizzi, e cosa succede.</summary>
    public string CheckNote => L.F($"{(Hosts == 1 ? L.T("1 indirizzo scritto") : L.F(CultureInfo.CurrentCulture, $"{Hosts} indirizzi scritti"))} in queste pagine. Spento, DuckNote non li contatta da solo: si riprende quando vuoi, pagina per pagina.");

    private static string Sheets(int count) => count == 1 ? L.T("1 pagina") : L.F($"{count} pagine");

    /// <summary>Quello che si e' scelto, nella nota; torna gli id dei fogli entrati.</summary>
    public IReadOnlyList<string> Into(NoteArchive archive)
    {
        ArgumentNullException.ThrowIfNull(archive);
        IReadOnlyList<string> added = Import.Into(archive, _chosen, CanChooseBook ? VolumeId : null);

        // sospesi prima che la nota si riapra: nessun controllo fa in tempo a partire
        if (!Check && Hosts > 0)
        {
            HashSet<string> quiet = [.. ScanGroups.ReadQuiet(archive.Groups)];
            quiet.UnionWith(Import.Pages.Where(page => page.Hosts.Count > 0 && added.Contains(page.Id)).Select(page => page.Id));
            archive.Groups = ScanGroups.Write(ScanGroups.Read(archive.Groups), ScanGroups.ReadFlags(archive.Groups), quiet);
        }

        return added;
    }
}
