using System.Globalization;
using DuckNote.Notes.Groups;

namespace DuckNote.App.Scanning;

/// <summary>I filtri di stato della tabella degli host.</summary>
public enum HostState
{
    All,
    Up,
    Down,
    Wait
}

/// <summary>
/// Un gruppo come lo mostra il pannello della pagina Rete: il nome, il colore, quanti host e in
/// che stato, se il monitoraggio li controlla e, per i gruppi propri, i bersagli. Senza
/// <see cref="Switch"/> il gruppo non ha un interruttore suo (la Mappa segue quello della Nota).
/// </summary>
public sealed record GroupView(
    string Id,
    string Name,
    string Tone,
    string Icon,
    string Hint,
    int Total,
    int Up,
    int Down,
    int Wait,
    bool Monitor,
    bool Editable,
    IReadOnlyList<string> Targets,
    bool Switch = true);

/// <summary>
/// I gruppi del pannello della pagina Rete, in ordine: Tutti, Nota, Mappa, i gruppi propri,
/// Ricerca. Niente interfaccia qui: lo usano le due app. Tutti e' l'interruttore del monitoraggio
/// intero; Nota e Ricerca hanno il loro nella nota (<see cref="ScanGroupFlags"/>); i gruppi propri
/// il loro; la Mappa e' una parte della Nota e segue il suo.
/// </summary>
public static class GroupViews
{
    /// <summary>Tutti gli host della tabella.</summary>
    public const string All = "*";

    /// <summary>
    /// La Ricerca: gli host trovati al volo (Analizza dalla barra in alto, la rete di una zona
    /// della mappa) fuori dalla nota e da ogni gruppo. E' di passaggio: non si salva.
    /// </summary>
    public const string Found = "-";

    /// <summary>Gli host che stanno sulle mappe della nota (una parte della Nota).</summary>
    public const string Mapped = "~";

    /// <summary>
    /// I colori dei gruppi propri, in giro. Il verde acqua e' della Mappa (come la sua voce nel
    /// menu laterale) e non gira: due tessere uguali di fila sembrerebbero lo stesso gruppo.
    /// </summary>
    private static readonly string[] Tones = ["Purple", "Indigo", "Pink", "Green", "Yellow", "Blue", "Red"];

    public static bool Matches(HostState state, HostRow row) => state switch
    {
        HostState.Up => row.IsUp,
        HostState.Down => row.IsDown,
        HostState.Wait => row.NeedsCheck,
        _ => true
    };

    /// <summary>
    /// L'host sta nel gruppo. In Tutti non ci sono gli host dei gruppi con l'interruttore spento
    /// (<see cref="GroupHosts.Silenced"/>): scegliendo il loro gruppo si vedono.
    /// </summary>
    public static bool InGroup(string id, HostRow row, GroupHosts groups) => id switch
    {
        All => !groups.Silenced(row),
        ScanGroups.Note => row.InSheets,
        Mapped => row.OnMap,
        Found => Passing(row, groups),
        _ => groups.Find(id) is { } group && groups.Contains(group, row)
    };

    /// <summary>
    /// Di passaggio: trovato al volo e da nessun'altra parte, ne' nella nota (fogli e mappe) ne' in
    /// un gruppo. Sta nella Ricerca, non si salva con l'ultima scansione e non lascia niente nella
    /// nota (i certificati non entrano nel calendario).
    /// </summary>
    public static bool Passing(HostRow row, GroupHosts groups) => !row.FromNote && !groups.InAny(row);

    /// <summary>
    /// Gli host che si seguono: quelli di Tutti, senza i gruppi spenti. Il riquadro del
    /// monitoraggio, la voce Rete e la testata contano questi, come il filtro Tutti.
    /// </summary>
    public static (int All, int Up, int Down, int Wait) Followed(IEnumerable<HostRow> rows, GroupHosts groups) =>
        Count(rows.Where(row => !groups.Silenced(row)));

    /// <summary>La riga sotto il titolo della pagina Rete: gli host seguiti, e a parte quelli dei gruppi spenti.</summary>
    public static string Summary(IReadOnlyCollection<HostRow> rows, GroupHosts groups)
    {
        if (rows.Count == 0)
        {
            return L.T("Nessun host ancora");
        }

        (int all, int up, _, _) = Followed(rows, groups);
        int fromNote = rows.Count(row => row.FromNote && !groups.Silenced(row));
        string hosts = all == 1 ? L.T("1 host") : L.F(CultureInfo.CurrentCulture, $"{all} host");

        // quanti vengono dalla nota si dice solo quando non sono tutti: la riga e' corta
        string text = (fromNote == all ? hosts : L.F(CultureInfo.CurrentCulture, $"{hosts}, {fromNote} dalla nota"))
            + L.F(CultureInfo.CurrentCulture, $" · {up} attivi");
        int paused = rows.Count - all;
        return paused == 0 ? text : text + L.F(CultureInfo.CurrentCulture, $" · {paused} in pausa");
    }

