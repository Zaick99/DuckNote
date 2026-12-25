using DuckNote.Notes.Settings;

namespace DuckNote.Notes.Tests;

public sealed class WindowPlaceTests
{
    private static readonly ScreenArea Main = new(0, 25, 1920, 1055);
    private static readonly ScreenArea Left = new(-2560, 0, 2560, 1400);

    [Fact]
    public void The_window_comes_back_where_it_was_on_any_screen()
    {
        Assert.Equal(new ScreenArea(300, 120, 1240, 800), WindowPlace.Restore(new(300, 120, 1240, 800), [Main, Left]));
        Assert.Equal(new ScreenArea(-2000, 60, 1600, 900), WindowPlace.Restore(new(-2000, 60, 1600, 900), [Main, Left]));
    }

    [Fact]
    public void A_screen_that_is_gone_does_not_lose_the_window() =>
        Assert.Null(WindowPlace.Restore(new(-2000, 60, 1600, 900), [Main]));

    [Theory]
    [InlineData(-1200, 100)]
    [InlineData(1900, 100)]
    [InlineData(300, -200)]
    [InlineData(300, 1070)]
    public void The_title_bar_can_always_be_grabbed(int x, int y)
    {
        ScreenArea place = WindowPlace.Restore(new(x, y, 1240, 800), [Main])!.Value;
        Assert.InRange(place.Y, Main.Y, Main.Bottom - WindowPlace.GripHeight);
        Assert.True(Math.Min(place.Right, Main.Right) - Math.Max(place.X, Main.X) >= WindowPlace.GripWidth);
        Assert.Equal((1240, 800), (place.Width, place.Height));
    }

    [Fact]
    public void A_window_larger_than_the_screen_is_cut_to_it()
    {
        ScreenArea place = WindowPlace.Restore(new(-100, 25, 3000, 2000), [Main])!.Value;
        Assert.Equal((Main.Width, Main.Height), (place.Width, place.Height));
    }

    [Fact]
    public void Enlarged_on_another_screen_it_reopens_there()
    {
        ScreenArea normal = new(300, 120, 1240, 800);
        Assert.Equal(normal, WindowPlace.Follow(normal, Main));
        ScreenArea moved = WindowPlace.Follow(normal, Left);
        Assert.Equal((1240, 800), (moved.Width, moved.Height));
        Assert.True(moved.Shared(Left) == 1240L * 800);
    }

    [Fact]
    public void The_place_survives_the_settings_file_and_a_bad_one_is_repaired()
    {
        string path = Path.Combine(Path.GetTempPath(), $"ducknote-{Guid.NewGuid():N}.json");

        try
        {
            AppSettings settings = new() { WindowWidth = 1500, WindowHeight = 900, WindowLeft = -40, WindowTop = 60, WindowState = WindowPlace.Maximized };
            Assert.True(settings.Save(path));
            AppSettings back = AppSettings.Load(path);
            Assert.Equal((1500, 900, -40, 60, WindowPlace.Maximized), (back.WindowWidth, back.WindowHeight, back.WindowLeft, back.WindowTop, back.WindowState));

            File.WriteAllText(path, """{ "WindowWidth": 5, "WindowHeight": 999999, "WindowState": "boh" }""");
            back = AppSettings.Load(path);
            Assert.Equal((980, 8640, null, null, WindowPlace.Normal), (back.WindowWidth, back.WindowHeight, back.WindowLeft, back.WindowTop, back.WindowState));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
