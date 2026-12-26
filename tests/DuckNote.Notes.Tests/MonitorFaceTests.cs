using DuckNote.Notes.Settings;
using DuckNote.Notes.Status;

namespace DuckNote.Notes.Tests;

public sealed class MonitorFaceTests
{
    private static readonly MonitorFacts Watching = new() { Enabled = true, IntervalSec = 60, Hosts = 6, Reach = 6, Up = 5, Down = 1, Total = 8 };

    [Fact]
    public void Waiting_says_the_pace_and_turns_orange_with_hosts_down()
    {
        MonitorFace face = MonitorFace.From(Watching);
        Assert.Equal((MonitorMood.Waiting, "Orange", 5, 1, 2, true, false), (face.Mood, face.Tone, face.Up, face.Down, face.Rest, face.CanCheck, face.ShowsStop));
        Assert.Equal("Green", MonitorFace.From(Watching with { Down = 0 }).Tone);
    }

    [Fact]
    public void A_round_of_the_monitor_keeps_its_name_and_only_a_scan_asked_for_can_be_stopped()
    {
        MonitorFace round = MonitorFace.From(Watching with { Running = true, Automatic = true });
        MonitorFace asked = MonitorFace.From(Watching with { Running = true });
        Assert.Equal((MonitorMood.Checking, false), (round.Mood, round.ShowsStop));
        Assert.Equal((MonitorMood.Checking, true), (asked.Mood, asked.ShowsStop));
        Assert.NotEqual(round.Title, asked.Title);
    }

    [Fact]
    public void A_round_of_the_monitor_leaves_the_words_and_the_menu_of_the_pace_where_they_are()
    {
        MonitorFace waiting = MonitorFace.From(Watching);
        MonitorFace round = MonitorFace.From(Watching with { Running = true, Automatic = true });
        Assert.Equal((waiting.Title, waiting.Pace, waiting.Tip, true), (round.Title, round.Pace, round.Tip, round.CanPace));
        Assert.True(waiting.CanPace);
        Assert.False(MonitorFace.From(Watching with { Running = true }).CanPace);
        Assert.False(MonitorFace.From(Watching with { Enabled = false }).CanPace);
        Assert.False(MonitorFace.From(Watching with { Locked = true }).CanPace);
    }

    [Fact]
    public void Paused_manual_and_locked_do_not_wait_for_a_round()
    {
        Assert.Equal(MonitorMood.Paused, MonitorFace.From(Watching with { Enabled = false }).Mood);
        MonitorFace manual = MonitorFace.From(Watching with { Mode = WorkModes.Manual });
        Assert.Equal((MonitorMood.Paused, WorkModes.Label(WorkModes.Manual)), (manual.Mood, manual.Title));
        MonitorFace locked = MonitorFace.From(Watching with { Locked = true });
        Assert.Equal((MonitorMood.Locked, 0, false), (locked.Mood, locked.Up, locked.CanCheck));
        Assert.False(MonitorFace.From(Watching with { Reach = 0 }).CanCheck);
    }

    [Theory]
    [InlineData(0, "0")]
    [InlineData(-3, "0")]
    [InlineData(41.2, "42")]
    [InlineData(60, "1:00")]
    [InlineData(272, "4:32")]
    [InlineData(601, "11m")]
    [InlineData(3600, "60m")]
    [InlineData(86400, "24h")]
    public void The_dial_writes_what_is_left(double seconds, string text) =>
        Assert.Equal(text, MonitorFace.Left(TimeSpan.FromSeconds(seconds)));

    [Theory]
    [InlineData(5, 1, 2)]
    [InlineData(300, 1, 0)]
    [InlineData(0, 1, 900)]
    [InlineData(3, 0, 0)]
    public void The_bar_is_always_full_and_nobody_disappears(int up, int down, int rest)
    {
        MonitorFace face = MonitorFace.From(Watching with { Up = up, Down = down, Total = up + down + rest });
        (double a, double b, double c) = face.Share(219);
        int parts = new[] { up, down, rest }.Count(count => count > 0);
        Assert.Equal(219 - (2 * (parts - 1)), a + b + c, 3);
        Assert.All(new[] { (up, a), (down, b), (rest, c) }, one => Assert.Equal(one.Item1 > 0, one.Item2 >= 5));
        Assert.Equal((0d, 0d, 0d), MonitorFace.From(Watching with { Up = 0, Down = 0, Total = 0 }).Share(219));
    }
}
