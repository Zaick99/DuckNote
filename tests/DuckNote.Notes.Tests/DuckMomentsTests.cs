using DuckNote.Notes.Calendar;

namespace DuckNote.Notes.Tests;

public sealed class DuckMomentsTests
{
    [Fact]
    public void The_duck_greets_only_on_holidays_and_cheers_only_when_the_last_thing_is_done()
    {
        Assert.Null(DuckMoments.Greeting(new DateOnly(2026, 12, 21)));
        Assert.Contains("Natale", DuckMoments.Greeting(new DateOnly(2026, 12, 25)), StringComparison.Ordinal);
        Assert.Contains("anno", DuckMoments.Greeting(new DateOnly(2027, 1, 1)), StringComparison.Ordinal);

        Assert.True(DuckMoments.AllDone(2, 0));
        Assert.False(DuckMoments.AllDone(-1, 0));
        Assert.False(DuckMoments.AllDone(0, 0));
        Assert.False(DuckMoments.AllDone(3, 1));
    }
}
