namespace DuckNote.Notes.Security;

/// <summary>Il giudizio su una password: i bit stimati, il colore e la parola della barra, un consiglio.</summary>
public sealed record PasswordAdvice(int Bits, string Token, string Word, string Hint);

/// <summary>
/// Quanto e' difficile indovinare una password, a grandi linee e con un consiglio utile. Non conta
/// solo lunghezza e simboli: le parole piu' usate, gli anni, le sequenze (1234, abcd), i tasti in
/// fila (qwerty) e le ripetizioni valgono pochissimo, anche travestiti (p4ssw0rd). Quattro o piu'
/// parole a caso separate da spazi valgono molto e si ricordano. Resta una stima: una password
/// presa da una frase famosa o dai dati di chi la sceglie non la riconosce nessuna formula.
/// </summary>
public static class PasswordStrength
{
    public static string FirstHint => L.T("Quattro o più parole a caso, separate da spazi: facili da ricordare, difficili da indovinare.");

    private static string KeepIt => L.T("Bene. Conservala in un gestore di password: se la perdi, la nota non si recupera.");

    /// <summary>Le parole che chiunque prova per prime, in italiano e in inglese (anche travestite: 4=a, 3=e, 0=o, 1=i, $=s).</summary>
    private static readonly HashSet<string> Common = new(StringComparer.Ordinal)
    {
        "password", "passwd", "pass", "admin", "amministratore", "root", "utente", "user", "login", "accesso",
        "ciao", "amore", "tiamo", "iloveyou", "estate", "inverno", "primavera", "autunno",
        "gennaio", "febbraio", "marzo", "aprile", "maggio", "giugno", "luglio", "agosto", "settembre", "ottobre", "novembre", "dicembre",
        "lunedi", "martedi", "mercoledi", "giovedi", "venerdi", "sabato", "domenica",
        "juventus", "juve", "inter", "milan", "roma", "lazio", "napoli", "torino", "italia", "forza",
        "qwerty", "qwertz", "azerty", "letmein", "welcome", "benvenuto", "segreto", "segreta", "cassaforte", "chiave",
        "ducknote", "duck", "anatra", "papera", "rete", "wifi", "casa", "ufficio", "lavoro", "studio",
        "gatto", "cane", "sole", "luna", "mare", "cielo", "stella", "fiore", "dragon", "monkey", "football", "calcio",
        "master", "test", "prova", "princess", "principessa", "sunshine", "shadow", "superman", "batman", "pokemon",
        "computer", "internet", "server", "router", "cisco", "windows", "apple", "google", "facebook"
    };

    private static readonly string[] Rows = ["qwertyuiop", "asdfghjkl", "zxcvbnm", "qwertzuiop", "azertyuiop", "1234567890", "1q2w3e4r5t"];

    private enum Weakness
    {
        None,
        Repeat,
        Sequence,
        Keyboard,
        Year,
        Common
    }

    /// <summary>Il giudizio sulla password (i caratteri come li ha scritti chi la sceglie).</summary>
    public static PasswordAdvice Judge(ReadOnlySpan<char> password)
    {
        if (password.IsEmpty)
        {
            return new PasswordAdvice(0, "BorderControl", string.Empty, FirstHint);
        }

        char[] plain = new char[password.Length];
        char[] folded = new char[password.Length];

        try
        {
            for (int i = 0; i < password.Length; i++)
            {
                plain[i] = char.ToLowerInvariant(password[i]);
                folded[i] = Fold(plain[i]);
            }

            (int bits, Weakness weakness, string? found) = Estimate(password, plain, folded);
            string hint = password.Length < 8 ? L.T("Troppo corta: almeno 8 caratteri, meglio più parole.")
                : weakness switch
                {
                    Weakness.Common => L.F($"«{found}» è tra le prime parole che si provano: scegline altre, a caso."),
                    Weakness.Year => L.T("Anni e date si indovinano: toglili, o aggiungi altre parole a caso."),
                    Weakness.Keyboard or Weakness.Sequence => L.F($"Le sequenze come «{found}» non contano quasi niente."),
                    Weakness.Repeat => L.T("I caratteri ripetuti non aggiungono sicurezza."),
                    _ when bits < 50 => L.T("Più lunga è meglio: ") + char.ToLowerInvariant(FirstHint[0]) + FirstHint[1..],
                    _ => KeepIt
                };
            (string token, string word) = Describe(bits);
            return new PasswordAdvice(bits, token, word, hint);
        }
        finally
        {
            Array.Clear(plain);
            Array.Clear(folded);
        }
    }

    /// <summary>Il colore e la parola della barra per una stima in bit.</summary>
    public static (string Token, string Word) Describe(int bits) => bits switch
    {
        0 => ("BorderControl", string.Empty),
        < 40 => ("Red", L.T("debole")),
        < 50 => ("Yellow", L.T("discreta")),
        < 64 => ("Green", L.T("buona")),
        _ => ("Green", L.T("forte"))
    };

    /// <summary>La stima vecchia (lunghezza per alfabeto), su UTF-8: resta per chi la usa ancora.</summary>
    public static int Bits(ReadOnlySpan<byte> utf8, int characters)
    {
        if (characters == 0)
        {
            return 0;
        }

        char[] chars = new char[System.Text.Encoding.UTF8.GetMaxCharCount(utf8.Length)];

        try
        {
            int count = System.Text.Encoding.UTF8.GetChars(utf8, chars);
            return Judge(chars.AsSpan(0, count)).Bits;
        }
        finally
        {
            Array.Clear(chars);
        }
    }

