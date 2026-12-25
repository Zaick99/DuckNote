using System.Globalization;
using System.Text.Json.Nodes;
using DuckNote.Notes.Calendar;
using DuckNote.Notes.Settings;

namespace DuckNote.Notes.Tests;

/// <summary>La vista del calendario e il paese delle festivita', come li ricorda DuckNote.</summary>
public class CalendarPrefsTests
{
    private static readonly CultureInfo Italy = CultureInfo.GetCultureInfo("it-IT");

    [Fact]
    public void Until_someone_chooses_the_month_and_the_holidays_of_the_computer()
    {
        AppSettings settings = new();
        Assert.Equal("month", CalendarPrefs.View(settings));
        Assert.Equal("IT", CalendarPrefs.Holidays(settings, Italy));
        Assert.Equal("FR", CalendarPrefs.Holidays(settings, CultureInfo.GetCultureInfo("fr-FR")));

        // un computer che non dice il paese: con l'app in italiano, le festivita' italiane
        Assert.Equal("IT", CalendarPrefs.Holidays(settings, CultureInfo.InvariantCulture));
    }

    [Fact]
    public void What_the_page_chooses_is_remembered()
    {
        AppSettings settings = new();
        Assert.True(CalendarPrefs.Apply(settings, JsonNode.Parse("""{"t":"prefs","view":"week","holidays":"US"}""")!));
        Assert.Equal(("week", "US"), (CalendarPrefs.View(settings), CalendarPrefs.Holidays(settings, Italy)));
        Assert.False(CalendarPrefs.Apply(settings, JsonNode.Parse("""{"view":"week","holidays":"US"}""")!));

        Assert.True(CalendarPrefs.Apply(settings, JsonNode.Parse("""{"view":"month","holidays":"none"}""")!));
        Assert.Equal(("month", string.Empty), (CalendarPrefs.View(settings), CalendarPrefs.Holidays(settings, Italy)));
    }

    [Theory]
    [InlineData("""{"view":7,"holidays":["IT"]}""")]
    [InlineData("""{"view":"giorno","holidays":"<script>"}""")]
    [InlineData("{}")]
    public void A_message_that_makes_no_sense_changes_nothing(string message)
    {
        AppSettings settings = new() { CalendarHolidays = "FR" };
        Assert.False(CalendarPrefs.Apply(settings, JsonNode.Parse(message)!));
        Assert.Equal("FR", settings.CalendarHolidays);
    }
}
