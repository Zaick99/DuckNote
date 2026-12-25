using System.Globalization;
using System.Text;

namespace DuckNote.Notes.Settings;

/// <summary>
/// Una sezione delle Impostazioni, uguale su Windows e su Mac: la chiave, il gruppo dell'elenco in
/// cui sta, il nome, il colore della sua tessera, l'illustrazione, cosa contiene in una riga, e
/// altre parole con cui la si cerca.
/// </summary>
public sealed record SettingsSection(string Key, string Group, string Title, string Tone, string Art, string About, string Words);

/// <summary>Un'impostazione che si puo' cercare: la sezione in cui sta, il suo nome e la sua nota.</summary>
public sealed record SettingEntry(string Section, string Label, string Note);

public static class SettingsSections
{
    public const string Look = "look";
    public const string Note = "note";
    public const string Monitor = "monitor";
    public const string Scan = "scan";
    public const string Probe = "probe";
    public const string Access = "access";
    public const string Vault = "vault";
    public const string Updates = "updates";
    public const string System = "system";

    /// <summary>Le sezioni nell'ordine dell'elenco; <paramref name="system"/> e' il nome del sistema ("macOS", "Windows").</summary>
    public static IReadOnlyList<SettingsSection> All(string system, bool ducks = false) =>
    [
        new(Look, "DuckNote", L.T("Aspetto"), "Indigo", "settings", ducks ? L.F($"La lingua, il tema chiaro, scuro o come {system}, e le papere sullo sfondo.") : L.F($"La lingua, e il tema chiaro, scuro o come {system}."), L.T("lingua inglese italiano tema colori giorno notte chiaro scuro")),
        new(Note, "DuckNote", L.T("Scrittura"), "Orange", "note", L.T("Quando si salva, quando una parola diventa un host, e i tasti rapidi."), L.T("nota salvataggio autosalvataggio tastiera")),
        new(Monitor, L.T("Rete"), L.T("Monitoraggio"), "Green", "network", L.T("Quanto fa DuckNote da solo verso la rete, e ogni quanto."), L.T("modo di lavorare solo appunti controlli manuali intervallo")),
        new(Scan, L.T("Rete"), L.T("Scansione"), "Blue", "hosts", L.T("Le porte da provare e il ritmo delle analisi."), L.T("analisi rete velocità tcp")),
        new(Probe, L.T("Rete"), L.T("Raccolta"), "Teal", "hosts", L.T("Cosa chiedere a ogni host: nomi, servizi, produttori."), L.T("informazioni inventario oui mac vendor")),
        new(Access, L.T("Rete"), L.T("Accessi"), "Purple", "password", L.T("Come DuckNote legge router, firewall, switch, access point e NAS: SNMP v1, v2c, v3 o l'API di UniFi e MikroTik."), L.T("credenziali community apparati")),
        new(Vault, L.T("Dati"), L.T("Cassaforte"), "Pink", "vault", string.Empty, L.T("password cifratura blocco sicurezza")),
        new(Updates, L.T("Dati"), L.T("Aggiornamenti"), "Blue", "done", L.T("La versione in uso, quella nuova quando c'è, e come verificarla."), L.T("versione release github")),
        new(System, L.T("Dati"), L.T("Sistema"), "Gray", "system", L.T("Cosa c'è nella nota, dove stanno i dati, e come toglierli."), L.T("informazioni cartella disinstallazione"))
    ];

    /// <summary>Quante voci mostra al piu' una ricerca.</summary>
    public const int MostFound = 12;

    /// <summary>
    /// Cerca fra le impostazioni: ogni parola scritta deve comparire nel nome, nella nota o nella
    /// sezione (accenti e maiuscole non contano). Prima i nomi che cominciano cosi', poi quelli che
    /// la contengono, poi chi la dice solo nella nota. Restituisce le posizioni in <paramref name="entries"/>.
    /// </summary>
    public static IReadOnlyList<int> Find(IReadOnlyList<SettingEntry> entries, IReadOnlyList<SettingsSection> sections, string wanted)
    {
        string[] words = Plain(wanted).Split(' ', StringSplitOptions.RemoveEmptyEntries);

        if (words.Length == 0)
        {
            return [];
        }

        Dictionary<string, string> places = sections.ToDictionary(section => section.Key, section => Plain($"{section.Title} {section.Words}"), StringComparer.Ordinal);
        List<(int Index, int Rank)> found = [];

        for (int i = 0; i < entries.Count; i++)
        {
            string label = Plain(entries[i].Label);
            string note = Plain(entries[i].Note);
            string place = places.GetValueOrDefault(entries[i].Section, string.Empty);

            if (!words.All(word => label.Contains(word, StringComparison.Ordinal) || note.Contains(word, StringComparison.Ordinal) || place.Contains(word, StringComparison.Ordinal)))
            {
                continue;
            }

            int rank = words.Any(word => label.StartsWith(word, StringComparison.Ordinal)) ? 0
                : words.All(word => label.Contains(word, StringComparison.Ordinal)) ? 1
                : words.Any(word => label.Contains(word, StringComparison.Ordinal)) ? 2
                : words.Any(word => note.Contains(word, StringComparison.Ordinal)) ? 3 : 4;
            found.Add((i, rank));
        }

        return [.. found.OrderBy(hit => hit.Rank).ThenBy(hit => hit.Index).Take(MostFound).Select(hit => hit.Index)];
    }

    /// <summary>Minuscole, senza accenti e senza segni: "Velocità (ms)" e "velocita ms" sono la stessa cosa.</summary>
    private static string Plain(string text)
    {
        StringBuilder plain = new(text.Length);

        foreach (char ch in text.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            char letter = char.ToLowerInvariant(ch);
            // dove il sistema non scompone le lettere (niente ICU) ci sono almeno quelle dell'italiano
            int accented = "àèéìíòóùú".IndexOf(letter, StringComparison.Ordinal);
            plain.Append(accented >= 0 ? "aeeiioouu"[accented] : char.IsLetterOrDigit(ch) ? letter : ' ');
        }

        return plain.ToString();
    }
}
