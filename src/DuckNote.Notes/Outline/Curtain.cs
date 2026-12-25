namespace DuckNote.Notes.Outline;

/// <summary>
/// Un ramo dell'indice che si apre o si chiude, come una tendina: le righe stanno ferme e si
/// scoprono dall'alto, quello che c'e' sotto scivola. Un movimento solo per tutto il ramo, qualunque
/// numero di righe abbia, e a ogni fotogramma cambia misura solo la riga sul bordo.
/// </summary>
public static class Curtain
{
    /// <summary>Quanto si vede di ogni riga quando del ramo se ne vedono <paramref name="shown"/> punti.</summary>
    public static double Part(double shown, double before, double tall) => Math.Clamp(shown - before, 0, tall);

    /// <summary>
    /// Quante righe, dall'alto, stanno nei <paramref name="room"/> punti in vista: si muovono solo
    /// queste. Le altre sono fuori dallo schermo, e farle correre renderebbe il movimento uno scatto.
    /// </summary>
    public static int Reach(IReadOnlyList<double> tall, double room)
    {
        int rows = 0;

        for (double sum = 0; rows < tall.Count && (rows == 0 || sum < room); rows++)
        {
            sum += tall[rows];
        }

        return rows;
    }

    /// <summary>Quante righe fuori vista si sistemano a ogni passo, a movimento finito.</summary>
    public const int Chores = 6;

    /// <summary>I millisecondi: un poco di piu' per un ramo lungo, sempre meno di mezzo secondo.</summary>
    public static int Milliseconds(double tall) => (int)Math.Clamp(190 + (tall * 0.22), 200, 320);
}