    /// <summary>Il colore di un gruppo, per il pannello e per i suoi host.</summary>
    public static string ToneOf(string id, GroupHosts groups) => id switch
    {
        All => "Blue",
        ScanGroups.Note => "Orange",
        Mapped => "Teal",
        Found => "Gray",
        _ => Tones[Math.Max(0, IndexOf(groups, id)) % Tones.Length]
    };

    /// <summary>
    /// I gruppi da mostrare, coi conteggi presi da <paramref name="rows"/> (gia' filtrate dalla
    /// ricerca, se c'e'). La Ricerca compare solo se ha host; la Mappa se la nota ha apparati
    /// con un indirizzo (<paramref name="map"/>: anche se il filtro li nasconde tutti).
    /// </summary>
    public static IReadOnlyList<GroupView> Build(
        IReadOnlyList<HostRow> rows, GroupHosts groups, bool monitorAll, ScanGroupFlags flags, bool map = false, bool keepFound = false)
    {
        List<GroupView> views =
        [
            View(All, L.T("Tutti"), "network", L.T("Gli host della nota, dei gruppi accesi e della ricerca"), rows.Where(row => !groups.Silenced(row)), monitorAll, editable: false, [], groups),
            View(ScanGroups.Note, L.T("Nota"), "note", L.T("Gli indirizzi scritti nelle pagine della nota (quelli delle mappe sono in Mappa; il suo interruttore vale per tutti e due)"), rows.Where(row => row.InSheets), flags.NoteMonitor, editable: false, [], groups),
        ];

        if (map || rows.Any(row => row.OnMap))
        {
            views.Add(View(Mapped, L.T("Mappa"), "map", L.T("Gli apparati disegnati sulle mappe della nota: sono nella Nota e si controllano col suo interruttore"),
                rows.Where(row => row.OnMap), flags.NoteMonitor, editable: false, [], groups) with { Switch = false });
        }

        foreach (ScanGroup group in groups.All)
        {
            string hint = group.Targets.Count == 0 ? L.T("Vuoto: aggiungi reti o indirizzi con Modifica") : string.Join(", ", group.Targets);
            views.Add(View(group.Id, group.Name, "group", hint, rows.Where(row => groups.Contains(group, row)), group.Monitor, editable: true, group.Targets, groups));
        }

        List<HostRow> found = [.. rows.Where(row => Passing(row, groups))];

        if (found.Count > 0)
        {
            views.Add(View(Found, L.T("Ricerca"), "search", keepFound
                ? L.T("Trovati al volo (Analizza nella barra in alto, o la rete di una zona della mappa), fuori dalla nota e dai gruppi: restano anche alla prossima apertura")
                : L.T("Trovati al volo (Analizza nella barra in alto, o la rete di una zona della mappa), fuori dalla nota e dai gruppi: restano finché DuckNote è aperto e non si salvano"), found, flags.FoundMonitor, editable: false, [], groups));
        }

        return views;
    }

    /// <summary>Gli stessi bersagli, in qualsiasi ordine (maiuscole o minuscole non contano).</summary>
    public static bool SameTargets(ScanGroup before, ScanGroup after) =>
        before.Targets.Order(StringComparer.OrdinalIgnoreCase).SequenceEqual(after.Targets.Order(StringComparer.OrdinalIgnoreCase), StringComparer.OrdinalIgnoreCase);

    /// <summary>I bersagli che il gruppo ha adesso e prima non aveva.</summary>
    public static IReadOnlyList<string> AddedTargets(ScanGroup before, ScanGroup after) =>
        [.. after.Targets.Except(before.Targets, StringComparer.OrdinalIgnoreCase)];

    /// <summary>
    /// Il gruppo salvato (nuovo se <paramref name="before"/> e' null) va analizzato subito: ha
    /// l'interruttore acceso e bersagli, ed e' nuovo, appena acceso o con bersagli cambiati.
    /// </summary>
    public static bool ScanAfterSave(ScanGroup? before, ScanGroup after) =>
        after.Monitor && after.Targets.Count > 0 && (before is null || !before.Monitor || !SameTargets(before, after));

    /// <summary>Quanti host in ogni stato: per i numeri dei filtri, dentro il gruppo scelto.</summary>
    public static (int All, int Up, int Down, int Wait) Count(IEnumerable<HostRow> rows)
    {
        int all = 0, up = 0, down = 0, wait = 0;

        foreach (HostRow row in rows)
        {
            all++;
            up += row.IsUp ? 1 : 0;
            down += row.IsDown ? 1 : 0;
            wait += row.NeedsCheck ? 1 : 0;
        }

        return (all, up, down, wait);
    }

    private static GroupView View(
        string id, string name, string icon, string hint, IEnumerable<HostRow> rows, bool monitor, bool editable,
        IReadOnlyList<string> targets, GroupHosts groups)
    {
        (int all, int up, int down, int wait) = Count(rows);
        return new GroupView(id, name, ToneOf(id, groups), icon, hint, all, up, down, wait, monitor, editable, targets);
    }

    private static int IndexOf(GroupHosts groups, string id)
    {
        IReadOnlyList<ScanGroup> all = groups.All;

        for (int i = 0; i < all.Count; i++)
        {
            if (all[i].Id == id)
            {
                return i;
            }
        }

        return -1;
    }
}
