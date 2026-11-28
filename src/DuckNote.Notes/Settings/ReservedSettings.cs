using System.Text.Json;

namespace DuckNote.Notes.Settings;

/// <summary>
/// Le impostazioni che dicono qualcosa della rete di chi usa DuckNote: l'ultimo intervallo
/// analizzato, una community SNMP diversa da quella di fabbrica ("public"), un server DNS scelto a
/// mano. Senza cassaforte stanno in settings.json come sempre. Con la cassaforte stanno in una
/// sezione del contenitore, cifrata; in memoria solo mentre e' aperta, e settings.json (in chiaro)
/// le scrive vuote. Tema, finestre, tempi e il resto delle preferenze restano in settings.json.
/// </summary>
public static class ReservedSettings
{
    private const string DefaultCommunity = "public";

    private sealed record Values(string LastRange, string SnmpCommunity, string DnsServer);

    /// <summary>I valori riservati di adesso, in JSON (vuoto se sono tutti quelli di fabbrica).</summary>
    public static string Write(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        return Any(settings)
            ? JsonSerializer.Serialize(new Values(settings.LastRange, settings.SnmpCommunity, settings.DnsServer))
            : string.Empty;
    }

    /// <summary>C'e' almeno un valore riservato diverso da quello di fabbrica (da proteggere, o da migrare).</summary>
    public static bool Any(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return settings.LastRange.Length > 0 || settings.DnsServer.Length > 0
            || (settings.SnmpCommunity.Length > 0 && settings.SnmpCommunity != DefaultCommunity);
    }

    /// <summary>Rimette i valori di un JSON scritto da <see cref="Write"/>; un JSON vuoto o rovinato non cambia niente.</summary>
    public static void Read(AppSettings settings, string? json)
    {
        ArgumentNullException.ThrowIfNull(settings);

        if (string.IsNullOrWhiteSpace(json))
        {
            return;
        }

        try
        {
            if (JsonSerializer.Deserialize<Values>(json) is { } values)
            {
                settings.LastRange = values.LastRange ?? string.Empty;
                settings.SnmpCommunity = string.IsNullOrEmpty(values.SnmpCommunity) ? DefaultCommunity : values.SnmpCommunity;
                settings.DnsServer = values.DnsServer ?? string.Empty;
            }
        }
        catch (JsonException)
        {
        }
    }

    /// <summary>Toglie dalla memoria i valori riservati (al blocco): tornano quelli di fabbrica.</summary>
    public static void Clear(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        settings.LastRange = string.Empty;
        settings.SnmpCommunity = DefaultCommunity;
        settings.DnsServer = string.Empty;
    }

    /// <summary>Si attiva la cassaforte: i valori riservati passano a lei e settings.json li scrive vuoti.</summary>
    public static string Take(AppSettings settings)
    {
        string json = Write(settings);
        settings.KeepReservedOut = true;
        return json;
    }

    /// <summary>Si toglie la cassaforte: i valori riservati tornano in settings.json.</summary>
    public static void Give(AppSettings settings, string? json)
    {
        Read(settings, json);
        settings.KeepReservedOut = false;
    }
}
