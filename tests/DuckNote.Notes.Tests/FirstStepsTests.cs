using DuckNote.Notes.Notebook;
using DuckNote.Notes.Settings;
using DuckNote.Notes.Sheets;
using DuckNote.Words;
using MacNotebook = DuckNote.Desktop.Notes.Notebook;
using MacWelcome = DuckNote.Desktop.Notes.Welcome;

namespace DuckNote.Notes.Tests;

/// <summary>I primi avvii: una domanda alla volta, ognuna una volta sola, e la pagina di benvenuto.</summary>
[Collection(nameof(English))]
public sealed class FirstStepsTests : IDisposable
{
    public void Dispose() => L.Use(L.Italian);

    [Theory]
    [InlineData(WorkModes.Manual, false)]
    [InlineData(WorkModes.Notes, false)]
    [InlineData(WorkModes.Monitor, true)]
    public void How_you_work_wins_over_a_monitor_left_on(string mode, bool monitored) =>
        Assert.Equal(monitored, new AppSettings { WorkMode = mode, MonitorEnabled = true }.Sane().MonitorEnabled);

    [Fact]
    public void The_questions_come_one_at_a_time_and_closing_one_is_an_answer()
    {
        AppSettings settings = new();
        List<FirstStep> asked = [];

        while (FirstSteps.Next(settings, vault: false, "it") is not FirstStep.None and var step)
        {
            asked.Add(step);
            Assert.True(asked.Count < 9);
            (string title, string text) = FirstSteps.Words(step, settings.WorkMode);
            Assert.NotEmpty(title);
            Assert.NotEmpty(text);
            FirstSteps.Answer(settings, step);
        }

        Assert.Equal([FirstStep.Language, FirstStep.WorkMode, FirstStep.Vault], asked);
    }

    [Theory]
    [InlineData("en", "fr", false, FirstStep.WorkMode)]
    [InlineData("it", "it", false, FirstStep.WorkMode)]
    [InlineData("en", "it", true, FirstStep.Language)]
    public void Italian_is_offered_only_to_who_has_an_italian_computer_and_an_english_app(string language, string system, bool vault, FirstStep first) =>
        Assert.Equal(first, FirstSteps.Next(new AppSettings { Language = language }, vault, system));

    [Fact]
    public void Who_already_has_a_password_is_not_asked_for_one() =>
        Assert.Equal(FirstStep.None, FirstSteps.Next(new AppSettings { WorkModeChosen = true }, vault: true, "en"));

    [Fact]
    public void The_question_on_the_network_explains_the_three_ways_and_says_which_is_on()
    {
        string[] lines = FirstSteps.Words(FirstStep.WorkMode, WorkModes.Manual).Text.Split('\n');
        Assert.Equal(3, lines.Length);
        Assert.EndsWith("(adesso)", lines[1]);
        Assert.Single(lines, line => line.Contains("(adesso)"));
    }

    [Fact]
    public void The_welcome_page_brings_no_addresses_into_the_network() => Assert.Empty(MacWelcome.Note().Hosts());

    [Fact]
    public void The_welcome_page_has_its_english() =>
        Assert.All(WelcomePage.Texts, text => Assert.True(L.Catalogue.ContainsKey(text), text));

    [Fact]
    public void Untouched_the_welcome_page_follows_the_language()
    {
        L.Use(L.English);
        MacNotebook book = MacNotebook.Of(MacWelcome.Note(), MacWelcome.Title);
        string id = book.Sheets[0].Id;
        Assert.Equal(("Welcome to DuckNote", "Notes"), (book.Sheets[0].Title, book.Volumes[0].Title));
        Assert.False(book.Retell());

        L.Use(L.Italian);
        Assert.True(book.Retell());
        Assert.Equal((id, "Benvenuto in DuckNote", "Note"), (book.Sheets[0].Id, book.Sheets[0].Title, book.Volumes[0].Title));
        Assert.Contains("Tre cose da provare", book.Sheets[0].Text);
        Assert.False(book.Retell());
    }

    /// <summary>Windows la rilegge dal file, coi segni degli elenchi scritti nel testo.</summary>
    [Fact]
    public void The_text_read_from_the_file_is_recognised_too()
    {
        L.Use(L.English);
        byte[] file = SheetXaml.Write(MacWelcome.Note());
        L.Use(L.Italian);
        Assert.True(WelcomePage.IsForeign("Welcome to DuckNote", () => SheetXaml.Read(file)));
    }

    [Fact]
    public void One_word_changed_or_one_box_ticked_and_the_page_is_of_who_writes()
    {
        L.Use(L.English);
        Assert.True(WelcomePage.IsUntouched(MacWelcome.Note()));

        SheetDoc ticked = MacWelcome.Note();
        int todo = ticked.Blocks.FindIndex(block => block is SheetLine { Kind: LineKind.Todo });
        ticked.Blocks[todo] = (SheetLine)ticked.Blocks[todo] with { Done = true };
        Assert.False(WelcomePage.IsUntouched(ticked));

        SheetDoc written = MacWelcome.Note();
        written.Blocks[^1] = SheetLine.Of(LineKind.Text, "192.168.1.1");
        Assert.False(WelcomePage.IsUntouched(written));

        SheetDoc changed = MacWelcome.Note();
        changed.Blocks[0] = SheetLine.Of(LineKind.Text, "My notes");
        Assert.False(WelcomePage.IsUntouched(changed));
    }
}
