using System.Globalization;
using System.Text.Json.Nodes;
using DuckNote.Notes.Settings;

namespace DuckNote.Notes.Calendar;

/// <summary>
/// Come si guarda il calendario: per mese o per settimana, e di quale paese sono le festivita'.
/// Lo sceglie la pagina (messaggio "prefs") e lo ricordano le impostazioni, uguale sul Mac e su
/// Windows. Le festivita' le calcola la pagina (Web/src/calendar/holidays.js).
/// </summary>
public static class CalendarPrefs
{
    public const string Month = "month";
    public const string Week = "week";

    /// <summary>Nelle impostazioni: le festivita' non si vogliono (vuoto: nessuno ha ancora scelto).</summary>
    public const string NoHolidays = "none";

    public static string View(AppSettings settings) => settings.CalendarView == Week ? Week : Month;

    /// <summary>
    /// Il paese delle festivita' per la pagina: quello scelto, o finche' nessuno sceglie quello del
    /// computer (la pagina ignora un paese che non conosce); vuoto se non si vogliono.
    /// </summary>
    public static string Holidays(AppSettings settings, CultureInfo system) => settings.CalendarHolidays switch
    {
        NoHolidays => string.Empty,
        { Length: 2 } region => region,
        // un computer senza un paese, e l'app in italiano: le festivita' italiane
        _ => Region(system) is { Length: > 0 } region ? region : L.Code == L.Italian ? "IT" : string.Empty
    };

    /// <summary>La scelta fatta nella pagina; falso se non cambia niente (o se non si capisce).</summary>
    public static bool Apply(AppSettings settings, JsonNode message)
    {
        string view = Text(message["view"]) == Week ? Week : Month;
        string holidays = Text(message["holidays"]);

        if (holidays != NoHolidays && !(holidays.Length == 2 && holidays.All(char.IsAsciiLetterUpper)))
        {
            holidays = settings.CalendarHolidays;
        }

        if (settings.CalendarView == view && settings.CalendarHolidays == holidays)
        {
            return false;
        }

        settings.CalendarView = view;
        settings.CalendarHolidays = holidays;
        return true;
    }

    private static string Text(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue(out string? text) ? text : string.Empty;

    /// <summary>La sigla del paese di una cultura ("it-IT" → "IT"); vuota se la cultura non ne ha uno.</summary>
    private static string Region(CultureInfo culture)
    {
        try
        {
            return new RegionInfo(culture.Name).TwoLetterISORegionName;
        }
        catch (ArgumentException)
        {
            return string.Empty;
        }
    }
}
