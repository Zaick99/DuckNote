namespace DuckNote.Notes.Settings;

/// <summary>Un rettangolo sulla scrivania di Windows o del Mac, nelle unita' del sistema.</summary>
public readonly record struct ScreenArea(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;
    public int Bottom => Y + Height;

    public long Shared(ScreenArea other)
    {
        long width = Math.Min(Right, other.Right) - Math.Max(X, other.X);
        long height = Math.Min(Bottom, other.Bottom) - Math.Max(Y, other.Y);
        return width <= 0 || height <= 0 ? 0 : width * height;
    }
}

/// <summary>
/// La finestra si riapre com'era: misure, posto e se occupava tutto lo schermo. I conti sono qui,
/// uguali per Windows e Mac; le due app mettono solo gli schermi e la finestra.
/// </summary>
public static class WindowPlace
{
    public const string Normal = "normal";
    public const string Maximized = "maximized";
    public const string FullScreen = "fullscreen";

    /// <summary>Della barra del titolo deve restare sullo schermo almeno questo, se no la finestra non si prende piu'.</summary>
    public const int GripWidth = 160;
    public const int GripHeight = 46;

    public static string Clean(string? state) => state is Maximized or FullScreen ? state : Normal;

    /// <summary>
    /// Dove riaprirla: dov'era, se quello schermo c'e' ancora e la barra del titolo si prende;
    /// se ne e' uscita, rientra quanto basta. Null: lo schermo non c'e' piu' (un monitor
    /// scollegato), si apre al centro di quello principale.
    /// </summary>
    public static ScreenArea? Restore(ScreenArea saved, IEnumerable<ScreenArea> screens)
    {
        ScreenArea best = default;
        long most = 0;

        foreach (ScreenArea screen in screens)
        {
            if (saved.Shared(screen) is var shared && shared > most)
            {
                (best, most) = (screen, shared);
            }
        }

        if (most == 0)
        {
            return null;
        }

        int width = Math.Min(saved.Width, best.Width);
        int height = Math.Min(saved.Height, best.Height);
        int seen = Math.Min(GripWidth, width);
        int x = Math.Clamp(saved.X, best.X - width + seen, best.Right - seen);
        int y = Math.Clamp(saved.Y, best.Y, Math.Max(best.Y, best.Bottom - GripHeight));
        return new ScreenArea(x, y, width, height);
    }

    /// <summary>
    /// Ingrandita e portata su un altro schermo: le misure di prima la seguono li', al centro, cosi'
    /// si riapre su quello dov'era e non su quello da cui veniva.
    /// </summary>
    public static ScreenArea Follow(ScreenArea normal, ScreenArea screen)
    {
        int x = normal.X + normal.Width / 2, y = normal.Y + normal.Height / 2;

        return x >= screen.X && x < screen.Right && y >= screen.Y && y < screen.Bottom
            ? normal
            : normal with { X = screen.X + (screen.Width - normal.Width) / 2, Y = Math.Max(screen.Y, screen.Y + (screen.Height - normal.Height) / 2) };
    }
}