    private static (int Bits, Weakness Weakness, string? Found) Estimate(ReadOnlySpan<char> original, char[] plain, char[] folded)
    {
        double alphabet = Alphabet(original);
        double naive = original.Length * Math.Log2(Math.Max(2, alphabet));

        // una frase di parole: ogni parola vale quanto una scelta fra migliaia, se non e' fra le piu' usate
        string[] words = new string(plain).Split([' ', '-', '_', '.', ',', ';', ':', '+', '/'], StringSplitOptions.RemoveEmptyEntries);

        try
        {
            if (words.Length >= 3 && words.All(word => word.Length >= 3 && word.Count(char.IsLetter) * 2 >= word.Length))
            {
                double phrase = 0;
                Weakness weakness = Weakness.None;
                string? found = null;

                foreach (string word in words.Distinct())
                {
                    if (Common.Contains(new string([.. word.Select(Fold)])))
                    {
                        phrase += 5;
                        weakness = Weakness.Common;
                        found ??= word;
                    }
                    else
                    {
                        phrase += 12.5;
                    }
                }

                // maiuscole, cifre e simboli aggiungono poco a una frase
                phrase += Math.Min(6, original.ToArray().Count(c => !char.IsLower(c) && !char.IsWhiteSpace(c) && c is not '-' and not '_'));
                return ((int)Math.Min(naive, phrase), weakness, found);
            }
        }
        finally
        {
            Array.Clear(words);
        }

        // altrimenti carattere per carattere, togliendo quello che si indovina in blocco
        double bits = 0;
        Weakness worst = Weakness.None;
        string? what = null;
        double each = Math.Log2(Math.Max(2, alphabet));
        int i = 0;

        while (i < plain.Length)
        {
            (int length, double cost, Weakness kind) = Pattern(plain, folded, i);

            if (length == 0)
            {
                bits += each;
                i++;
                continue;
            }

            bits += cost;

            if (kind > worst)
            {
                worst = kind;
                what = new string(plain, i, length);
            }

            i += length;
        }

        return ((int)Math.Min(naive, bits), worst, what);
    }

    /// <summary>Il blocco piu' lungo che si indovina a partire da i: lunghezza, quanto vale in bit, che cosa e'.</summary>
    private static (int Length, double Cost, Weakness Kind) Pattern(char[] plain, char[] folded, int at)
    {
        (int Length, double Cost, Weakness Kind) best = (0, 0, Weakness.None);

        // una parola fra le piu' usate (anche travestita)
        for (int length = Math.Min(16, folded.Length - at); length >= 3; length--)
        {
            if (Common.Contains(new string(folded, at, length)))
            {
                best = (length, 7 + Math.Log2(length), Weakness.Common);
                break;
            }
        }

        // un anno, 1900-2099
        if (at + 4 <= plain.Length && (plain[at] == '1' && plain[at + 1] == '9' || plain[at] == '2' && plain[at + 1] == '0')
            && char.IsDigit(plain[at + 2]) && char.IsDigit(plain[at + 3]) && best.Length < 4)
        {
            best = (4, 7.6, Weakness.Year);
        }

        // tasti in fila (qwerty, 1234567890) di almeno quattro
        foreach (string row in Rows)
        {
            for (int length = Math.Min(row.Length, plain.Length - at); length >= 4; length--)
            {
                string piece = new(plain, at, length);

                if ((row.Contains(piece, StringComparison.Ordinal) || row.Contains(new string([.. piece.Reverse()]), StringComparison.Ordinal)) && length > best.Length)
                {
                    best = (length, 4 + Math.Log2(length), Weakness.Keyboard);
                    break;
                }
            }
        }

        // una sequenza (abc, 789, 321) o una ripetizione (aaa) di almeno tre
        int run = 1;
        int step = at + 1 < plain.Length ? plain[at + 1] - plain[at] : 0;

        if (step is -1 or 0 or 1)
        {
            while (at + run < plain.Length && plain[at + run] - plain[at + run - 1] == step)
            {
                run++;
            }

            if (run >= 3 && run > best.Length)
            {
                best = (run, 3 + Math.Log2(run), step == 0 ? Weakness.Repeat : Weakness.Sequence);
            }
        }

        return best;
    }

    private static double Alphabet(ReadOnlySpan<char> password)
    {
        bool lower = false, upper = false, digits = false, other = false, wide = false;

        foreach (char c in password)
        {
            if (c is >= 'a' and <= 'z') { lower = true; }
            else if (c is >= 'A' and <= 'Z') { upper = true; }
            else if (c is >= '0' and <= '9') { digits = true; }
            else if (c < 128) { other = true; }
            else { wide = true; }
        }

        return (lower ? 26 : 0) + (upper ? 26 : 0) + (digits ? 10 : 0) + (other ? 33 : 0) + (wide ? 60 : 0);
    }

    /// <summary>I travestimenti piu' comuni tornano lettere: p4ssw0rd e' password.</summary>
    private static char Fold(char c) => c switch
    {
        '4' or '@' => 'a',
        '3' => 'e',
        '1' or '!' => 'i',
        '0' => 'o',
        '$' or '5' => 's',
        '7' => 't',
        _ => c
    };
}
