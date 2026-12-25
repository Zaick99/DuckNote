using DuckNote.Notes.Settings;

namespace DuckNote.Notes.Tests;

public sealed class SettingsSectionsTests
{
    private static readonly IReadOnlyList<SettingsSection> Sections = SettingsSections.All("Windows", ducks: true);

    private static readonly SettingEntry[] Entries =
    [
        new(SettingsSections.Look, "Tema", "Segue il sistema."),
        new(SettingsSections.Scan, "Attesa del ping", "In millisecondi."),
        new(SettingsSections.Scan, "Ping per host", ""),
        new(SettingsSections.Monitor, "Controlla da solo gli host della nota", "Il risultato si vede nei colori."),
        new(SettingsSections.Access, "Community SNMP", ""),
        new(SettingsSections.Updates, "Controlla all'avvio", "Se c'è una versione nuova si verifica con la sua impronta.")
    ];

    private static string[] Find(string wanted) => [.. SettingsSections.Find(Entries, Sections, wanted).Select(i => Entries[i].Label)];

    [Fact]
    public void Keys_are_unique_and_groups_stay_together()
    {
        Assert.Equal(Sections.Count, Sections.Select(s => s.Key).Distinct().Count());
        Assert.Equal(Sections.Count, Sections.Select(s => s.Title).Distinct().Count());
        List<string> runs = [];
        foreach (SettingsSection section in Sections)
        {
            if (runs.LastOrDefault() != section.Group) runs.Add(section.Group);
        }
        Assert.Equal(runs.Distinct().Count(), runs.Count);
    }

    [Fact]
    public void Names_that_start_with_the_word_come_first() => Assert.Equal(["Ping per host", "Attesa del ping"], Find("PING"));

    [Fact]
    public void Notes_and_sections_count_too()
    {
        Assert.Equal(["Controlla all'avvio"], Find("impronta"));
        Assert.Equal(["Tema"], Find("aspetto"));
        Assert.Equal(["Community SNMP"], Find("snmp comm"));
    }

    [Fact]
    public void Accents_and_case_do_not_matter() => Assert.Equal(["Ping per host", "Attesa del ping"], Find("velocita ping"));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("zebra")]
    public void Nothing_to_find(string wanted) => Assert.Empty(Find(wanted));
}
