namespace DuckNote.Notes.Search;

/// <summary>
/// Come si cercano le parole nella nota: lo stesso modo per la ricerca della barra laterale e per
/// la palette. Tutte le parole, in qualsiasi ordine, senza maiuscole ne' accenti. Quando non c'e'
/// niente di uguale si prova <c>near</c>: le parole che somigliano («telefonia» trova
/// «Telefonica», «ruoter» trova «router»). Indirizzi, porte e codici non si indovinano mai.
/// </summary>
public static class WordSearch
{
    /// <summary>Le parole di quello che si e' scritto, come si confrontano (vedi <see cref="PaletteIndex.Fold"/>).</summary>
    public static string[] Words(string? query) =>
        PaletteIndex.Fold(query).Split([' ', '\t', '\n', '\r', '\u00A0'], StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Dove sta una parola in un testo gia' passato da Fold: la posizione (-1 se non c'e') e quanto e' lunga li'.</summary>
    public static (int At, int Length) Place(string folded, string word, bool near = false)
    {
        int at = folded.IndexOf(word, StringComparison.Ordinal);

        if (at >= 0 || !near || Slack(word) is not (> 0 and var slack))
        {
            return (at, word.Length);
        }

        (int At, int Length) best = (-1, word.Length);
        int least = slack + 1;

        for (int i = 0; i < folded.Length;)
        {
            if (!char.IsLetterOrDigit(folded[i]))
            {
                i++;
                continue;
            }

            int start = i;

            while (i < folded.Length && char.IsLetterOrDigit(folded[i]))
            {
                i++;
            }

            // l'iniziale si sbaglia di rado: cosi' «casa» non trova «rasa», e il confronto costa poco
            if (folded[start] != word[0] || i - start < word.Length - slack)
            {
                continue;
            }

            int far = Distance(word, folded.AsSpan(start, Math.Min(i - start, word.Length + slack)), least - 1);

            if (far < least)
            {
                least = far;
                best = (start, i - start);

                if (far <= 1)
                {
                    break;
                }
            }
        }

        return best;
    }

    /// <summary>Tutte le parole, ognuna in uno qualsiasi dei testi (gia' passati da Fold).</summary>
    public static bool All(string[] words, bool near, params ReadOnlySpan<string> folded)
    {
        foreach (string word in words)
        {
            bool found = false;

            foreach (string text in folded)
            {
                found = Place(text, word, near).At >= 0;

                if (found)
                {
                    break;
                }
            }

            if (!found)
            {
                return false;
            }
        }

        return words.Length > 0;
    }

    /// <summary>Quante volte le parole compaiono in un testo gia' passato da Fold.</summary>
    public static int Count(string folded, string[] words)
    {
        int count = 0;

        foreach (string word in words.Distinct(StringComparer.Ordinal))
        {
            for (int at = folded.IndexOf(word, StringComparison.Ordinal); at >= 0; at = folded.IndexOf(word, at + word.Length, StringComparison.Ordinal))
            {
                count++;
            }
        }

        return count;
    }

    /// <summary>
    /// Quello che conviene evidenziare nella pagina aperta da un risultato, com'e' scritto li':
    /// tutta la frase se c'e', se no la parola piu' lunga che c'e'. Vuoto se nel testo non c'e'
    /// niente (la pagina si e' trovata per il nome).
    /// </summary>
    public static string Term(string? body, string? query)
    {
        string text = body ?? string.Empty;
        string folded = PaletteIndex.Fold(text);
        string phrase = PaletteIndex.Fold(query).Trim();

        if (phrase.Length == 0)
        {
            return string.Empty;
        }

        if (folded.IndexOf(phrase, StringComparison.Ordinal) is >= 0 and var whole)
        {
            return text.Substring(whole, phrase.Length);
        }

        string[] words = [.. Words(query).OrderByDescending(word => word.Length)];

        foreach (bool near in (bool[])[false, true])
        {
            foreach (string word in words)
            {
                if (Place(folded, word, near) is { At: >= 0 } spot)
                {
                    return text.Substring(spot.At, spot.Length);
                }
            }
        }

        return string.Empty;
    }

    /// <summary>Quante lettere possono essere diverse: nessuna nelle parole corte e in quelle con cifre o segni.</summary>
    private static int Slack(string word) =>
        word.Length < 4 || !word.All(char.IsLetter) ? 0 : word.Length < 7 ? 1 : 2;

    /// <summary>
    /// Quante lettere cambiare, togliere, aggiungere o scambiare di posto per passare dalla parola
    /// all'inizio di quella del testo (chi scrive puo' non averla finita). Oltre
    /// <paramref name="most"/> basta sapere che e' di piu'.
    /// </summary>
    private static int Distance(string word, ReadOnlySpan<char> token, int most)
    {
        Span<int> before = stackalloc int[token.Length + 1];
        Span<int> last = stackalloc int[token.Length + 1];
        Span<int> row = stackalloc int[token.Length + 1];

        for (int j = 0; j <= token.Length; j++)
        {
            last[j] = j;
        }

        for (int i = 1; i <= word.Length; i++)
        {
            row[0] = i;
            int least = i;

            for (int j = 1; j <= token.Length; j++)
            {
                int same = word[i - 1] == token[j - 1] ? 0 : 1;
                int far = Math.Min(Math.Min(row[j - 1], last[j]) + 1, last[j - 1] + same);

                if (i > 1 && j > 1 && word[i - 1] == token[j - 2] && word[i - 2] == token[j - 1])
                {
                    far = Math.Min(far, before[j - 2] + 1);
                }

                row[j] = far;
                least = Math.Min(least, far);
            }

            if (least > most + 1)
            {
                return most + 1;
            }

            Span<int> spare = before;
            before = last;
            last = row;
            row = spare;
        }

        int end = last[0];

        foreach (int far in last)
        {
            end = Math.Min(end, far);
        }

        return end;
    }
}
