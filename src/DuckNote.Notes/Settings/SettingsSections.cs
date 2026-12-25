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
        new(Look, "DuckNote", "Aspetto", "Indigo", "settings", ducks ? $"Tema chiaro, scuro o come {system}, e le papere sullo sfondo." : $"Tema chiaro, scuro o come {system}.", "tema colori giorno notte chiaro scuro"),
        new(Note, "DuckNote", "Scrittura", "Orange", "note", "Quando si salva, quando una parola diventa un host, e i tasti rapidi.", "nota salvataggio autosalvataggio tastiera"),
        new(Monitor, "Rete", "Monitoraggio", "Green", "network", "Quanto fa DuckNote da solo verso la rete, e ogni quanto.", "modo di lavorare solo appunti controlli manuali intervallo"),
        new(Scan, "Rete", "Scansione", "Blue", "hosts", "Le porte da provare e il ritmo delle analisi.", "analisi rete velocità tcp"),
        new(Probe, "Rete", "Raccolta", "Teal", "hosts", "Cosa chiedere a ogni host: nomi, servizi, produttori.", "informazioni inventario oui mac vendor"),
        new(Access, "Rete", "Accessi", "Purple", "password", "Come DuckNote legge router, firewall, switch, access point e NAS: SNMP v1, v2c, v3 o l'API di UniFi e MikroTik.", "credenziali community apparati"),
        new(Vault, "Dati", "Cassaforte", "Pink", "vault", string.Empty, "password cifratura blocco sicurezza"),
        new(Updates, "Dati", "Aggiornamenti", "Blue", "done", "La versione in uso, quella nuova quando c'è, e come verificarla.", "versione release github"),
        new(System, "Dati", "Sistema", "Gray", "system", "Cosa c'è nella nota, dove stanno i dati, e come toglierli.", "informazioni cartella disinstallazione")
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
